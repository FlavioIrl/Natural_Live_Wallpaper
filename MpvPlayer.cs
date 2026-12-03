using System.Globalization;
using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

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
    private static extern void mpv_terminate_destroy(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_error_string(int error);

    private IntPtr _ctx;

    public MpvPlayer(IntPtr windowHandle, bool stabilize = false)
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
            ApplyPreset(NaturalPreset);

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
