using System.IO;
using System.Text.Json;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record SessionSettings(string? LiveId = null, string? Playlist = null,
        bool Use4K = false, int Brightness = 0, int Contrast = 5, int Saturation = 5,
        bool Stabilize = false, bool ShowInfo = true,
        bool SmoothEdges = true, bool UseFirefoxSession = false);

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

        QualityCombo.SelectedIndex = settings.Use4K ? 1 : 0;
        BrightnessSlider.Value = Math.Clamp(settings.Brightness, -100, 100);
        ContrastSlider.Value = Math.Clamp(settings.Contrast, -100, 100);
        SaturationSlider.Value = Math.Clamp(settings.Saturation, -100, 100);
        StabilizeCheckBox.IsChecked = settings.Stabilize;
        SmoothEdgesCheckBox.IsChecked = settings.SmoothEdges;
        FirefoxSessionCheckBox.IsChecked = settings.UseFirefoxSession;
        WallpaperInfoCheckBox.IsChecked = settings.ShowInfo;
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
        QualityCombo.SelectionChanged += QualityModeChanged;
        SmoothEdgesCheckBox.Checked += SmoothEdges_Changed;
        SmoothEdgesCheckBox.Unchecked += SmoothEdges_Changed;
        FirefoxSessionCheckBox.Checked += FirefoxSessionChanged;
        FirefoxSessionCheckBox.Unchecked += FirefoxSessionChanged;
        foreach (var toggle in new[] { StabilizeCheckBox, WallpaperInfoCheckBox })
        {
            toggle.Checked += SessionOptionChanged;
            toggle.Unchecked += SessionOptionChanged;
        }
        _clock.Start();
    }

    private void SessionOptionChanged(object sender, RoutedEventArgs e) => SaveSession();

    private void FirefoxSessionChanged(object sender, RoutedEventArgs e)
    {
        SaveSession();
        if (_wallpaperSelection is not { } selection || !YoutubeDvrStream.Supports(selection.Item.Url))
            return;

        try
        {
            StartWallpaper(selection, startPaused: _wallpaper?.IsManuallyPaused == true);
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = "Não foi possível reiniciar o wallpaper. Tente aplicar novamente.";
        }
    }

    private void QualityModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (QualityCombo.SelectedIndex == 1 && !Confirm4KMode())
        {
            QualityCombo.SelectedIndex = 0;
            return;
        }
        SaveSession();
    }

    private bool Confirm4KMode()
    {
        var dialog = new Quality4KDialog();
        if (IsVisible) dialog.Owner = this;
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
        }
        return dialog.ShowDialog() == true;
    }

    private void SaveSession()
    {
        if (!_sessionLoaded) return;
        var settings = new SessionSettings(_requestedLiveId, _activePlaylist?.ToString(),
            QualityCombo.SelectedIndex == 1, (int)BrightnessSlider.Value, (int)ContrastSlider.Value,
            (int)SaturationSlider.Value, StabilizeCheckBox.IsChecked == true,
            WallpaperInfoCheckBox.IsChecked == true,
            SmoothEdgesCheckBox.IsChecked == true, FirefoxSessionCheckBox.IsChecked == true);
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
