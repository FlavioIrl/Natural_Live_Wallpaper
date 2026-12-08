using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace NaturalLifeWallpaper;

public sealed class CatalogItem : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    [JsonIgnore] public string Availability { get; private set; } = "Ainda não testada";
    [JsonIgnore] public bool CanRetry { get; private set; }

    internal void SetAvailability(string message, bool failed = false)
    {
        if (Availability == message && CanRetry == failed) return;
        Availability = message;
        CanRetry = failed;
        PropertyChanged?.Invoke(this, new(nameof(Availability)));
        PropertyChanged?.Invoke(this, new(nameof(CanRetry)));
    }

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

    [JsonPropertyName("snowDestination")]
    public bool SnowDestination { get; set; }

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
