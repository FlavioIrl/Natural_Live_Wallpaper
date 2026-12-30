using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

internal sealed record WallpaperInfo(
    string Location, string? Secondary, string? Time, string? Date, string? Temperature);

internal sealed class WallpaperForm : Form
{
    private IntPtr _desktopHost;
    private WallpaperInfo? _overlay;
    private bool _mostrarSacadaJaponesa;
    private readonly Stopwatch _tempoDaLanterna = new();
    private System.Windows.Forms.Timer? _animacaoDaReconexao;
    private bool _aguardandoQuadroDaReconexao;
    private Bitmap? _overlayImage;
    private Size _overlayScreenSize;
    private Control? _videoSurface;
    private bool _isCovered;
    private readonly Bitmap? _cover;
    private readonly string _location;
    private bool _paused;
    private Bitmap? _still;

    // Shared by all monitors and owned by WallpaperSession.
    public void SetStill(Bitmap? still)
    {
        _still = still;
        Invalidate();
    }

    public Screen Monitor { get; }
    public IntPtr DesktopHost => _desktopHost;
    internal bool UsesComposition { get; private set; }
    private IntPtr _insertAfter;
    private bool _softwareWallpaper;
    private IntPtr _videoStyle;

    internal void BeginComposition()
    {
        if (!_softwareWallpaper) return;
        DesktopWindow.RestoreStyle(Handle, _videoStyle);
        _softwareWallpaper = false;
    }

    internal void EnableSoftwareWallpaper()
    {
        if (!UsesComposition || _softwareWallpaper) return;
        _videoStyle = DesktopWindow.EnableRedirectedPainting(Handle);
        _softwareWallpaper = true;
        Invalidate();
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsCovered
    {
        get => _isCovered;
        set
        {
            if (_isCovered == value)
                return;

            _isCovered = value;
            AtualizarMovimentoDaLanterna();
            if (!value)
                Invalidate();
        }
    }
    private Bitmap? Frame;
    private IntPtr _framePixels;
    private DibHeader _dib;

    // StretchDIBits uses the padded storage width to compute the pitch.
    // Its source rectangle excludes those padding pixels.
    public void SetFrame(Bitmap? frame, IntPtr pixels, int stride)
    {
        Frame = frame;
        _framePixels = pixels;
        _dib = new DibHeader { Size = 40, Width = stride / 4, Height = -(frame?.Height ?? 0), Planes = 1, Bits = 32 };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int PixelsPerMeterX, PixelsPerMeterY;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern int StretchDIBits(IntPtr dc, int x, int y, int w, int h,
        int srcX, int srcY, int srcW, int srcH, IntPtr pixels, ref DibHeader info, uint usage, uint rasterOp);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, out Point previous);

    private bool CopyVideo(Graphics graphics, Rectangle target, Size source)
    {
        const int halftone = 4;
        const uint sourceCopy = 0x00CC0020;
        IntPtr dc = graphics.GetHdc();
        int previous = SetStretchBltMode(dc, halftone);
        bool originSet = SetBrushOrgEx(dc, 0, 0, out Point origin);
        try
        {
            return StretchDIBits(dc, target.X, target.Y, target.Width, target.Height, 0, 0,
                source.Width, source.Height, _framePixels, ref _dib, 0, sourceCopy) > 0;
        }
        finally
        {
            if (previous != 0) SetStretchBltMode(dc, previous);
            if (originSet) SetBrushOrgEx(dc, origin.X, origin.Y, out _);
            graphics.ReleaseHdc(dc);
        }
    }

    public WallpaperForm(Screen monitor, string location, Bitmap? cover)
    {
        _location = location;
        _cover = cover;
        Monitor = monitor;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = monitor.Bounds;
        BackColor = ThemeColors.ForDrawing("WallpaperBackgroundColor");
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x00000080;
            const int WS_EX_APPWINDOW = 0x00040000;
            var parameters = base.CreateParams;
            parameters.ExStyle = (parameters.ExStyle & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW;
            return parameters;
        }
    }

    internal IntPtr VideoHandle
    {
        get
        {
            if (_videoSurface is null)
            {
                _videoSurface = new VideoSurface
                {
                    Bounds = ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                    Visible = false, TabStop = false
                };
                Controls.Add(_videoSurface);
            }
            return _videoSurface.Handle;
        }
    }

    internal void ShowVideoSurface(bool visible)
    {
        if (_videoSurface is null || _videoSurface.Visible == visible) return;
        _videoSurface.Visible = visible;
        if (!visible) Invalidate();
    }

    private sealed class VideoSurface : Control
    {
        public VideoSurface() => SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint, true);
    }

