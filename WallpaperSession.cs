using System.Windows.Threading;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

internal enum PlaybackPauseMode { PerMonitor, Fullscreen, OtherApp }

internal sealed class WallpaperSession(string url, bool stabilize, VideoQuality quality) : IDisposable
{
    private readonly List<WallpaperForm> _windows = [];
    private readonly DispatcherTimer _coverageTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _frameTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private MpvPlayer? _player;
    private Bitmap? _frame;
    private IntPtr _pixels;
    private int _stride;
    private long? _allCoveredSince;
    private string? _failure;
    private DateTimeOffset? _loadDeadline;

    private Bitmap? _cover;
    private bool _hasFrame;
    private DispatcherOperation? _startup;
    public PlaybackPauseMode PauseMode { get; set; }
    public bool IsSuspended { get; private set; }

    public bool HasTimedOut => _loadDeadline is { } deadline && DateTimeOffset.UtcNow >= deadline;

    public static WallpaperSession Start(CatalogItem item, bool stabilize, VideoQuality quality, PlaybackPauseMode mode)
    {
        var session = new WallpaperSession(item.Url, stabilize, quality) { PauseMode = mode };
        try
        {
            if (item.CoverSource is System.Windows.Media.Imaging.BitmapSource source)
            {
                var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                session._cover = new Bitmap(converted.PixelWidth, converted.PixelHeight, PixelFormat.Format32bppArgb);
                var data = session._cover.LockBits(new Rectangle(Point.Empty, session._cover.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { converted.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * data.Height, data.Stride); }
                finally { session._cover.UnlockBits(data); }
            }
            foreach (Screen screen in Screen.AllScreens)
            {
                var window = new WallpaperForm(screen, item.Name, session._cover);
                session._windows.Add(window);
                window.ShowWallpaper();
            }

            session._coverageTimer.Tick += session.CheckCoverage;
            session._frameTimer.Tick += session.DrawFrame;
            WallpaperCoverage.Update(session._windows);
            session.IsSuspended = session._windows.All(window => window.IsCovered);
            session._startup = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => session.CheckCoverage(null, EventArgs.Empty)));
            session._coverageTimer.Start();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void CheckCoverage(object? sender, EventArgs args)
    {
        WallpaperCoverage.Update(_windows);
        UpdatePlaybackForCoverage(PauseMode switch
        {
            PlaybackPauseMode.OtherApp => WallpaperCoverage.IsOtherAppFocused(),
            PlaybackPauseMode.Fullscreen => WallpaperCoverage.IsPrimaryFullscreen(),
            _ => false
        });
    }

    private void UpdatePlaybackForCoverage(bool pauseRequested)
    {
        if (pauseRequested || _windows.All(window => window.IsCovered))
        {
            if (!IsSuspended && _player is not null) _player.SetPaused(true);
            IsSuspended = true;
            foreach (var window in _windows) window.SetPaused(true);
            _frameTimer.Stop();
            _allCoveredSince ??= Environment.TickCount64;
            if (_player is not null && Environment.TickCount64 - _allCoveredSince.Value >= 2000)
            {
                ReleasePlayer();
                IsSuspended = true;
            }
            return;
        }

        if (IsSuspended && _player is not null)
        {
            _player.SetPaused(false);
            if (_loadDeadline.HasValue && _allCoveredSince.HasValue)
                _loadDeadline = _loadDeadline.Value.AddMilliseconds(Environment.TickCount64 - _allCoveredSince.Value);
        }
        foreach (var window in _windows)
        {
            window.SetPaused(false);
            if (!_hasFrame && !window.IsCovered) window.Invalidate();
        }
        _allCoveredSince = null;
        IsSuspended = false;
        if (_player is null && _failure is null)
        {
            try
            {
                _player = new MpvPlayer(stabilize, quality, _windows.Max(window => window.Monitor.Bounds.Height));
                _player.Load(url);
                _loadDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            }
            catch (InvalidOperationException exception)
            {
                _failure = exception.Message;
                ReleasePlayer();
            }
        }

        if (_player is not null)
            _frameTimer.Start();
    }

    private void DrawFrame(object? sender, EventArgs args)
    {
        if (_player is not { } player || !player.HasFrameUpdate())
            return;

        try
        {
            Size source = player.GetDisplaySize();
            bool ready = !source.IsEmpty;
            if (!ready)
            {
                // Consume the render update even while mpv is configuring the video output.
                source = new Size(16, 16);
            }

            // Limit the shared CPU surface independently from the selected stream quality.
            double scale = Math.Min(1, Math.Min(1920d / source.Width, 1080d / source.Height));
            var size = new Size(Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)));
            if (_frame?.Size != size)
                CreateFrame(size);

            player.RenderFrame(_pixels, size, _stride);
            if (!ready) return;
            _hasFrame = true;
            foreach (WallpaperForm window in _windows)
            {
                window.Frame = _frame;
                if (!window.IsCovered)
                    window.Invalidate();
            }
        }
        catch (InvalidOperationException exception)
        {
            _failure = exception.Message;
            ReleasePlayer();
        }
    }

    private unsafe void CreateFrame(Size size)
    {
        ReleaseFrame();
        _stride = (size.Width * 4 + 63) & ~63;
        _pixels = (IntPtr)NativeMemory.AlignedAlloc((nuint)(_stride * size.Height), 64);
        _frame = new Bitmap(size.Width, size.Height, _stride, PixelFormat.Format32bppRgb, _pixels);

    }

    private unsafe void ReleaseFrame()
    {
        foreach (WallpaperForm window in _windows)
            window.Frame = null;

        _frame?.Dispose();
        _frame = null;
        _hasFrame = false;
        NativeMemory.AlignedFree((void*)_pixels);
        _pixels = IntPtr.Zero;
    }

    private void ReleasePlayer()
    {
        _frameTimer.Stop();
        _player?.Dispose();
        _player = null;
        _loadDeadline = null;
        ReleaseFrame();
    }

    public string? GetVideoResolution()
    {
        string? resolution = _hasFrame ? _player?.GetVideoResolution() : null;
        if (resolution is not null)
            _loadDeadline = null;

        return resolution;
    }

    public string? GetPlaybackFailure() => _failure ?? _player?.GetPlaybackFailure();

    public void SetImageAdjustments(int brightness, int contrast, int saturation)
    {
        foreach (WallpaperForm window in _windows)
            window.SetImageAdjustments(brightness, contrast, saturation);
    }

    public void SetLocationOverlay(WallpaperInfo? info)
    {
        foreach (WallpaperForm window in _windows)
            window.SetLocationOverlay(info);
    }

    public void Dispose()
    {
        _startup?.Abort();
        _coverageTimer.Stop();
        ReleasePlayer();
        _coverageTimer.Tick -= CheckCoverage;
        _frameTimer.Tick -= DrawFrame;
        foreach (WallpaperForm window in _windows)
            window.Dispose();
        _windows.Clear();
        _cover?.Dispose();
    }
}
