namespace NaturalLifeWallpaper;

internal static class ResolucaoDeVideo
{
    // As resoluções antigas mantêm os valores já gravados no JSON.
    internal static VideoQuality DaAltura(int altura) => altura switch
    {
        480 => VideoQuality.Low,
        720 => VideoQuality.Hd,
        1080 => VideoQuality.FullHd,
        1440 => VideoQuality.QuadHd,
        2160 => VideoQuality.High,
        _ => (VideoQuality)altura
    };

    internal static int? Altura(VideoQuality qualidade) => qualidade switch
    {
        VideoQuality.Low => 480,
        VideoQuality.Hd => 720,
        VideoQuality.FullHd => 1080,
        VideoQuality.QuadHd => 1440,
        VideoQuality.High => 2160,
        _ when AlturaValida((int)qualidade) => (int)qualidade,
        _ => null
    };

    internal static bool EhValida(VideoQuality qualidade) =>
        qualidade == VideoQuality.Performance ||
        Altura(qualidade) is int altura && DaAltura(altura) == qualidade;

    internal static bool AlturaValida(int altura) => altura is >= 16 and <= 16384;
}