    public bool SetOverlay(WallpaperInfo? info, bool mostrarSacadaJaponesa)
    {
        if (_overlay == info && _mostrarSacadaJaponesa == mostrarSacadaJaponesa)
            return false;

        _overlayImage?.Dispose();
        _overlayImage = null;
        _overlay = info;
        _mostrarSacadaJaponesa = mostrarSacadaJaponesa;
        AtualizarMovimentoDaLanterna();
        Invalidate();
        return true;
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        _aguardandoQuadroDaReconexao = !paused;
        AtualizarMovimentoDaLanterna();
        if (paused) ShowVideoSurface(false);
        Invalidate();
    }

    internal void ConfirmarPrimeiroQuadro()
    {
        if (!_aguardandoQuadroDaReconexao) return;
        _aguardandoQuadroDaReconexao = false;
        _animacaoDaReconexao?.Stop();
    }

    public void ShowWallpaper()
    {
        _desktopHost = DesktopWindow.Attach(Handle, Monitor.Bounds, out _insertAfter);
        UsesComposition = _insertAfter != IntPtr.Zero;
        // The raised desktop also needs redirected GDI painting before the first
        // DirectComposition presentation and while the video device is released.
        EnableSoftwareWallpaper();
        Show();
        DesktopWindow.PositionChild(Handle, _desktopHost, Monitor.Bounds, _insertAfter);
        Refresh();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Bitmap? frame = Frame;
        if ((IsCovered && _still is null) || _videoSurface?.Visible == true || ClientSize.Width == 0 || ClientSize.Height == 0)
            return;

        if (frame is null || _paused)
        {
            if (_still is not null)
            {
                e.Graphics.DrawImage(_still, FillBounds(_still.Size));
                if (_mostrarSacadaJaponesa)
                    DrawOverlay(e.Graphics);
                return;
            }
            if (_cover is not null)
                e.Graphics.DrawImage(_cover, FillBounds(_cover.Size));
            else
                e.Graphics.Clear(ThemeColors.ForDrawing("WallpaperLoadingBackgroundColor"));
            if (_mostrarSacadaJaponesa)
                DrawOverlay(e.Graphics);
            DrawPlaybackStatus(e.Graphics);
            return;
        }

        var destination = FillBounds(frame.Size);
        if (!CopyVideo(e.Graphics, destination, frame.Size))
        {
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            e.Graphics.DrawImage(frame, destination, 0, 0, frame.Width, frame.Height, GraphicsUnit.Pixel);
        }

        DrawOverlay(e.Graphics);
    }

    private void DrawOverlay(Graphics graphics)
    {
        if (GetOverlayImage() is { } overlay)
            graphics.DrawImageUnscaled(overlay, (ClientSize.Width - overlay.Width) / 2,
                (ClientSize.Height - overlay.Height) / 2);

        if (_mostrarSacadaJaponesa)
        {
            var estado = graphics.Save();
            var escala = SacadaDoFuji.EscalaNaTela(ClientSize);
            var apoio = SacadaDoFuji.ApoioDaLanterna;
            var recorte = SacadaDoFuji.ApoioNoRecorte;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.ScaleTransform(escala.Width, escala.Height);
            graphics.TranslateTransform(apoio.X, apoio.Y);
            graphics.RotateTransform(AnguloDaLanterna);
            graphics.DrawImage(SacadaDoFuji.Lanterna, -recorte.X, -recorte.Y,
                SacadaDoFuji.Lanterna.Width, SacadaDoFuji.Lanterna.Height);
            graphics.Restore(estado);
        }
    }

    internal bool MostrarSacadaJaponesa => _mostrarSacadaJaponesa;
    internal float AnguloDaLanterna => 2f * (float)Math.Sin(2 * Math.PI * _tempoDaLanterna.Elapsed.TotalSeconds / 6.5);

