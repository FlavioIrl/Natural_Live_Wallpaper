using System.Windows;
using System.Windows.Controls;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record VideoOptions(VideoQuality Resolution, int Fps, bool Smooth,
        bool Pause = true, bool Stabilize = false);

    private static readonly Dictionary<string, VideoOptions> Presets = new()
    {
        ["Eco"] = new(VideoQuality.Low, 15, false),
        ["Balanced"] = new(VideoQuality.Performance, 30, true),
        ["Quality"] = new(VideoQuality.FullHd, 60, true)
    };

    private string _profile = "Custom";
    private VideoOptions? _custom;
    private bool _changingProfile;

    private VideoOptions CurrentOptions => new(SelectedVideoQuality, SelectedFps,
        SmoothEdgesCheckBox.IsChecked == true, AutoPause.IsChecked == true, StabilizeCheckBox.IsChecked == true);

    private void RestoreProfile(SessionSettings settings)
    {
        _profile = settings.Profile ?? "Custom";
        if (settings.Custom is { } saved && Enum.IsDefined(saved.Resolution) &&
            saved.Fps is 0 or 10 or 15 or 20 or 24 or 30 or 60)
            _custom = saved;
        SyncProfile();
    }

    private void SyncProfile()
    {
        var options = CurrentOptions;
        if (!Presets.TryGetValue(_profile, out var preset) || preset != options)
        {
            _profile = "Custom";
            _custom = options;
        }
        ProfileCombo.SelectedValue = _profile;
        ProfileHint.Text = _profile switch
        {
            "Eco" => "Até 480p e 15 FPS, sem suavização de bordas.",
            "Balanced" => "Resolução automática e até 30 FPS. Recomendado para o dia a dia.",
            "Quality" => "Até 1080p e 60 FPS. Exige mais da placa de vídeo.",
            _ => "Ajuste os controles abaixo. Sua combinação fica salva neste perfil."
        };
        SegmentHint.Visibility = options.Resolution is VideoQuality.QuadHd or VideoQuality.High
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingProfile || ProfileCombo.SelectedValue is not string name || name == _profile) return;
        var options = Presets.TryGetValue(name, out var preset) ? preset : _custom ?? CurrentOptions;
        if (options.Resolution == VideoQuality.High && SelectedVideoQuality != VideoQuality.High && !Confirm4KMode())
        {
            ProfileCombo.SelectedValue = _profile;
            return;
        }
        ApplyProfile(name, options);
    }

    private void ApplyProfile(string name, VideoOptions options)
    {
        // Update every control before saving or reconnecting the current stream.
        _changingProfile = true;
        try
        {
            _profile = name;
            ProfileCombo.SelectedValue = name;
            QualityCombo.SelectedValue = options.Resolution;
            FpsCombo.SelectedValue = options.Fps.ToString();
            AutoPause.IsChecked = options.Pause;
            StabilizeCheckBox.IsChecked = options.Stabilize;
            SmoothEdgesCheckBox.IsChecked = options.Smooth;
        }
        finally { _changingProfile = false; }
        _wallpaper?.SetPerformance(options.Fps, options.Pause);
        RestartVideo(this, new RoutedEventArgs());
    }
}
