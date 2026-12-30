using System.Drawing.Imaging;
using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace NaturalLifeWallpaper;

internal sealed class D3D11Wallpaper : IDisposable
{
    private const Format PixelFormat = Format.B8G8R8A8_UNorm;
    private readonly ID3D11Device _device = null!;
    private readonly ID3D11DeviceContext _context = null!;
    private readonly IDXGIFactory2 _factory = null!;
    private readonly ID3D11VertexShader _vertexShader = null!;
    private readonly ID3D11PixelShader _pixelShader = null!;
    private readonly ID3D11SamplerState _sampler = null!;
    private readonly ID3D11Buffer _constants = null!;
    private readonly Dictionary<WallpaperForm, Output> _outputs = [];
    private ID3D11Texture2D? _frame;
    private ID3D11ShaderResourceView? _frameView;
    private Size _frameSize;

    public IntPtr Device => _device.NativePointer;

    public D3D11Wallpaper()
    {
        try
        {
            D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                null!, out _device, out _, out _context).CheckError();
            _factory = CreateDXGIFactory1<IDXGIFactory2>();
            // D3D11 can expose a feature-level 10 device without Shader Model 5 support.
            string model = _device.FeatureLevel >= FeatureLevel.Level_11_0 ? "5_0" : "4_0";
            _vertexShader = _device.CreateVertexShader(Compiler.Compile(Shader, "Vertex", "Wallpaper", $"vs_{model}").Span);
            _pixelShader = _device.CreatePixelShader(Compiler.Compile(Shader, "Pixel", "Wallpaper", $"ps_{model}").Span);
            _sampler = _device.CreateSamplerState(SamplerDescription.LinearClamp);
            _constants = _device.CreateBuffer(96, BindFlags.ConstantBuffer);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Draw(MpvPlayer player, Size size, FrameColor color, IReadOnlyList<WallpaperForm> windows,
        bool ready, bool smoothEdges)
    {
        // libmpv also uses this immediate context and expects unused stages to be at their defaults.
        _context.ClearState();
        EnsureFrame(size);
        player.RenderTexture(_frame!.NativePointer);
        if (ready)
            DrawOutputs(size, color, windows, smoothEdges);
    }

    public void DrawSoftware(IntPtr pixels, int stride, Size size, FrameColor color,
        IReadOnlyList<WallpaperForm> windows, bool smoothEdges)
    {
        _context.ClearState();
        EnsureFrame(size);
        _context.UpdateSubresource(_frame!, 0, null, pixels, (uint)stride, 0);
        DrawOutputs(size, color, windows, smoothEdges);
    }

    private void EnsureFrame(Size size)
    {
        if (_frame is null || _frameSize != size)
        {
            _frameView?.Dispose();
            _frame?.Dispose();
            _frameView = null;
            _frame = _device.CreateTexture2D(Texture(size, BindFlags.RenderTarget | BindFlags.ShaderResource));
            _frameView = _device.CreateShaderResourceView(_frame);
            _frameSize = size;
        }
    }

    private void DrawOutputs(Size size, FrameColor color, IReadOnlyList<WallpaperForm> windows, bool smoothEdges)
    {
        _context.ClearState();
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vertexShader);
        _context.PSSetShader(_pixelShader);
        _context.PSSetSampler(0, _sampler);
        _context.PSSetConstantBuffer(0, _constants);
        _context.PSSetShaderResource(0, _frameView!);

        foreach (var window in windows)
        {
            if (window.IsCovered || window.ClientSize.Width <= 0 || window.ClientSize.Height <= 0)
            {
                if (_outputs.Remove(window, out var hiddenOutput)) hiddenOutput.Dispose();
                continue;
            }
            if (!_outputs.TryGetValue(window, out var output))
            {
                output = new Output(_device, _factory, window);
                _outputs.Add(window, output);
            }
            output.Draw(_context, _constants, size, color, smoothEdges);
        }
    }