    private void AtualizarMovimentoDaLanterna()
    {
        if (!_mostrarSacadaJaponesa)
            _tempoDaLanterna.Reset();
        else if (_paused || IsCovered)
            _tempoDaLanterna.Stop();
        else
            _tempoDaLanterna.Start();

        if (_tempoDaLanterna.IsRunning && _aguardandoQuadroDaReconexao)
        {
            if (_animacaoDaReconexao is null)
            {
                _animacaoDaReconexao = new System.Windows.Forms.Timer { Interval = 33 };
                _animacaoDaReconexao.Tick += (_, _) => Invalidate();
            }
            _animacaoDaReconexao.Start();
        }
        else
        {
            _animacaoDaReconexao?.Stop();
        }
    }

    private void DrawPlaybackStatus(Graphics graphics)
    {
        using var shade = new SolidBrush(ThemeColors.ForDrawing("WallpaperStatusBackgroundColor"));
        graphics.FillRectangle(shade, ClientRectangle);
        using var title = new Font("Segoe UI", 22, FontStyle.Bold);
        using var caption = new Font("Segoe UI", 13);
        int center = ClientSize.Height / 2;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(graphics, _location, title, new Rectangle(12, center - title.Height,
            Math.Max(1, ClientSize.Width - 24), title.Height + 4), ThemeColors.ForDrawing("WallpaperStatusTitleColor"), flags);
        string status = _paused ? "Reprodução pausada" : "Conectando à transmissão" + new string('.', 1 + (int)(Environment.TickCount64 / 500 % 3));
        TextRenderer.DrawText(graphics, status, caption, new Rectangle(0, center + 8, ClientSize.Width,
            caption.Height + 4), ThemeColors.ForDrawing("WallpaperStatusCaptionColor"), flags);
    }

