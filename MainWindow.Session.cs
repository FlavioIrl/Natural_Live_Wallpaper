using System.IO;
using System.Text.Json;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record SessionSettings(string? LiveId = null, string? Playlist = null,
        bool Use4K = false, int Brightness = 0, int Contrast = 5, int Saturation = 5,
        bool Stabilize = false, bool ShowInfo = true,
        bool SmoothEdges = true, bool UseFirefoxSession = false,
        VideoQuality? Resolution = null, int FpsLimit = 0, bool AutoPause = true,
        string Profile = "Custom", VideoOptions? Custom = null);

    private string SessionPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "session.json");
    private SessionSettings? _savedSession;
    private string? _requestedLiveId;
    private bool _sessionLoaded;

    private void RestoreSession(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreSession;
        var settings = new SessionSettings(FpsLimit: 30, Profile: "Balanced");
        try
        {
            if (File.Exists(SessionPath))
                settings = JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(SessionPath)) ?? settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            StatusText.Text = "Não foi possível ler a sessão anterior.";
        }

        QualityCombo.SelectedValue = settings.Resolution is { } quality && Enum.IsDefined(quality)
            ? quality : settings.Use4K ? VideoQuality.High : VideoQuality.Performance;
        FpsCombo.SelectedValue = settings.FpsLimit.ToString();
        if (FpsCombo.SelectedIndex < 0) FpsCombo.SelectedIndex = 0;
        AutoPause.IsChecked = settings.AutoPause;
        BrightnessSlider.Value = Math.Clamp(settings.Brightness, -100, 100);
        ContrastSlider.Value = Math.Clamp(settings.Contrast, -100, 100);
        SaturationSlider.Value = Math.Clamp(settings.Saturation, -100, 100);
        StabilizeCheckBox.IsChecked = settings.Stabilize;
        SmoothEdgesCheckBox.IsChecked = settings.SmoothEdges;
        FirefoxSessionCheckBox.IsChecked = settings.UseFirefoxSession;
        WallpaperInfoCheckBox.IsChecked = settings.ShowInfo;
        RestoreProfile(settings);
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
        ProfileCombo.SelectionChanged += ProfileChanged;
        QualityCombo.SelectionChanged += QualityModeChanged;
        SmoothEdgesCheckBox.Checked += SmoothEdges_Changed;
        SmoothEdgesCheckBox.Unchecked += SmoothEdges_Changed;
        FirefoxSessionCheckBox.Checked += FirefoxSessionChanged;
        FirefoxSessionCheckBox.Unchecked += FirefoxSessionChanged;
        WallpaperInfoCheckBox.Checked += SessionOptionChanged;
        WallpaperInfoCheckBox.Unchecked += SessionOptionChanged;
        StabilizeCheckBox.Click += RestartVideo;
        AutoPause.Checked += PerformanceChanged;
        AutoPause.Unchecked += PerformanceChanged;
        FpsCombo.SelectionChanged += PerformanceChanged;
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

    private int SelectedFps => int.TryParse(FpsCombo.SelectedValue as string, out int fps) ? fps : 0;

    private void PerformanceChanged(object sender, RoutedEventArgs e)
    {
        if (_changingProfile) return;
        _wallpaper?.SetPerformance(SelectedFps, AutoPause.IsChecked == true);
        SaveSession();
    }

    private void QualityModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_changingProfile) return;
        if (SelectedVideoQuality == VideoQuality.High && !Confirm4KMode())
        {
            QualityCombo.SelectionChanged -= QualityModeChanged;
            QualityCombo.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : QualityCombo.Items[0];
            QualityCombo.SelectionChanged += QualityModeChanged;
            return;
        }
        RestartVideo(sender, e);
    }

    private void ResetVideo_Click(object sender, RoutedEventArgs e)
    {
        ApplyProfile("Balanced", Presets["Balanced"]);
        ResetButton_Click(sender, e);
    }

    private void RestartVideo(object sender, RoutedEventArgs e)
    {
        SaveSession();
        if (_wallpaperSelection is not { } selection) return;
        var next = selection with { Quality = SelectedVideoQuality, Stabilize = StabilizeCheckBox.IsChecked == true };
        if (next == selection) return;
        try { StartWallpaper(next, startPaused: _wallpaper?.IsManuallyPaused == true); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = "Não foi possível reiniciar a live. Aplique o wallpaper novamente.";
        }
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
        if (!_sessionLoaded || _changingProfile) return;
        SyncProfile();
        var settings = new SessionSettings(_requestedLiveId, _activePlaylist?.ToString(),
            SelectedVideoQuality == VideoQuality.High, (int)BrightnessSlider.Value, (int)ContrastSlider.Value,
            (int)SaturationSlider.Value, StabilizeCheckBox.IsChecked == true,
            WallpaperInfoCheckBox.IsChecked == true,
            SmoothEdgesCheckBox.IsChecked == true, FirefoxSessionCheckBox.IsChecked == true,
            SelectedVideoQuality, SelectedFps, AutoPause.IsChecked == true, _profile, _custom);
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