    // Read back once at suspension. The staging texture never enters the render loop.
    public Bitmap? CaptureFrame(FrameColor color)
    {
        if (_frame is null) return null;
        var description = Texture(_frameSize, BindFlags.None);
        description.Usage = ResourceUsage.Staging;
        description.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = _device.CreateTexture2D(description);
        _context.CopyResource(staging, _frame);
        var data = _context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            using var source = new Bitmap(_frameSize.Width, _frameSize.Height, (int)data.RowPitch,
                System.Drawing.Imaging.PixelFormat.Format32bppRgb, data.DataPointer);
            var snapshot = (Bitmap)source.Clone();
            var bits = snapshot.LockBits(new Rectangle(Point.Empty, snapshot.Size),
                ImageLockMode.ReadWrite, snapshot.PixelFormat);
            try { color.Apply(bits.Scan0, bits.Stride, snapshot.Height); }
            finally { snapshot.UnlockBits(bits); }
            return snapshot;
        }
        finally { _context.Unmap(staging, 0); }
    }

    private static Texture2DDescription Texture(Size size, BindFlags bind) =>
        new(PixelFormat, (uint)size.Width, (uint)size.Height, 1, 1, bind);

    public void Dispose()
    {
        _context?.ClearState();
        foreach (var output in _outputs.Values) output.Dispose();
        _outputs.Clear();
        _frameView?.Dispose();
        _frame?.Dispose();
        _constants?.Dispose();
        _sampler?.Dispose();
        _pixelShader?.Dispose();
        _vertexShader?.Dispose();
        _context?.Flush();
        _factory?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }

    private readonly record struct Constants(Vector4 Crop, Vector4 Color, Vector4 Overlay, Vector4 Smoothing,
        Vector4 LanternTransform, Vector4 LanternPivot);

    private sealed class Output : IDisposable
    {
        private readonly ID3D11Device _device;
        private readonly WallpaperForm _window;
        private readonly IDXGISwapChain1 _swapChain;
        private IDCompositionDevice? _composition;
        private IDCompositionTarget? _compositionTarget;
        private IDCompositionVisual? _visual;
        private ID3D11RenderTargetView? _target;
        private ID3D11ShaderResourceView? _overlayView;
        private ID3D11ShaderResourceView? _lanternView;
        private Bitmap? _overlayImage;
        private Size _size;

        public Output(ID3D11Device device, IDXGIFactory2 factory, WallpaperForm window)
        {
            _device = device;
            _window = window;
            _size = window.ClientSize;
            var description = new SwapChainDescription1
            {
                Width = (uint)_size.Width,
                Height = (uint)_size.Height,
                Format = PixelFormat,
                BufferCount = 2,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                SwapEffect = window.UsesComposition ? SwapEffect.FlipSequential : SwapEffect.FlipDiscard,
                Scaling = Scaling.Stretch,
                AlphaMode = AlphaMode.Ignore
            };
            if (!window.UsesComposition)
            {
                _swapChain = factory.CreateSwapChainForHwnd(device, window.VideoHandle, description);
                return;
            }

            _swapChain = factory.CreateSwapChainForComposition(device, description);
            try
            {
                window.BeginComposition();
                _composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(null!);
                _composition.CreateTargetForHwnd(window.Handle, true, out _compositionTarget).CheckError();
                _composition.CreateVisual(out _visual).CheckError();
                _visual.SetContent(_swapChain).CheckError();
                _compositionTarget.SetRoot(_visual).CheckError();
                _composition.Commit().CheckError();
            }
            catch
            {
                _visual?.Dispose();
                _compositionTarget?.Dispose();
                _composition?.Dispose();
                _swapChain.Dispose();
                throw;
            }
        }

        public void Draw(ID3D11DeviceContext context, ID3D11Buffer constants, Size source, FrameColor color,
            bool smoothEdges)
        {
            Size size = _window.ClientSize;
            if (size != _size)
            {
                context.UnsetRenderTargets();
                _target?.Dispose();
                _target = null;
                _swapChain.ResizeBuffers(0, (uint)size.Width, (uint)size.Height, Format.Unknown, SwapChainFlags.None).CheckError();
                _size = size;
            }
            if (_target is null)
            {
                using var buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
                _target = _device.CreateRenderTargetView(buffer);
            }

            var overlay = _window.GetOverlayImage();
            if (!ReferenceEquals(overlay, _overlayImage))
            {
                _overlayView?.Dispose();
                _overlayView = null;
                if (overlay is not null)
                    _overlayView = CreateOverlayView(overlay);
                _overlayImage = overlay;
            }

            Vector4 lanternTransform = Vector4.Zero;
            Vector4 lanternPivot = Vector4.Zero;
            if (_window.MostrarSacadaJaponesa)
            {
                _lanternView ??= CreateOverlayView(SacadaDoFuji.Lanterna);
                var artScale = SacadaDoFuji.EscalaNaTela(size);
                var pivot = SacadaDoFuji.ApoioDaLanterna;
                var localPivot = SacadaDoFuji.ApoioNoRecorte;
                float angle = _window.AnguloDaLanterna * (MathF.PI / 180);
                lanternTransform = new Vector4(1 / artScale.Width, 1 / artScale.Height, MathF.Cos(angle), MathF.Sin(angle));
                lanternPivot = new Vector4(pivot.X, pivot.Y, localPivot.X, localPivot.Y);
            }
            else
            {
                _lanternView?.Dispose();
                _lanternView = null;
            }

            float scale = Math.Max((float)size.Width / source.Width, (float)size.Height / source.Height);
            float cropX = size.Width / (source.Width * scale);
            float cropY = size.Height / (source.Height * scale);
            var settings = new Constants(
                new Vector4(cropX, cropY, (1 - cropX) / 2, (1 - cropY) / 2),
                new Vector4(1 + color.Contrast / 100f, 1 + color.Saturation / 100f, color.Brightness / 100f, 0),
                overlay is null ? Vector4.Zero : new Vector4((size.Width - overlay.Width) / 2,
                    (size.Height - overlay.Height) / 2, overlay.Width, overlay.Height),
                new Vector4(0.5f / source.Width, 0.5f / source.Height,
                    smoothEdges ? Math.Clamp(scale - 1f, 0f, 1f) : 0f, 0f),
                lanternTransform, lanternPivot);

            context.UpdateSubresource(in settings, constants);
            context.PSSetShaderResource(1, _overlayView!);
            context.PSSetShaderResource(2, _lanternView!);
            context.RSSetViewport(0, 0, size.Width, size.Height);
            context.OMSetRenderTargets(_target);
            context.Draw(3, 0);
            // A busy monitor can skip this presentation without blocking the others.
            var result = _swapChain.Present(0, PresentFlags.DoNotWait);
            if (result == Vortice.DXGI.ResultCode.WasStillDrawing) return;
            result.CheckError();
            if (!_window.UsesComposition)
                _window.ShowVideoSurface(true);
        }

        private ID3D11ShaderResourceView CreateOverlayView(Bitmap bitmap)
        {
            var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using var texture = _device.CreateTexture2D(Texture(bitmap.Size, BindFlags.ShaderResource),
                    new SubresourceData(data.Scan0, (uint)data.Stride, 0));
                return _device.CreateShaderResourceView(texture);
            }
            finally { bitmap.UnlockBits(data); }
        }

        public void Dispose()
        {
            _window.ShowVideoSurface(false);
            _overlayView?.Dispose();
            _lanternView?.Dispose();
            _target?.Dispose();
            _visual?.Dispose();
            _compositionTarget?.Dispose();
            _composition?.Dispose();
            _swapChain.Dispose();
        }
    }

    private const string Shader = """
        Texture2D video : register(t0);
        Texture2D overlay : register(t1);
        Texture2D lantern : register(t2);
        SamplerState linearClamp : register(s0);
        cbuffer Settings : register(b0) {
            float4 crop;
            float4 color;
            float4 overlayBounds;
            float4 smoothing;
            float4 lanternTransform;
            float4 lanternPivot;
        };
        static const float3 lumaWeights = float3(0.2126, 0.7152, 0.0722);

        struct VertexOutput {
            float4 position : SV_Position;
            float2 uv : TEXCOORD0;
        };

        VertexOutput Vertex(uint vertex : SV_VertexID) {
            VertexOutput output;
            output.uv = float2((vertex << 1) & 2, vertex & 2);
            output.position = float4(output.uv * float2(2, -2) + float2(-1, 1), 0, 1);
            return output;
        }

        float4 Pixel(VertexOutput input) : SV_Target {
            float2 uv = input.uv * crop.xy + crop.zw;
            float3 rgb = video.Sample(linearClamp, uv).rgb;
            [branch] if (smoothing.z > 0) {
                float2 dx = float2(smoothing.x, 0);
                float2 dy = float2(0, smoothing.y);
                float3 left = video.SampleLevel(linearClamp, uv - dx, 0).rgb;
                float3 right = video.SampleLevel(linearClamp, uv + dx, 0).rgb;
                float3 top = video.SampleLevel(linearClamp, uv - dy, 0).rgb;
                float3 bottom = video.SampleLevel(linearClamp, uv + dy, 0).rgb;
                float xEdge = abs(dot(right - left, lumaWeights));
                float yEdge = abs(dot(bottom - top, lumaWeights));
                // Diagonals have a luminance gradient in both axes.
                float edge = smoothstep(0.025, 0.14, min(xEdge, yEdge));
                float3 neighbors = xEdge >= yEdge ? (left + right) * 0.5 : (top + bottom) * 0.5;
                rgb = lerp(rgb, neighbors, 0.25 * edge * smoothing.z);
            }
            float luminance = dot(rgb, lumaWeights);
            rgb = saturate((lerp(luminance.xxx, rgb, color.y) - 0.5) * color.x + 0.5 + color.z);
            int2 pixel = int2(input.position.xy) - int2(overlayBounds.xy);
            if (all(pixel >= 0) && all(pixel < int2(overlayBounds.zw))) {
                float4 layer = overlay.Load(int3(pixel, 0));
                rgb = rgb * (1 - layer.a) + layer.rgb;
            }
            [branch] if (lanternTransform.x > 0) {
                float2 delta = input.position.xy * lanternTransform.xy - lanternPivot.xy;
                float c = lanternTransform.z;
                float s = lanternTransform.w;
                float2 local = lanternPivot.zw + float2(c * delta.x + s * delta.y, -s * delta.x + c * delta.y);
                uint width, height;
                lantern.GetDimensions(width, height);
                float2 spriteUV = local / float2(width, height);
                if (all(spriteUV >= 0) && all(spriteUV < 1)) {
                    float4 light = lantern.SampleLevel(linearClamp, spriteUV, 0);
                    rgb = rgb * (1 - light.a) + light.rgb;
                }
            }
            return float4(rgb, 1);
        }
        """;
}
