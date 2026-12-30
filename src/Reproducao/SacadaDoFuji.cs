using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace NaturalLifeWallpaper;

internal static class SacadaDoFuji
{
    // Coordenadas na arte original. O eixo fica no elo preso ao suporte.
    private static readonly Rectangle AreaDaLanterna = new(1220, 125, 290, 430);
    internal static readonly Point ApoioDaLanterna = new(1400, 187);
    internal static Point ApoioNoRecorte => ApoioDaLanterna - new Size(AreaDaLanterna.Location);
    private static readonly Lazy<(Bitmap Sacada, Bitmap Lanterna)> Camadas = new(CarregarCamadas);

    internal static Bitmap Lanterna => Camadas.Value.Lanterna;
    internal static SizeF EscalaNaTela(Size tela) =>
        new((float)tela.Width / Camadas.Value.Sacada.Width, (float)tela.Height / Camadas.Value.Sacada.Height);

    private static (Bitmap Sacada, Bitmap Lanterna) CarregarCamadas()
    {
        using var recurso = typeof(SacadaDoFuji).Assembly.GetManifestResourceStream("NaturalLifeWallpaper.SacadaMonteFuji.png")
            ?? throw new InvalidOperationException("A imagem da sacada do Monte Fuji não foi incluída no aplicativo.");
        using var original = new Bitmap(recurso);
        var sacada = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppPArgb);
        var lanterna = new Bitmap(AreaDaLanterna.Width, AreaDaLanterna.Height, PixelFormat.Format32bppPArgb);
        using var silhueta = new GraphicsPath();
        silhueta.AddPolygon(new Point[]
        {
            new(168, 62), new(190, 61), new(192, 75), new(187, 80), new(193, 92),
            new(188, 102), new(192, 111), new(190, 118), new(204, 120), new(207, 134),
            new(223, 146), new(243, 157), new(262, 163), new(279, 164), new(282, 167),
            new(275, 181), new(260, 186), new(246, 191), new(246, 299), new(254, 301),
            new(254, 312), new(243, 313), new(243, 321), new(116, 321), new(115, 313),
            new(107, 311), new(108, 301), new(115, 298), new(115, 195), new(95, 191),
            new(86, 187), new(79, 176), new(80, 173), new(94, 170), new(111, 164),
            new(132, 152), new(151, 138), new(152, 122), new(167, 118), new(164, 108),
            new(170, 101), new(164, 94), new(164, 86), new(169, 79), new(167, 74)
        });
        using (var desenho = Graphics.FromImage(lanterna))
        {
            using var textura = new TextureBrush(original, WrapMode.Clamp);
            textura.TranslateTransform(-AreaDaLanterna.X, -AreaDaLanterna.Y);
            desenho.SmoothingMode = SmoothingMode.AntiAlias;
            desenho.FillPath(textura, silhueta);
        }

        // Remove a lanterna antiga e o halo pintado no ar. A madeira iluminada fica na camada fixa.
        using var areaDaLuzAntiga = new GraphicsPath();
        areaDaLuzAntiga.StartFigure();
        areaDaLuzAntiga.AddLines(new Point[]
        {
            new(0, 62), new(192, 62), new(195, 76)
        });
        areaDaLuzAntiga.AddBezier(195, 76, 244, 86, 274, 118, 284, 153);
        areaDaLuzAntiga.AddLines(new Point[] { new(284, 153), new(284, 430), new(0, 430) });
        areaDaLuzAntiga.CloseFigure();
        using (var limpar = Graphics.FromImage(original))
        {
            limpar.TranslateTransform(AreaDaLanterna.X, AreaDaLanterna.Y);
            limpar.CompositingMode = CompositingMode.SourceCopy;
            limpar.FillPath(Brushes.Transparent, areaDaLuzAntiga);
        }

        using var desenhoDaSacada = Graphics.FromImage(sacada);
        using var halo = new GraphicsPath();
        halo.AddEllipse(AreaDaLanterna.X + 27, AreaDaLanterna.Y + 117, 304, 277);
        using var luzFixa = new PathGradientBrush(halo)
        {
            CenterColor = Color.FromArgb(146, 255, 180, 76),
            SurroundColors = [Color.FromArgb(0, 255, 180, 76)]
        };
        desenhoDaSacada.FillPath(luzFixa, halo);
        desenhoDaSacada.DrawImageUnscaled(original, 0, 0);
        return (sacada, lanterna);
    }

    internal static Bitmap Renderizar(Size tela, WallpaperInfo? informacoes)
    {
        var sacada = Camadas.Value.Sacada;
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
