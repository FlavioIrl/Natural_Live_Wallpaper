using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace NaturalLifeWallpaper;

public sealed class CatalogItem
{
    [JsonPropertyName("cover")]
    public string? Cover { get; set; }

    [JsonIgnore]
    public System.Windows.Media.ImageSource? CoverSource { get; set; }

    [JsonIgnore]
    public string DisplayMeta => $"{Category} · {Region}";

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("region")]
    public string Region { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    [JsonPropertyName("latitude")]
    public double? Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; set; }

    [JsonPropertyName("timeZone")]
    public string? TimeZone { get; set; }

    [JsonPropertyName("snowyRecording")]
    public bool SnowyRecording { get; set; }
}

public static class Program
{
    [STAThread]
    public static void Main()
    {
        var app = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose
        };
        app.Run(new MainWindow());
    }
}
