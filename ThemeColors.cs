using Drawing = System.Drawing;
using Media = System.Windows.Media;

namespace NaturalLifeWallpaper;

internal static class ThemeColors
{
    internal static Drawing.Color ForDrawing(string key)
    {
        var color = (Media.Color)System.Windows.Application.Current.FindResource(key);
        return Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    internal static Drawing.Color OpaqueBrushColor(string key)
    {
        var brush = (Media.SolidColorBrush)System.Windows.Application.Current.FindResource(key);
        return Drawing.Color.FromArgb(brush.Color.R, brush.Color.G, brush.Color.B);
    }
}
