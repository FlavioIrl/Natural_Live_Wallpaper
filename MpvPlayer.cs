using System.Globalization;
using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

public enum VideoQuality { Automatic, Economy, High }

/// <summary>
/// Wrapper mínimo da libmpv. Renderiza o vídeo dentro de uma janela nativa (HWND) via opção "wid".
/// </summary>
public sealed class MpvPlayer : IDisposable
{
    private const string Dll = "libmpv-2.dll";

    private sealed record VideoPreset(
        int Brightness,
        int Contrast,
        int Saturation,
        int Gamma,
        string Scale,
        string CScale,
        double ScaleAntiring,
        bool Deband,
        int DebandIterations,
        int DebandThreshold,
        int DebandRange,
        int DebandGrain);

    private static readonly VideoPreset NaturalPreset = new(
        Brightness: 0,
        Contrast: 5,
        Saturation: 5,
        Gamma: 0,
        Scale: "lanczos",
        CScale: "lanczos",
        ScaleAntiring: 0.2,
        Deband: false,
        DebandIterations: 1,
        DebandThreshold: 48,
        DebandRange: 16,
        DebandGrain: 32);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_create();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_initialize(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_set_option_string(
        IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_command(IntPtr ctx, IntPtr[] args);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_get_property_string(
        IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_free(IntPtr data);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_terminate_destroy(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_error_string(int error);

    private IntPtr _ctx;

    public MpvPlayer(IntPtr windowHandle, bool stabilize = false,
        VideoQuality quality = VideoQuality.Automatic, int displayHeight = 1080)
    {
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero)
            throw new InvalidOperationException("Não foi possível criar o contexto do mpv.");

        try
        {
            SetOption("wid", windowHandle.ToInt64().ToString());
            SetOption("vo", "gpu");

            // Filtros de software (vf) não aceitam frames de hwdec "zero-copy".
            // Só quando a estabilização está ligada usamos a variante com cópia.
            SetOption("hwdec", stabilize ? "d3d11va-copy" : "auto-safe");

            SetOption("demuxer-max-bytes", "67108864");
            SetOption("demuxer-max-back-bytes", "8388608");
            SetOption("cache-secs", "20");
            SetOption("aid", "no");
            int target = quality switch
            {
                VideoQuality.Economy => 720,
                VideoQuality.High => 2160,
                _ => Math.Clamp(displayHeight, 1080, 2160)
            };
            SetOption("ytdl-format", FormattableString.Invariant($"bv*[height<={target}]/wv*"));
            SetOption("script-opts", "ytdl_hook-all_formats=no");
            ApplyPreset(quality == VideoQuality.Economy
                ? NaturalPreset
                : NaturalPreset with { Scale = "ewa_lanczossharp" });

            // vf só existe quando a estabilização está ligada
            if (stabilize)
                SetOption("vf", "lavfi=[deshake]");

            SetOption("osc", "no");
            SetOption("input-default-bindings", "no");
            SetOption("input-vo-keyboard", "no");

            Check(mpv_initialize(_ctx), "mpv_initialize");
        }
        catch
        {
            mpv_terminate_destroy(_ctx);
            _ctx = IntPtr.Zero;
            throw;
        }
    }

    public void Load(string url) => Command("loadfile", url);

    public string? GetVideoResolution()
    {
        string? height = GetProperty("video-params/h");
        string? width = GetProperty("video-params/w");
        return string.IsNullOrEmpty(height) || string.IsNullOrEmpty(width) ? null : $"{width} × {height}";
    }

    private string? GetProperty(string name)
    {
        IntPtr value = mpv_get_property_string(_ctx, name);
        try
        {
            return Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            if (value != IntPtr.Zero)
                mpv_free(value);
        }
    }

    internal void SetLocationOverlay(WallpaperInfo? info, int viewportWidth, int viewportHeight)
    {
        if (info is null)
        {
            Command("osd-overlay", "1", "none", "");
            return;
        }

        const int canvasHeight = 900;
        int canvasWidth = viewportHeight > 0
            ? Math.Max(1, (int)Math.Round(canvasHeight * (double)viewportWidth / viewportHeight))
            : 1600;
        int margin = Math.Clamp(canvasWidth / 28, 12, 27);
        int width = Math.Clamp(canvasWidth - 2 * margin, 32, 310);
        int x = Math.Max(0, canvasWidth - width - margin);
        int height = info.Weather is not null ? 175 : info.Date is not null ? 68 : 46;

        string panel = FormattableString.Invariant(
            $@"{{\an7\pos({x},{margin})\p1\bord1\shad0\1c&H131E18&\1a&HA8&\3c&HBDD4C4&\3a&HC8&}}"
        ) + FormattableString.Invariant(
            $"m 10 0 l {width - 10} 0 b {width - 4} 0 {width} 4 {width} 10 l {width} {height - 10} "
        ) + FormattableString.Invariant(
            $"b {width} {height - 4} {width - 4} {height} {width - 10} {height} l 10 {height} "
        ) + FormattableString.Invariant($"b 4 {height} 0 {height - 4} 0 {height - 10} l 0 10 b 0 4 4 0 10 0 ");
        int left = x + 15;
        int right = x + width - 15;
        int innerWidth = right - left;
        var rows = new List<string> { panel };
        rows.Add(OverlayText(info.Location, left, margin + 12, innerWidth - (info.Time is null ? 0 : 61),
            19, @"\b1\1c&HF4F7F2&"));
        if (info.Time is { } time)
            rows.Add(OverlayText(time, right, margin + 12, 55, 18, @"\1c&HBDDAA3&", alignRight: true));

        if (info.Weather is { } weather)
        {
            string symbol = weather switch
            {
                { Code: >= 95 } => "ϟ",
                { IsSnowy: true } => "❄",
                { IsRainy: true } => "☂",
                { Code: 0, IsDay: false } => "☾",
                { Code: 0 } => "☀",
                _ => "☁"
            };
            rows.Add(OverlayText(symbol, left + 6, margin + 38, Math.Min(76, innerWidth / 3),
                60, @"\1c&HBDDAA3&", fontFamily: "Segoe UI Symbol"));
            int readingWidth = innerWidth - 86;
            rows.Add(OverlayText(CurrentWeather.FormatTemperature(weather.Temperature), right, margin + 37,
                readingWidth, 40, @"\b1\1c&HF4F7F2&", alignRight: true));
            rows.Add(OverlayText(weather.Condition, right, margin + 80, readingWidth, 18, @"\1c&HE0EDE6&", alignRight: true));
            if (weather.ApparentTemperature is double feelsLike)
                rows.Add(OverlayText($"Sensação de {CurrentWeather.FormatTemperature(feelsLike)}", right, margin + 104,
                    readingWidth, 15, @"\1c&HCCDAD2&", alignRight: true));

            rows.Add(FormattableString.Invariant(
                $@"{{\an7\pos({left},{margin + 121})\p1\bord0\shad0\1c&HBDD4C4&\1a&HC0&}}m 0 0 l {innerWidth} 0 {innerWidth} 1 0 1"));
            if (weather.Humidity is double humidity)
                rows.Add(OverlayText($"Umidade {humidity:0}%", left, margin + 127, innerWidth / 2,
                    15, @"\1c&HE0EDE6&"));
            if (weather.WindSpeed is double wind)
                rows.Add(OverlayText($"Vento {wind:0} km/h", right, margin + 127, innerWidth / 2,
                    15, @"\1c&HE0EDE6&", alignRight: true));
            if (info.WeatherTime is { } weatherTime)
                rows.Add(OverlayText($"Dados de {weatherTime}", right, margin + 151, 113, 13,
                    @"\1c&HCCDAD2&", alignRight: true));
        }

        if (info.Date is { } date)
            rows.Add(OverlayText(date, left, margin + height - 24, 92, 12, @"\1c&HCCDAD2&"));

        Command("osd-overlay", "1", "ass-events", string.Join("\n", rows),
            canvasWidth.ToString(CultureInfo.InvariantCulture), canvasHeight.ToString(CultureInfo.InvariantCulture));
    }

    private static string OverlayText(string text, int x, int y, int availableWidth, int maxFontSize, string style,
        bool alignRight = false, string fontFamily = "Segoe UI")
    {
        string display = EscapeOverlayText(text);
        using var font = new System.Drawing.Font(fontFamily, maxFontSize, System.Drawing.GraphicsUnit.Pixel);
        int textWidth = System.Windows.Forms.TextRenderer.MeasureText(display, font,
            System.Drawing.Size.Empty, System.Windows.Forms.TextFormatFlags.NoPadding).Width;
        int scale = Math.Clamp(100 * availableWidth / Math.Max(1, textWidth + 8), 1, 100);
        return FormattableString.Invariant(
            $@"{{\an{(alignRight ? 9 : 7)}\pos({x},{y})\q2\fn{fontFamily}\fs{maxFontSize}\fscx{scale}\bord1.2\shad0\3c&H151C17&\3a&H36&{style}}}{display}");
    }

    // O texto do catálogo deve ser exibido literalmente pelo renderizador ASS.
    private static string EscapeOverlayText(string text) => text.Trim().Replace("\\", "＼")
        .Replace("{", "｛").Replace("}", "｝").Replace("\r", " ").Replace("\n", " ");

    public void SetImageAdjustments(int brightness, int contrast, int saturation)
    {
        Command("set", "brightness", brightness.ToString(CultureInfo.InvariantCulture));
        Command("set", "contrast", contrast.ToString(CultureInfo.InvariantCulture));
        Command("set", "saturation", saturation.ToString(CultureInfo.InvariantCulture));
    }

    private void SetOption(string name, string value) =>
        Check(mpv_set_option_string(_ctx, name, value), $"opção '{name}'");

    private void ApplyPreset(VideoPreset preset)
    {
        SetOption("brightness", preset.Brightness.ToString(CultureInfo.InvariantCulture));
        SetOption("contrast", preset.Contrast.ToString(CultureInfo.InvariantCulture));
        SetOption("saturation", preset.Saturation.ToString(CultureInfo.InvariantCulture));
        SetOption("gamma", preset.Gamma.ToString(CultureInfo.InvariantCulture));
        SetOption("scale", preset.Scale);
        SetOption("cscale", preset.CScale);
        SetOption("scale-antiring", preset.ScaleAntiring.ToString(CultureInfo.InvariantCulture));
        SetOption("deband", preset.Deband ? "yes" : "no");
        SetOption("deband-iterations", preset.DebandIterations.ToString(CultureInfo.InvariantCulture));
        SetOption("deband-threshold", preset.DebandThreshold.ToString(CultureInfo.InvariantCulture));
        SetOption("deband-range", preset.DebandRange.ToString(CultureInfo.InvariantCulture));
        SetOption("deband-grain", preset.DebandGrain.ToString(CultureInfo.InvariantCulture));
    }

    private void Command(params string[] args)
    {
        ObjectDisposedException.ThrowIf(_ctx == IntPtr.Zero, this);

        // mpv_command espera um array de strings UTF-8 terminado em NULL
        var ptrs = new IntPtr[args.Length + 1];
        for (int i = 0; i < args.Length; i++)
            ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);

        try
        {
            Check(mpv_command(_ctx, ptrs), $"comando '{args[0]}'");
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
                Marshal.FreeCoTaskMem(ptrs[i]);
        }
    }

    private static void Check(int result, string what)
    {
        if (result >= 0) return;
        string msg = Marshal.PtrToStringUTF8(mpv_error_string(result)) ?? "erro desconhecido";
        throw new InvalidOperationException($"mpv falhou em {what}: {msg} (código {result})");
    }

    public void Dispose()
    {
        if (_ctx == IntPtr.Zero) return;
        mpv_terminate_destroy(_ctx);
        _ctx = IntPtr.Zero;
    }
}