    private Rectangle FillBounds(Size size)
    {
        double scale = Math.Max((double)ClientSize.Width / size.Width, (double)ClientSize.Height / size.Height);
        int width = (int)Math.Ceiling(size.Width * scale);
        int height = (int)Math.Ceiling(size.Height * scale);
        return new Rectangle((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
    }

    internal Bitmap? GetOverlayImage()
    {
        if ((_overlay is null && !_mostrarSacadaJaponesa) || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return null;

        if (_overlayImage is null || _overlayScreenSize != ClientSize)
        {
            var replacement = _mostrarSacadaJaponesa
                ? SacadaDoFuji.Renderizar(ClientSize, _overlay)
                : WeatherPanel.RenderClock(_overlay!, ClientSize);
            _overlayImage?.Dispose();
            _overlayImage = replacement;
            _overlayScreenSize = ClientSize;
        }
        return _overlayImage;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animacaoDaReconexao?.Dispose();
            _overlayImage?.Dispose();
        }
        base.Dispose(disposing);
    }
    private static class DesktopWindow
    {
        private const uint WorkerWMessage = 0x052C;
        private const uint SendMessageTimeoutFlags = 0;
        private const int WindowStyleIndex = -16;
        private const int ExtendedStyleIndex = -20;
        private const long NoRedirectionBitmap = 0x00200000;
        private const long ChildWindowStyle = 0x40000000L;
        private const long PopupWindowStyle = unchecked((int)0x80000000);
        private const uint KeepZOrder = 0x0004;
        private const uint NoActivate = 0x0010;
        private const uint FrameChanged = 0x0020;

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

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ScreenToClient(IntPtr window, ref Point point);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte opacity, uint flags);

        internal static void RestoreStyle(IntPtr window, IntPtr style)
        {
            Marshal.SetLastPInvokeError(0);
            if (SetWindowLongPtr(window, ExtendedStyleIndex, style) == IntPtr.Zero &&
                Marshal.GetLastPInvokeError() != 0)
                throw new InvalidOperationException("Não foi possível restaurar a saída de vídeo.");
        }

        internal static IntPtr EnableRedirectedPainting(IntPtr window)
        {
            const long layered = 0x00080000;
            const long transparent = 0x00000020;
            const uint useOpacity = 0x00000002;
            Marshal.SetLastPInvokeError(0);
            var current = GetWindowLongPtr(window, ExtendedStyleIndex);
            if (current == IntPtr.Zero && Marshal.GetLastPInvokeError() != 0)
                throw new InvalidOperationException("Não foi possível ler o estilo da saída por software.");
            var style = new IntPtr((current.ToInt64() & ~NoRedirectionBitmap) | layered | transparent);
            Marshal.SetLastPInvokeError(0);
            if (SetWindowLongPtr(window, ExtendedStyleIndex, style) == IntPtr.Zero &&
                Marshal.GetLastPInvokeError() != 0)
                throw new InvalidOperationException("Não foi possível configurar a saída por software.");
            if (!SetLayeredWindowAttributes(window, 0, 255, useOpacity))
                throw new InvalidOperationException($"Não foi possível ativar a saída por software (Win32 {Marshal.GetLastPInvokeError()}).");
            return current;
        }

        public static IntPtr Attach(IntPtr window, Rectangle bounds, out IntPtr insertAfter)
        {
            insertAfter = IntPtr.Zero;
            IntPtr programManager = FindWindow("Progman", null);
            if (programManager == IntPtr.Zero)
                throw new InvalidOperationException("Não foi possível localizar o desktop do Windows.");

            SendMessageTimeout(programManager, WorkerWMessage, new IntPtr(0xD), new IntPtr(1),
                SendMessageTimeoutFlags, 1000, out _);

            IntPtr host = FindDesktopHost(programManager, out insertAfter);
            if (host == IntPtr.Zero)
            {
                // Explorer builds with the older layout can respond to the original message form.
                SendMessageTimeout(programManager, WorkerWMessage, IntPtr.Zero, IntPtr.Zero,
                    SendMessageTimeoutFlags, 1000, out _);
                host = FindDesktopHost(programManager, out insertAfter);
            }
            if (host == IntPtr.Zero)
                throw new InvalidOperationException("Não foi possível localizar a camada de wallpaper do desktop.");

            AttachChild(window, host, bounds, insertAfter);
            return host;
        }

        private static void AttachChild(IntPtr window, IntPtr parent, Rectangle bounds, IntPtr insertAfter)
        {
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

            Marshal.SetLastPInvokeError(0);
            IntPtr previousParent = SetParent(window, parent);
            if (previousParent == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                throw new InvalidOperationException("Não foi possível anexar a janela ao desktop do Windows.");

            PositionChild(window, parent, bounds, insertAfter, NoActivate | FrameChanged);
        }

        internal static void PositionChild(IntPtr window, IntPtr parent, Rectangle bounds,
            IntPtr insertAfter, uint flags = NoActivate)
        {
            var origin = new Point { X = bounds.Left, Y = bounds.Top };
            if (!ScreenToClient(parent, ref origin) ||
                !SetWindowPos(window, insertAfter, origin.X, origin.Y, bounds.Width, bounds.Height,
                    insertAfter == IntPtr.Zero ? flags | KeepZOrder : flags))
                throw new InvalidOperationException("Não foi possível posicionar a janela de wallpaper.");
        }

        private static IntPtr FindDesktopHost(IntPtr programManager, out IntPtr insertAfter)
        {
            IntPtr iconView = FindWindowEx(programManager, IntPtr.Zero, "SHELLDLL_DefView", null);
            bool raisedDesktop =
                (GetWindowLongPtr(programManager, ExtendedStyleIndex).ToInt64() & NoRedirectionBitmap) != 0;
            // Some Windows 11 shells expose the raised layout without the expected style bit.
            // A WorkerW and the icon view under the same Progman identify that layout.
            if (iconView != IntPtr.Zero &&
                (raisedDesktop || (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
                 FindWindowEx(programManager, iconView, "WorkerW", null) != IntPtr.Zero)))
            {
                insertAfter = iconView;
                return programManager;
            }

            insertAfter = IntPtr.Zero;
            return FindWallpaperHost();
        }

        private static IntPtr FindWallpaperHost()
        {
            IntPtr workerWindow = IntPtr.Zero;
            EnumWindows((topLevelWindow, _) =>
            {
                IntPtr shellView = FindWindowEx(topLevelWindow, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellView == IntPtr.Zero)
                    return true;

                IntPtr next = topLevelWindow;
                while ((next = FindWindowEx(IntPtr.Zero, next, "WorkerW", null)) != IntPtr.Zero)
                {
                    if (FindWindowEx(next, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero)
                    {
                        workerWindow = next;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
            return workerWindow;
        }
    }
}
