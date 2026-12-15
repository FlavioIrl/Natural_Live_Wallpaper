using System.IO;
using System.Text.Json;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record SessionSettings(string? LiveId = null, string? Playlist = null,
        int Quality = 0, int Brightness = 0, int Contrast = 5, int Saturation = 5,
        bool Stabilize = false, bool ShowInfo = true, bool PauseAll = false, int? PauseMode = null,
        bool SmoothEdges = true);

    private string SessionPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "session.json");
    private SessionSettings? _savedSession;
    private string? _requestedLiveId;
    private bool _sessionLoaded;

    private void RestoreSession(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreSession;
        var settings = new SessionSettings();
        try
        {
            if (File.Exists(SessionPath))
                settings = JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(SessionPath)) ?? settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            StatusText.Text = "Não foi possível ler a sessão anterior.";
        }

        QualityCombo.SelectedIndex = Math.Clamp(settings.Quality, 0, 2);
        BrightnessSlider.Value = Math.Clamp(settings.Brightness, -100, 100);
        ContrastSlider.Value = Math.Clamp(settings.Contrast, -100, 100);
        SaturationSlider.Value = Math.Clamp(settings.Saturation, -100, 100);
        StabilizeCheckBox.IsChecked = settings.Stabilize;
        SmoothEdgesCheckBox.IsChecked = settings.SmoothEdges;
        WallpaperInfoCheckBox.IsChecked = settings.ShowInfo;
        PauseModeCombo.SelectedIndex = settings.PauseMode is >= 0 and <= 2 ? settings.PauseMode.Value : settings.PauseAll ? 1 : 2;
        _savedSession = settings;
        _requestedLiveId = settings.LiveId;
        var item = _items.FirstOrDefault(candidate => candidate.Id == settings.LiveId);
        if (Enum.TryParse<WeatherPlaylist>(settings.Playlist, out var playlist) && Enum.IsDefined(playlist))
            _activePlaylist = playlist;

        try
        {
            if (item is not null)
            {
                PlayWallpaper(item);
                _nextPlaylistChange = DateTimeOffset.UtcNow.AddMinutes(15);
            }
            else if (_activePlaylist.HasValue)
                UpdatePlaylist();
        }
        catch (Exception ex)
        {
            item?.SetAvailability(ex.Message, true);
            StatusText.Text = "Não foi possível restaurar a transmissão.";
        }

        _sessionLoaded = true;
        QualityCombo.SelectionChanged += (_, _) => SaveSession();
        PauseModeCombo.SelectionChanged += SessionOptionChanged;
        SmoothEdgesCheckBox.Checked += SmoothEdges_Changed;
        SmoothEdgesCheckBox.Unchecked += SmoothEdges_Changed;
        foreach (var toggle in new[] { StabilizeCheckBox, WallpaperInfoCheckBox })
        {
            toggle.Checked += SessionOptionChanged;
            toggle.Unchecked += SessionOptionChanged;
        }
        _clock.Start();
    }

    private void SessionOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_wallpaper is not null)
            _wallpaper.PauseMode = (PlaybackPauseMode)PauseModeCombo.SelectedIndex;
        SaveSession();
    }

    private void SaveSession()
    {
        if (!_sessionLoaded) return;
        var settings = new SessionSettings(_requestedLiveId, _activePlaylist?.ToString(),
            QualityCombo.SelectedIndex, (int)BrightnessSlider.Value, (int)ContrastSlider.Value,
            (int)SaturationSlider.Value, StabilizeCheckBox.IsChecked == true,
            WallpaperInfoCheckBox.IsChecked == true, PauseModeCombo.SelectedIndex == 1, PauseModeCombo.SelectedIndex,
            SmoothEdgesCheckBox.IsChecked == true);
        if (settings == _savedSession) return;

        string file = SessionPath;
        string pending = file + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(pending, JsonSerializer.Serialize(settings));
            File.Move(pending, file, overwrite: true);
            _savedSession = settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "Não foi possível salvar a sessão.";
        }
    }
}
