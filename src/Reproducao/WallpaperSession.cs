using System.Windows.Threading;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SharpGen.Runtime;

namespace NaturalLifeWallpaper;

internal sealed class WallpaperSession(string url, bool stabilize, VideoQuality quality, bool isVideo,
    bool useFirefoxSession, Func<CancellationToken, Task<Uri?>>? consultarVarianteHls,
    TimeOnly? horarioLocal, TimeZoneInfo? fusoDaLive) : IDisposable
{
    private readonly List<WallpaperForm> _windows = [];
    private readonly DispatcherTimer _coverageTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private int _frameQueued;
    private int _fpsLimit;
    private double _nextFrame;
    private bool _autoPause = true;

    public void SetPerformance(int fpsLimit, bool autoPause)
    {
        _fpsLimit = fpsLimit;
        _nextFrame = 0;
        _autoPause = autoPause;
    }

    private bool ShouldSkipFrame()
    {
        if (_fpsLimit <= 0) return false;
        double now = System.Diagnostics.Stopwatch.GetTimestamp();
        double interval = (double)System.Diagnostics.Stopwatch.Frequency / _fpsLimit;
        // Keep the fractional deadline across frames, including 30 -> 24 FPS.
        if (_hasFrame && !_redrawFrame && now + interval * 0.08 < _nextFrame) return true;
        _nextFrame = now - _nextFrame > interval || _nextFrame == 0 || _redrawFrame
            ? now + interval : _nextFrame + interval;
        return false;
    }
    private long _sampleStart;
    private long _lastRenderTime;
    private long _longestGap;
    private int _sampleFrames;
    private Size _visibleSize;
    public string? PerformanceSummary { get; private set; }
    private MpvPlayer? _player;
    private CancellationTokenSource? _consultaDaVarianteHls;
    private Uri? _enderecoDaVarianteHls;
    private bool _varianteHlsResolvida;
    private YoutubeDvrStream? _youtubeDvr;
    private bool _youtubeDvrFailed;
    private DateTimeOffset? _retomarDoHistorico;
    private double? _posicaoInicialDoPlayer;
    private int _originalVolume;
    private bool _requestedAudio;
    private bool _audioFallback;
    private bool PreferSegments => !isVideo && !_youtubeDvrFailed &&
        (horarioLocal.HasValue || quality is (VideoQuality.QuadHd or VideoQuality.High)) && YoutubeDvrStream.Supports(url);
    public bool UsesSegmentedVideo => _youtubeDvr != null || PreferSegments;
    public TimeOnly? HorarioSolicitado => horarioLocal;
    public string? AvisoDoHorario => horarioLocal is { } horario && _youtubeDvrFailed
        ? $"O trecho das {horario:HH\\:mm} não pôde ser aberto. Voltando ao vivo." : null;
    public DateTimeOffset? HorarioEmReproducao
    {
        get
        {
            if (_youtubeDvr?.InicioDoTrecho is not { } inicio)
                return _youtubeDvrFailed ? null : _retomarDoHistorico;
            if (_posicaoInicialDoPlayer is { } posicaoInicial && _player?.SegundosDeReproducao is { } posicao)
                return inicio.AddSeconds(Math.Max(0, posicao - posicaoInicial));
            return inicio;
        }
    }

    public string OriginalAudioStatus
    {
        get
        {
            if (UsesSegmentedVideo) return horarioLocal.HasValue
                ? "O histórico é reproduzido sem áudio original. Use Voltar ao vivo para ouvir a transmissão."
                : "Para ouvir esta live, selecione a resolução automática na aba Qualidade.";
            if (IsSuspended || IsManuallyPaused) return "Reprodução pausada.";
            if (_audioFallback) return "Não foi possível abrir o áudio. O vídeo continua sem som.";
            if (!_hasFrame || _player == null) return "Conectando…";
            if (_originalVolume == 0 && YoutubeDvrStream.Supports(url) && !_requestedAudio)
                return "Aumente o volume para reconectar com áudio.";
            if (!_player.HasAudioTrack) return "Nenhuma faixa de áudio nesta transmissão.";
            if (_originalVolume == 0) return "Desligado";
            return _player.AudioPlaying ? "Áudio original ativo" : "Aguardando áudio…";
        }
    }

    public void SetOriginalVolume(int volume)
    {
        if (_originalVolume == volume) return;
        _originalVolume = volume;
        if (volume == 0) _audioFallback = false;
        if (_player == null || UsesSegmentedVideo || _audioFallback) return;
        if (volume > 0 && !_requestedAudio && YoutubeDvrStream.Supports(url) && !_player.HasAudioTrack)
        {
            ReleasePlayer();
            _ = StartPlayerAsync();
            return;
        }
        try { _player.SetOriginalVolume(volume); }
        catch (InvalidOperationException) { _audioFallback = true; }
    }
    private D3D11Wallpaper? _d3d11;
    private bool _d3d11Failed;
    private bool _softwareDecode;
    private Size _renderedSize;
    private Bitmap? _frame;
    private IntPtr _pixels;
    private int _stride;
    private FrameColor _color;
    private bool _smoothEdges;
    private bool _redrawFrame;
    private string? _failure;
    private DateTimeOffset? _loadDeadline;

    private Bitmap? _cover;
    private Bitmap? _still;

    private void SetStill(Bitmap? image)
    {
        foreach (var window in _windows) window.SetStill(image);
        _still?.Dispose();
        _still = image;
    }
    private bool _hasFrame;
    private DispatcherOperation? _startup;
    public bool IsSuspended { get; private set; }
    public bool IsManuallyPaused { get; private set; }

    public bool HasTimedOut => _loadDeadline is { } deadline && DateTimeOffset.UtcNow >= deadline;
    public bool IsBuffering => !IsSuspended && _player?.IsBuffering == true;
    public bool UsesSoftwareFallback => _d3d11Failed && _d3d11 is null && _failure is null &&
        (_player is not null || IsSuspended);

    public static WallpaperSession Start(CatalogItem item, bool stabilize, VideoQuality quality,
        bool startPaused = false, bool useFirefoxSession = false,
        Func<CancellationToken, Task<Uri?>>? consultarVarianteHls = null, TimeOnly? horarioLocal = null,
        TimeZoneInfo? fusoDaLive = null)
    {
        var session = new WallpaperSession(item.Url, stabilize, quality, item.IsVideo,
            useFirefoxSession && YoutubeDvrStream.Supports(item.Url), consultarVarianteHls, horarioLocal, fusoDaLive)
            { IsManuallyPaused = startPaused };
        try
        {
            var source = item.CoverSource as System.Windows.Media.Imaging.BitmapSource
                ?? CoverImage.Load(item.Cover, CoverImage.LiveCoverWidth);
            if (source is not null)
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

    public void SetManualPause(bool paused)
    {
        if (IsManuallyPaused == paused) return;
        IsManuallyPaused = paused;
        CheckCoverage(null, EventArgs.Empty);
    }

    private void CheckCoverage(object? sender, EventArgs args)
    {
        if (_autoPause)
            _redrawFrame |= WallpaperCoverage.Update(_windows);
        else
            foreach (var window in _windows)
            {
                _redrawFrame |= window.IsCovered;
                window.IsCovered = false;
            }
        UpdatePlaybackForCoverage(IsManuallyPaused || _windows.All(window => window.IsCovered));
        if (IsSuspended || !_hasFrame) return;
        long now = Environment.TickCount64;
        if (_sampleStart == 0) _sampleStart = _lastRenderTime = now;
        long elapsed = now - _sampleStart;
        if (elapsed >= 5000 && _player is { } player)
        {
            long gap = Math.Max(_longestGap, now - _lastRenderTime);
            string output = _d3d11 is null ? "Renderização por software" : "Direct3D 11";
            string decoder = player.HardwareDecoder is { } hardware and not "no" ? hardware : "software";
            double fps = player.SourceFps;
            string sourceFps = fps > 0 ? $"\nFonte: {fps:0.##} FPS" : "";
            string streamInfo = _youtubeDvr is not null ? (horarioLocal is { } horario
                    ? $"\nYouTube DASH · histórico a partir de {horario:HH\\:mm}"
                    : "\nYouTube DASH · atraso de cerca de 10 min")
                : _youtubeDvrFailed ? "\nYouTube · reprodução padrão" : "";
            PerformanceSummary = $"Wallpaper {_renderedSize.Width} × {_renderedSize.Height} · {_sampleFrames * 1000d / elapsed:F1} FPS renderizados{sourceFps}\nMaior intervalo entre quadros: {gap} ms\n{output} · Decodificação: {decoder}{streamInfo}";
            _longestGap = 0;
            _sampleFrames = 0;
            _sampleStart = now;
        }
    }

    private void UpdatePlaybackForCoverage(bool pauseRequested)
    {
        if (pauseRequested)
        {
            if (IsSuspended) return;
            IsSuspended = true;
            if (_hasFrame && !IsManuallyPaused)
            {
                try
                {
                    SetStill(_d3d11 is null ? (Bitmap?)_frame?.Clone() : _d3d11.CaptureFrame(_color));
                }
                catch (Exception error) when (error is ExternalException or SharpGenException or ArgumentException)
                {
                    System.Diagnostics.Trace.TraceWarning("Wallpaper snapshot: {0}", error);
                }
            }
            foreach (var window in _windows) window.SetPaused(true);
            ReleasePlayer();
            foreach (var window in _windows)
            {
                window.EnableSoftwareWallpaper();
                // Paint before the desktop becomes visible, even between coverage checks.
                if (_still is not null) window.Refresh();
            }
            return;
        }

        int width = 0, height = 0;
        foreach (var window in _windows)
        {
            window.SetPaused(false);
            if (!_hasFrame && _still is null && !window.IsCovered) window.Invalidate();
            if (!window.IsCovered)
            {
                width = Math.Max(width, window.Monitor.Bounds.Width);
                height = Math.Max(height, window.Monitor.Bounds.Height);
            }
        }
        if (width > 0)
        {
            var visibleSize = new Size(width, height);
            _redrawFrame |= visibleSize != _visibleSize;
            _visibleSize = visibleSize;
        }
        bool resuming = IsSuspended;
        IsSuspended = false;
        if (_player is null && _failure is null)
            _ = StartPlayerAsync();

        if (_player is not null && (resuming || (_redrawFrame && _hasFrame)))
        {
            _redrawFrame = true;
            QueueFrame();
        }
    }

    private async Task StartPlayerAsync()
    {
        if (_consultaDaVarianteHls is not null) return;

        try
        {
            if (!_varianteHlsResolvida && consultarVarianteHls is not null)
            {
                using var consulta = new CancellationTokenSource();
                _consultaDaVarianteHls = consulta;
                try
                {
                    var endereco = await consultarVarianteHls(consulta.Token);
                    if (consulta.IsCancellationRequested) return;
                    _enderecoDaVarianteHls = endereco;
                    _varianteHlsResolvida = true;
                }
                catch (OperationCanceledException) when (consulta.IsCancellationRequested)
                {
                    return;
                }
                finally
                {
                    if (ReferenceEquals(_consultaDaVarianteHls, consulta))
                        _consultaDaVarianteHls = null;
                }
            }

            _player = CreatePlayer();
            if (PreferSegments)
            {
                try { _youtubeDvr = new YoutubeDvrStream(url, quality, useFirefoxSession, horarioLocal, fusoDaLive, _retomarDoHistorico); }
                catch (System.Net.Sockets.SocketException) { _youtubeDvrFailed = true; }
            }
            _requestedAudio = _youtubeDvr == null && !_audioFallback && _originalVolume > 0;
            _player.Load(_youtubeDvr?.Address ?? _enderecoDaVarianteHls?.AbsoluteUri ?? url,
                _requestedAudio ? _originalVolume : 0, quality);
            _loadDeadline = DateTimeOffset.UtcNow.AddSeconds(_youtubeDvr is null ? 30 : 45);
        }
        catch (InvalidOperationException exception)
        {
            _failure = exception.Message;
            ReleasePlayer();
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            System.Diagnostics.Trace.TraceError("Falha ao carregar o player: {0}", exception);
            _failure = "Não foi possível carregar o player de vídeo. Reinstale o aplicativo com o instalador mais recente.";
            ReleasePlayer();
        }
    }

    private MpvPlayer CreatePlayer()
    {
        bool needsComposition = _windows.Any(window => window.UsesComposition);
        _softwareDecode = stabilize;
        if ((!stabilize || needsComposition) && !_d3d11Failed)
        {
            try
            {
                _d3d11 = new D3D11Wallpaper();
                try
                {
                    return new MpvPlayer(stabilize, quality, QueueFrame, stabilize ? IntPtr.Zero : _d3d11.Device,
                        loopVideo: isVideo, useFirefoxSession: useFirefoxSession);
                }
                catch (InvalidOperationException) when (needsComposition && !stabilize)
                {
                    // Keep DirectComposition available if mpv cannot render directly into D3D11.
                    _softwareDecode = true;
                    return new MpvPlayer(false, quality, QueueFrame, loopVideo: isVideo,
                        useFirefoxSession: useFirefoxSession);
                }
            }
            catch (Exception error) when (error is SharpGenException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
            {
                FallBackToSoftware(error);
            }
        }
        if (needsComposition)
            foreach (var window in _windows) window.EnableSoftwareWallpaper();

        _softwareDecode = true;
        return new MpvPlayer(stabilize, quality, QueueFrame, loopVideo: isVideo,
            useFirefoxSession: useFirefoxSession);
    }

    private void FallBackToSoftware(Exception error)
    {
        System.Diagnostics.Trace.TraceWarning("Direct3D 11 wallpaper: {0}", error);
        try
        {
            string folder = System.IO.Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "NaturalLifeWallpaper");
            System.IO.Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "desktop-render.log"),
                $"{DateTimeOffset.Now:O} | Windows {Environment.OSVersion.Version} | {error}\n");
        }
        catch (Exception diagnosticError) when (diagnosticError is System.IO.IOException or UnauthorizedAccessException)
        {
            // Failure to save a diagnostic must not prevent the software fallback.
        }
        _d3d11Failed = true;
        ReleasePlayer();
    }

    private void QueueFrame()
    {
        if (Interlocked.Exchange(ref _frameQueued, 1) == 0)
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DrawFrame));
    }

    private void DrawFrame()
    {
        Interlocked.Exchange(ref _frameQueued, 0);
        if (IsSuspended || _player is not { } player) return;
        bool updated = player.HasFrameUpdate();
        if (!updated && !_redrawFrame)
            return;

        try
        {
            if (updated && ShouldSkipFrame())
            {
                player.SkipFrame();
                return;
            }
            Size source = player.GetDisplaySize();
            bool ready = !source.IsEmpty;
            if (!ready)
            {
                // Consume the render update even while mpv is configuring the video output.
                source = new Size(16, 16);
            }

            // Fill the visible monitors at native density with a single shared frame.
            var target = _visibleSize.IsEmpty ? new Size(1920, 1080) : _visibleSize;
            double scale = Math.Min(1, Math.Max((double)target.Width / source.Width, (double)target.Height / source.Height));
            var size = new Size(Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)));
            if (_d3d11 is not null && _softwareDecode)
            {
                if (_frame?.Size != size) CreateFrame(size);
                player.RenderFrame(_pixels, size, _stride);
                if (ready) _d3d11.DrawSoftware(_pixels, _stride, size, _color, _windows, _smoothEdges);
            }
            else if (_d3d11 is not null)
                _d3d11.Draw(player, size, _color, _windows, ready, _smoothEdges);
            else
                DrawSoftwareFrame(player, size, ready);
            if (!ready) return;
            _renderedSize = size;
            if (_still is not null) SetStill(null);
            if (!_hasFrame)
                foreach (var window in _windows) window.ConfirmarPrimeiroQuadro();
            _redrawFrame = false;
            _hasFrame = true;
            if (_posicaoInicialDoPlayer is null && horarioLocal.HasValue && _youtubeDvr?.InicioDoTrecho is not null)
                _posicaoInicialDoPlayer = player.SegundosDeReproducao;
            if (updated && _sampleStart != 0)
            {
                long now = Environment.TickCount64;
                _longestGap = Math.Max(_longestGap, now - _lastRenderTime);
                _lastRenderTime = now;
                _sampleFrames++;
            }
        }
        catch (Exception exception) when (_d3d11 is not null && exception is (SharpGenException or InvalidOperationException))
        {
            FallBackToSoftware(exception);
        }
        catch (InvalidOperationException exception)
        {
            _failure = exception.Message;
            ReleasePlayer();
        }
    }

    private void DrawSoftwareFrame(MpvPlayer player, Size size, bool ready)
    {
        if (_frame?.Size != size)
            CreateFrame(size);
        player.RenderFrame(_pixels, size, _stride);
        if (!ready) return;
        _color.Apply(_pixels, _stride, size.Height);
        foreach (var window in _windows)
        {
            window.SetFrame(_frame, _pixels, _stride);
            if (!window.IsCovered) window.Invalidate();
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
            window.SetFrame(null, IntPtr.Zero, 0);

        _frame?.Dispose();
        _frame = null;
        _hasFrame = false;
        NativeMemory.AlignedFree((void*)_pixels);
        _pixels = IntPtr.Zero;
    }

    private void ReleasePlayer()
    {
        if (!_youtubeDvrFailed && _hasFrame && HorarioEmReproducao is { } instante)
            _retomarDoHistorico = instante;
        _posicaoInicialDoPlayer = null;
        _consultaDaVarianteHls?.Cancel();
        _consultaDaVarianteHls = null;
        ResetSample();
        _youtubeDvr?.Dispose();
        _youtubeDvr = null;
        _player?.Dispose();
        _player = null;
        _d3d11?.Dispose();
        _d3d11 = null;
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

    public string? GetPlaybackFailure()
    {
        string? failure = _failure ?? _player?.GetPlaybackFailure();
        if (_requestedAudio && !_audioFallback && !_hasFrame && (failure != null || HasTimedOut))
        {
            _audioFallback = true;
            _failure = null;
            ReleasePlayer();
            _ = StartPlayerAsync();
            return _failure;
        }
        if (_enderecoDaVarianteHls is not null && !_hasFrame && (failure != null || HasTimedOut))
        {
            _enderecoDaVarianteHls = null;
            _failure = null;
            ReleasePlayer();
            _ = StartPlayerAsync();
            return _failure;
        }
        if (_youtubeDvr is not { } stream || (failure is null && !stream.HasEnded && !HasTimedOut))
            return failure;

        _youtubeDvrFailed = true;
        ReleasePlayer();
        _ = StartPlayerAsync();
        return _failure;
    }

    private void ResetSample()
    {
        _nextFrame = 0;
        _sampleStart = 0;
        _sampleFrames = 0;
        _longestGap = 0;
        PerformanceSummary = null;
    }

    public void SetImageAdjustments(int brightness, int contrast, int saturation, bool smoothEdges)
    {
        var color = new FrameColor(brightness, contrast, saturation);
        if (color == _color && smoothEdges == _smoothEdges) return;
        _color = color;
        _smoothEdges = smoothEdges;
        _redrawFrame = true;
        if (!IsSuspended && _player is not null) QueueFrame();
    }

    public void SetOverlay(WallpaperInfo? info, bool mostrarSacadaJaponesa)
    {
        bool changed = false;
        foreach (WallpaperForm window in _windows)
            changed |= window.SetOverlay(info, mostrarSacadaJaponesa);
        if (changed && _d3d11 is not null && !IsSuspended)
        {
            _redrawFrame = true;
            QueueFrame();
        }
    }

    public void Dispose()
    {
        _startup?.Abort();
        _coverageTimer.Stop();
        ReleasePlayer();
        _coverageTimer.Tick -= CheckCoverage;
        foreach (WallpaperForm window in _windows)
            window.Dispose();
        _windows.Clear();
        _still?.Dispose();
        _cover?.Dispose();
    }
}
