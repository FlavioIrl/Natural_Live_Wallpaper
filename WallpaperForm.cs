using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

internal sealed record WallpaperInfo(
    string Location, string? Time, string? Date, CurrentWeather? Weather, string? WeatherTime);

internal sealed class WallpaperForm : Form
{
    private MpvPlayer? _mpv;
    private string? _currentUrl;
    private bool _stabilize;
    private VideoQuality _quality;
    private WallpaperInfo? _overlayInfo;
    private Size _overlayViewport;

    public WallpaperForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen?.Bounds ?? SystemInformation.VirtualScreen;
        BackColor = Color.Black;
    }

    protected override bool ShowWithoutActivation => true;

    public string? GetVideoResolution() => _mpv?.GetVideoResolution();

    public void SetImageAdjustments(int brightness, int contrast, int saturation) =>
        _mpv?.SetImageAdjustments(brightness, contrast, saturation);

    public void SetLocationOverlay(WallpaperInfo? info)
    {
        Size viewport = ClientSize;
        if (_mpv is null || (info == _overlayInfo && (info is null || viewport == _overlayViewport)))
            return;

        _overlayInfo = info;
        _overlayViewport = viewport;
        _mpv.SetLocationOverlay(info, viewport.Width, viewport.Height);
    }

    public void Start(string url, bool stabilize, VideoQuality quality)
    {
        DesktopWindow.Attach(Handle, Bounds);
        StartPlayer(url, stabilize, quality);
    }

    public void Play(string url, bool stabilize, VideoQuality quality)
    {
        if (_mpv is null)
            throw new InvalidOperationException("O wallpaper ainda não foi inicializado.");

        if (_stabilize == stabilize && _quality == quality)
        {
            _mpv.Load(url);
            _currentUrl = url;
            return;
        }

        string previousUrl = _currentUrl
            ?? throw new InvalidOperationException("Não foi possível localizar o vídeo atual.");
        bool previousStabilize = _stabilize;
        VideoQuality previousQuality = _quality;

        _mpv.Dispose();
        _mpv = null;
        try
        {
            StartPlayer(url, stabilize, quality);
        }
        catch (Exception switchError)
        {
            try
            {
                StartPlayer(previousUrl, previousStabilize, previousQuality);
            }
            catch (Exception restoreError)
            {
                throw new AggregateException(
                    "Não foi possível aplicar as novas opções nem restaurar o wallpaper anterior.",
                    switchError,
                    restoreError);
            }

            throw;
        }
    }

    private void StartPlayer(string url, bool stabilize, VideoQuality quality)
    {
        var player = new MpvPlayer(Handle, stabilize, quality, Bounds.Height);
        try
        {
            player.Load(url);
        }
        catch
        {
            player.Dispose();
            throw;
        }

        _mpv = player;
        _overlayInfo = null;
        _currentUrl = url;
        _stabilize = stabilize;
        _quality = quality;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _mpv?.Dispose();
        _mpv = null;
        base.OnFormClosing(e);
    }

    private static class DesktopWindow
    {
        private const uint WorkerWMessage = 0x052C;
        private const uint SendMessageTimeoutFlags = 0;
        private const int WindowStyleIndex = -16;
        private const long ChildWindowStyle = 0x40000000L;
        private const long PopupWindowStyle = unchecked((int)0x80000000);
        private const uint SetWindowPosFlags = 0x0004 | 0x0010 | 0x0020;

        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindow(string? className, string? windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindowEx(
            IntPtr parent,
            IntPtr childAfter,
            string? className,
            string? windowName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr window,
            uint message,
            IntPtr wParam,
            IntPtr lParam,
            uint flags,
            uint timeout,
            out IntPtr result);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr window,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        public static void Attach(IntPtr window, Rectangle bounds)
        {
            IntPtr programManager = FindWindow("Progman", null);
            if (programManager == IntPtr.Zero)
                throw new InvalidOperationException("Não foi possível localizar o desktop do Windows.");

            SendMessageTimeout(programManager, WorkerWMessage, new IntPtr(0xD), new IntPtr(1),
                SendMessageTimeoutFlags, 1000, out _);

            IntPtr workerWindow = FindWallpaperHost();
            if (workerWindow == IntPtr.Zero)
                throw new InvalidOperationException("Não foi possível localizar a camada de wallpaper do desktop.");

            Marshal.SetLastPInvokeError(0);
            IntPtr previousParent = SetParent(window, workerWindow);
            if (previousParent == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                throw new InvalidOperationException("Não foi possível anexar a janela ao desktop do Windows.");

            Marshal.SetLastPInvokeError(0);
            IntPtr currentStyle = GetWindowLongPtr(window, WindowStyleIndex);
            if (currentStyle == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                throw new InvalidOperationException("Não foi possível ler as configurações da janela de wallpaper.");

            long style = currentStyle.ToInt64();
            style = (style & ~PopupWindowStyle) | ChildWindowStyle;
            Marshal.SetLastPInvokeError(0);
            IntPtr previousStyle = SetWindowLongPtr(window, WindowStyleIndex, new IntPtr(style));
            if (previousStyle == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                throw new InvalidOperationException("Não foi possível configurar a janela de wallpaper.");

            if (!SetWindowPos(window, IntPtr.Zero, 0, 0, bounds.Width, bounds.Height, SetWindowPosFlags))
                throw new InvalidOperationException("Não foi possível posicionar a janela de wallpaper.");
        }

        private static IntPtr FindWallpaperHost()
        {
            IntPtr workerWindow = IntPtr.Zero;
            EnumWindows((topLevelWindow, _) =>
            {
                IntPtr shellView = FindWindowEx(topLevelWindow, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellView == IntPtr.Zero)
                    return true;

                workerWindow = FindWindowEx(IntPtr.Zero, topLevelWindow, "WorkerW", null);
                return false;
            }, IntPtr.Zero);
            return workerWindow;
        }
    }
}
