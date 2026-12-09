using System.Drawing.Drawing2D;
using System.Drawing.Imaging;


namespace NaturalLifeWallpaper;

internal static class WeatherPanel
{
    internal static Bitmap RenderClock(WallpaperInfo info, Size screen)
    {
        float em = Math.Clamp(Math.Min(screen.Height * .145f, screen.Width * .24f), 20f, 310f);
        using var font = new FontFamily("Segoe UI");
        using var caption = new GraphicsPath();
        caption.AddString(info.Location, font, (int)FontStyle.Regular, em * .30f,
            PointF.Empty, StringFormat.GenericTypographic);
        using var digits = new GraphicsPath();
        if (info.Time is { } time)
            digits.AddString(time, font, (int)FontStyle.Bold, em, PointF.Empty, StringFormat.GenericTypographic);

        using var details = new GraphicsPath();
        var detailText = string.Join("  ·  ", new[] { info.Date, info.Temperature }.OfType<string>());
        if (detailText.Length > 0)
            details.AddString(detailText, font, (int)FontStyle.Regular, em * .18f, PointF.Empty, StringFormat.GenericTypographic);
        var detail = details.GetBounds();
        var city = caption.GetBounds();
        var clock = digits.GetBounds();
        float width = Math.Max(1, Math.Max(detail.Width, Math.Max(city.Width, clock.Width)));
        float scale = Math.Min(1, Math.Max(1, screen.Width * .8f) / width);
        float gap = clock.Height > 0 ? em * .14f : 0;
        float detailGap = detail.Height > 0 ? em * .10f : 0;
        const int padding = 5;
        var bitmap = new Bitmap((int)Math.Ceiling(width * scale) + 2 * padding,
            (int)Math.Ceiling((clock.Height + gap + city.Height + detailGap + detail.Height) * scale) + 2 * padding,
            PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var ink = new SolidBrush(Color.FromArgb(176, 255, 255, 255));
        void DrawLine(GraphicsPath path, RectangleF bounds, float top)
        {
            if (path.PointCount == 0) return;
            using var position = new Matrix(scale, 0, 0, scale,
                padding + ((width - bounds.Width) / 2 - bounds.Left) * scale,
                padding + (top - bounds.Top) * scale);
            path.Transform(position);
            graphics.FillPath(ink, path);
        }
        DrawLine(digits, clock, 0);
        DrawLine(caption, city, clock.Height + gap);
        DrawLine(details, detail, clock.Height + gap + city.Height + detailGap);
        return bitmap;
    }
}
