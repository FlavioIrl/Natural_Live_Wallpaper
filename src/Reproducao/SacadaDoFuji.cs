using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace NaturalLifeWallpaper;

internal static class SacadaDoFuji
{
    internal static Bitmap Renderizar(Size tela, WallpaperInfo? informacoes)
    {
        using var recurso = typeof(SacadaDoFuji).Assembly.GetManifestResourceStream("NaturalLifeWallpaper.SacadaMonteFuji.png")
            ?? throw new InvalidOperationException("A imagem da sacada do Monte Fuji não foi incluída no aplicativo.");
        using var sacada = new Bitmap(recurso);
        var imagem = new Bitmap(tela.Width, tela.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var desenho = Graphics.FromImage(imagem);
            desenho.InterpolationMode = InterpolationMode.HighQualityBicubic;
            desenho.DrawImage(sacada, new Rectangle(Point.Empty, tela), 0, 0, sacada.Width, sacada.Height, GraphicsUnit.Pixel);
            if (informacoes is not null)
            {
                using var relogio = WeatherPanel.RenderClock(informacoes, tela);
                desenho.DrawImageUnscaled(relogio, (tela.Width - relogio.Width) / 2, (tela.Height - relogio.Height) / 2);
            }
            return imagem;
        }
        catch
        {
            imagem.Dispose();
            throw;
        }
    }
}
