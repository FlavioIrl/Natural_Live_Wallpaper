using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace NaturalLifeWallpaper;

public sealed class CatalogItem : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    [JsonIgnore] public string Availability { get; private set; } = "Ainda não testada";
    [JsonIgnore] public bool CanRetry { get; private set; }
    [JsonIgnore] public bool? IsOnline { get; private set; }
    [JsonIgnore] public bool IsFavorite { get; internal set; }

    internal void SetOnline(bool online)
    {
        if (IsOnline == online) return;
        IsOnline = online;
        PropertyChanged?.Invoke(this, new(nameof(IsOnline)));
    }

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

    private System.Windows.Media.ImageSource? _coverSource;

    [JsonIgnore]
    public System.Windows.Media.ImageSource? CoverSource
    {
        get => _coverSource;
        internal set
        {
            if (ReferenceEquals(_coverSource, value)) return;
            _coverSource = value;
            PropertyChanged?.Invoke(this, new(nameof(CoverSource)));
        }
    }

    [JsonIgnore]
    public string DisplayMeta => $"{Category} · {Region}" + (Supports4K ? " · 4K" : "");

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("displayPrimary")]
    public string? DisplayPrimary { get; set; }

    [JsonPropertyName("displaySecondary")]
    public string? DisplaySecondary { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("supports4K")]
    public bool Supports4K { get; set; }

    [JsonPropertyName("isVideo")]
    public bool IsVideo { get; set; }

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
    private const string InstanceMutexName = "NaturalLifeWallpaper.SingleInstance";
    private const string ActivateEventName = "NaturalLifeWallpaper.ActivateExisting";

    internal static EventWaitHandle? ActivationEvent { get; private set; }

    [STAThread]
    public static void Main()
    {
        using var activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        ActivationEvent = activationEvent;
        using var instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            activationEvent.Set();
            return;
        }

        if (System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe")))
            Environment.SetEnvironmentVariable("PATH", AppContext.BaseDirectory + ";" + Environment.GetEnvironmentVariable("PATH"));

        var app = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose
        };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/NaturalLifeWallpaper;component/src/Interface/WallpaperTheme.xaml", UriKind.Relative)
        });
        try
        {
            app.Run(new MainWindow());
        }
        finally
        {
            instanceMutex.ReleaseMutex();
            ActivationEvent = null;
        }
    }
}
