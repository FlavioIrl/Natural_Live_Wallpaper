using System.IO;
using System.Windows.Media.Imaging;

namespace NaturalLifeWallpaper;

internal static class CoverImage
{
    public const int LiveCoverWidth = 640;

    public static BitmapImage? Load(string? cover, int decodeWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(cover)) return null;

        try
        {
            string path = Path.GetFullPath(cover, AppContext.BaseDirectory);
            if (!File.Exists(path)) return null;

            using var file = File.OpenRead(path);
            return Decode(file, decodeWidth);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                   or FormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static BitmapImage Decode(Stream stream, int decodeWidth)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = decodeWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
