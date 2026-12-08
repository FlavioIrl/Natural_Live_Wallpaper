using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace NaturalLifeWallpaper;

internal static class WeatherPanel
{
    internal static Bitmap Render(WallpaperInfo info, int pixelWidth, int dpi)
    {
        float scale = dpi / 96f;
        float width = pixelWidth / scale;
        var weather = info.Weather;
        string details = string.Join("   ·   ", new[]
        {
            weather?.Humidity is double humidity ? $"Umidade {humidity:0}%" : null,
            weather?.WindSpeed is double wind ? $"Vento {wind:0} km/h" : null
        }.OfType<string>());
        string calendar = string.Join("   ·   ", new[] { info.Date,
            info.WeatherTime is { } observed ? $"Clima às {observed}" : null }.OfType<string>());
        int height = 49 + (weather is null ? 0 : 67)
            + (weather?.ApparentTemperature is null ? 0 : 19)
            + (details.Length == 0 ? 0 : 21) + (calendar.Length == 0 ? 0 : 21);
        var result = new Bitmap(pixelWidth, (int)Math.Ceiling(height * scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(result);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var bounds = new RectangleF(.75f, .75f, Math.Max(1, width - 1.5f), height - 1.5f);
        float diameter = Math.Min(26, bounds.Width);
        using var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        using var glass = new LinearGradientBrush(bounds, Color.FromArgb(225, 44, 54, 58), Color.FromArgb(230, 18, 25, 27), 65f);
        using var silver = new Pen(Color.FromArgb(148, 200, 211, 214));
        using var divider = new Pen(Color.FromArgb(70, 200, 211, 214));
        using var mint = new SolidBrush(Color.FromArgb(117, 245, 185));
        using var muted = new SolidBrush(Color.FromArgb(216, 224, 226));
        using var heading = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
        using var normal = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
        using var temperature = new Font("Segoe UI", 25, FontStyle.Bold, GraphicsUnit.Pixel);
        using var icon = new Font("Segoe UI Symbol", 33, GraphicsUnit.Pixel);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };

        void Text(string value, Font font, Brush brush, float x, float y, float w, float h) =>
            g.DrawString(value, font, brush, new RectangleF(x, y, Math.Max(1, w), h), format);

        g.FillPath(glass, path);
        g.DrawPath(silver, path);
        float clockWidth = info.Time is null ? 0 : 54;
        Text(info.Location, heading, Brushes.White, 14, 8, width - 28 - clockWidth, 28);
        if (info.Time is { } time)
            Text(time, heading, mint, width - 62, 8, 55, 28);
        int y = 39;
        if (weather is not null)
        {
            g.DrawLine(divider, 14, y, width - 14, y);
            Text(weather.Symbol, icon, mint, 14, y + 6, 52, 56);
            Text(CurrentWeather.FormatTemperature(weather.Temperature), temperature, Brushes.White, 70, y + 3, width - 84, 36);
            Text(weather.Condition, normal, muted, 71, y + 37, width - 85, 23);
            y += 67;
            if (weather.ApparentTemperature is double feelsLike)
            {
                Text($"Sensação de {CurrentWeather.FormatTemperature(feelsLike)}", normal, muted, 14, y, width - 28, 19);
                y += 19;
            }
            if (details.Length > 0)
            {
                Text(details, normal, muted, 14, y, width - 28, 21);
                y += 21;
            }
        }
        if (calendar.Length > 0)
            Text(calendar, normal, muted, 14, y, width - 28, 21);
        return result;
    }
}
