using System.Numerics;
using System.Runtime.InteropServices;

namespace NaturalLifeWallpaper;

internal readonly record struct FrameColor(int Brightness, int Contrast, int Saturation)
{
    // mpv supplies top-down BGR0. Its 64-byte row alignment lets each vector
    // include the unused padding at the row end without reading past the surface.
    public unsafe void Apply(IntPtr buffer, int stride, int height)
    {
        if (this == default) return;

        // Keep four fractional bits of luminance and round only after mixing channels.
        const int scale = 1 << 14;
        double gain = 1 + Contrast / 100d;
        double chroma = 1 + Saturation / 100d;
        var color = new Vector<int>((int)Math.Round(scale * gain * chroma));
        var gray = new Vector<int>((int)Math.Round(scale / 16 * gain * (1 - chroma)));
        var offset = new Vector<int>((int)Math.Round(scale * 255 * (Brightness / 100d + (1 - gain) / 2)) + scale / 2);
        var mask = new Vector<int>(255);
        var pixels = new Span<int>((void*)buffer, checked(stride / 4 * height));
        var blocks = MemoryMarshal.Cast<int, Vector<int>>(pixels);

        foreach (ref var block in blocks)
        {
            var b = block & mask;
            var g = (block >> 8) & mask;
            var r = (block >> 16) & mask;
            var common = offset;
            if (Saturation != 0)
            {
                var luminance = (r * 218 + g * 732 + b * 74 + new Vector<int>(32)) >> 6;
                common += luminance * gray;
            }
            block = Channel(r, color, common) << 16 | Channel(g, color, common) << 8 | Channel(b, color, common);
        }
    }

    private static Vector<int> Channel(Vector<int> channel, Vector<int> gain, Vector<int> offset) =>
        Vector.Min(new Vector<int>(255), Vector.Max(Vector<int>.Zero, (channel * gain + offset) >> 14));
}
