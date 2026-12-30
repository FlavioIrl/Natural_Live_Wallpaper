using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

public enum VideoQuality { Performance, High, Low, Hd, FullHd, QuadHd }

internal sealed class MpvPlayer : IDisposable
{
    private const string Dll = "libmpv-2.dll";
    // Use installed capacity so the selected stream stays stable across pauses.
    private static readonly int PerformanceHeight =
        new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory <= 4UL * 1024 * 1024 * 1024
            ? 720 : 1080;

    private enum RenderParameterType { ApiType = 1, BlockForTargetTime = 12, SkipRendering = 13, Size = 17, Format = 18, Stride = 19, Pixels = 20, D3D11Init = 21, D3D11Target = 22 }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct RenderParameter(RenderParameterType type, IntPtr data)
    {
        public readonly RenderParameterType Type = type;
        public readonly IntPtr Data = data;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int mpv_render_context_create(out IntPtr renderer, IntPtr ctx, RenderParameter* parameters);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern ulong mpv_render_context_update(IntPtr renderer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RenderUpdate(IntPtr context);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_render_context_set_update_callback(IntPtr renderer, RenderUpdate? callback, IntPtr context);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int mpv_render_context_render(IntPtr renderer, RenderParameter* parameters);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_render_context_free(IntPtr renderer);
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

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_request_log_messages(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string level);

    private enum EventKind { None, LogMessage = 2, EndFile = 7 }

    [StructLayout(LayoutKind.Sequential)]
    private struct PlayerEvent
    {
        public EventKind Kind;
        public int Error;
        public ulong Reply;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LogMessage
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
    }

    private IntPtr _ctx;
    private IntPtr _renderer;
    private readonly RenderUpdate _onRenderUpdate;
    private bool _requiresYouTubeVerification;
    private string? _playbackFailure;

    public unsafe MpvPlayer(bool stabilize, VideoQuality quality, Action requestFrame, IntPtr device = default,
        bool loopVideo = false, bool useFirefoxSession = false)
    {
        _onRenderUpdate = _ => requestFrame();
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero)
            throw new InvalidOperationException("Não foi possível criar o contexto do mpv.");

        try
        {
            SetOption("vo", "libmpv");
            SetOption("hwdec", device == IntPtr.Zero ? "d3d11va-copy" : "d3d11va");
            SetOption("demuxer-max-bytes", "67108864");
            SetOption("demuxer-max-back-bytes", "8388608");
            SetOption("cache-secs", "20");
            SetOption("cache-pause", "yes");
            // Let live playback start as soon as frames arrive. Keep buffering on underruns.
            SetOption("cache-pause-initial", loopVideo ? "yes" : "no");
            SetOption("cache-pause-wait", "3");
            SetOption("aid", "no");
            if (loopVideo) SetOption("loop-file", "inf");
            bool highQuality = quality == VideoQuality.High;
            SetOption("ytdl-format", highQuality ? "bv*" :
                $"bv*[height<={ResolucaoDeVideo.Altura(quality) ?? PerformanceHeight}]/wv*");
            string extractorOptions = highQuality ? "format-sort=%10%height,fps,format-sort-force="
                : "format-sort=%7%res,fps";
            if (useFirefoxSession) extractorOptions += ",cookies-from-browser=firefox,js-runtimes=node";
            SetOption("ytdl-raw-options", extractorOptions);
            SetOption("script-opts", "ytdl_hook-all_formats=no");
            // vf só existe quando a estabilização está ligada
            if (stabilize)
                SetOption("vf", "lavfi=[deshake]");

            SetOption("osc", "no");
            SetOption("input-default-bindings", "no");
            SetOption("input-vo-keyboard", "no");

            Check(mpv_initialize(_ctx), "mpv_initialize");
            Check(mpv_request_log_messages(_ctx, "error"), "mpv_request_log_messages");

            fixed (byte* api = device == IntPtr.Zero ? "sw"u8 : "d3d11"u8)
            {
                RenderParameter* parameters = stackalloc RenderParameter[]
                {
                    new(RenderParameterType.ApiType, (IntPtr)api),
                    device == IntPtr.Zero ? default : new(RenderParameterType.D3D11Init, (IntPtr)(&device)),
                    default
                };
                Check(mpv_render_context_create(out _renderer, _ctx, parameters), "criação da saída de vídeo");
                mpv_render_context_set_update_callback(_renderer, _onRenderUpdate, IntPtr.Zero);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Load(string url, int volume, VideoQuality quality)
    {
        if (ResolucoesDePlataforma.Suporta(url))
            Command("set", "ytdl-format", FormatoDaPlataforma(quality, volume > 0));
        if (volume > 0) SetOriginalVolume(volume);
        Command("loadfile", url);
    }

    private static string FormatoDaPlataforma(VideoQuality qualidade, bool comAudio)
    {
        static string Formato(string filtro, bool comAudio) => comAudio
            ? $"bv{filtro}+ba/b{filtro}/bv*{filtro}"
            : $"bv*{filtro}";

        string automatico = $"{Formato($"[height<={PerformanceHeight}]", comAudio)}/wv*";
        return ResolucaoDeVideo.Altura(qualidade) is int altura
            ? $"{Formato($"[height={altura}]", comAudio)}/{automatico}"
            : automatico;
    }

    private bool _audioEnabled;
    public void SetOriginalVolume(int volume)
    {
        Command("set", "volume", Math.Clamp(volume, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_audioEnabled == (volume > 0)) return;
        Command("set", "aid", volume > 0 ? "auto" : "no");
        _audioEnabled = volume > 0;
    }

    public bool HasAudioTrack
    {
        get
        {
            int.TryParse(GetProperty("track-list/count"), out int count);
            for (int i = 0; i < count; i++)
                if (GetProperty($"track-list/{i}/type") == "audio") return true;
            return false;
        }
    }

    public bool AudioPlaying => !string.IsNullOrEmpty(GetProperty("audio-params/samplerate"));

    internal string? GetPlaybackFailure()
    {
        const int endFileError = 4;
        while (true)
        {
            var playerEvent = Marshal.PtrToStructure<PlayerEvent>(mpv_wait_event(_ctx, 0));
            switch (playerEvent.Kind)
            {
                case EventKind.None:
                    return _playbackFailure;
                case EventKind.LogMessage:
                    var log = Marshal.PtrToStructure<LogMessage>(playerEvent.Data);
                    string? message = Marshal.PtrToStringUTF8(log.Text);
                    _requiresYouTubeVerification |=
                        message?.Contains("sign in to confirm", StringComparison.OrdinalIgnoreCase) == true;
                    break;
                case EventKind.EndFile when Marshal.ReadInt32(playerEvent.Data) == 0:
                    _playbackFailure = "A transmissão terminou.";
                    break;
                case EventKind.EndFile when Marshal.ReadInt32(playerEvent.Data) == endFileError:
                    _playbackFailure = _requiresYouTubeVerification
                        ? "O YouTube pediu verificação para liberar esta transmissão."
                        : "O player não conseguiu abrir a transmissão.";
                    break;
            }
        }
    }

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

    // Consume the update without drawing it so libmpv continues scheduling frames.
    public unsafe void SkipFrame()
    {
        int skip = 1, block = 0;
        RenderParameter* parameters = stackalloc RenderParameter[]
        {
            new(RenderParameterType.SkipRendering, (IntPtr)(&skip)),
            new(RenderParameterType.BlockForTargetTime, (IntPtr)(&block)),
            default
        };
        Check(mpv_render_context_render(_renderer, parameters), "limite de quadros");
    }

    public bool HasFrameUpdate() => (mpv_render_context_update(_renderer) & 1) != 0;

    public string? HardwareDecoder => GetProperty("hwdec-current");
    public bool IsBuffering => GetProperty("paused-for-cache") == "yes";
    public double? SegundosDeReproducao => double.TryParse(GetProperty("time-pos"),
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double segundos)
        && double.IsFinite(segundos) ? segundos : null;
    public double SourceFps => double.TryParse(GetProperty("container-fps"),
        System.Globalization.CultureInfo.InvariantCulture, out double fps) ? fps : 0;

    public unsafe void RenderTexture(IntPtr texture)
    {
        int blockForTargetTime = 0;
        RenderParameter* parameters = stackalloc RenderParameter[]
        {
            new(RenderParameterType.D3D11Target, (IntPtr)(&texture)),
            new(RenderParameterType.BlockForTargetTime, (IntPtr)(&blockForTargetTime)),
            default
        };
        Check(mpv_render_context_render(_renderer, parameters), "renderização Direct3D 11");
    }

    public unsafe void RenderFrame(IntPtr pixels, Size size, int stride)
    {
        int* dimensions = stackalloc int[] { size.Width, size.Height };
        nuint rowBytes = (nuint)stride;
        int blockForTargetTime = 0;
        fixed (byte* format = "bgr0"u8)
        {
            RenderParameter* parameters = stackalloc RenderParameter[]
            {
                new(RenderParameterType.Size, (IntPtr)dimensions),
                new(RenderParameterType.Format, (IntPtr)format),
                new(RenderParameterType.Stride, (IntPtr)(&rowBytes)),
                new(RenderParameterType.Pixels, pixels),
                new(RenderParameterType.BlockForTargetTime, (IntPtr)(&blockForTargetTime)),
                default
            };
            Check(mpv_render_context_render(_renderer, parameters), "renderização do vídeo");
        }
    }

    public Size GetDisplaySize() =>
        int.TryParse(GetProperty("video-out-params/dw"), out int width) &&
        int.TryParse(GetProperty("video-out-params/dh"), out int height) &&
        width > 0 && height > 0 ? new Size(width, height) : Size.Empty;

    private void SetOption(string name, string value) =>
        Check(mpv_set_option_string(_ctx, name, value), $"opção '{name}'");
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
        if (_renderer != IntPtr.Zero)
        {
            mpv_render_context_set_update_callback(_renderer, null, IntPtr.Zero);
            mpv_render_context_free(_renderer);
            _renderer = IntPtr.Zero;
        }
        mpv_terminate_destroy(_ctx);
        _ctx = IntPtr.Zero;
    }
}
