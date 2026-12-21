using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record AmbientSettings(bool Enabled, Dictionary<string,int[]> Mixes)
    {
        public bool Shared { get; init; }
        public Dictionary<string,int> OriginalVolumes { get; init; } = new();
    }
    private const string SharedKey = "$shared";
    private string MixKey(CatalogItem item) => _ambient.Shared ? SharedKey : item.Id;

    private readonly AmbientAudio _audio = new();
    private readonly DispatcherTimer _audioSave = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly List<Slider> _channels = [];
    private AmbientSettings _ambient = new(false, new());
    private string AmbientPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "ambient.json");
    private bool _loadingMix, _audioFailed;

    private static int[] Mix(int rain = 0, int wind = 0, int waves = 0, int birds = 0, int traffic = 0,
        int train = 0, int fire = 0, int cafe = 0, int thunder = 0,
        int crickets = 0, int stream = 0, int owl = 0, int windowRain = 0, int blizzard = 0, int leaves = 0,
        int espresso = 0, int factory = 0, int nearTraffic = 0, int lofi = 0) =>
        [rain, wind, waves, birds, traffic, train, fire, cafe, thunder, crickets, stream, owl, windowRain, blizzard, leaves, espresso, factory, nearTraffic, lofi];

    private static int[] DefaultMix(CatalogItem item) => item.Id switch
    {
        "jazzle-house" => Mix(cafe: 38, windowRain: 10, espresso: 10),
        "coruja-buraqueira-oregon" => Mix(crickets: 18, owl: 15, wind: 8),
        "dashducks" => Mix(stream: 24, birds: 28),
        "fauna-floresta-morten-hilmer" => Mix(leaves: 32, birds: 18),
        "siberia-inverno" => Mix(blizzard: 20, fire: 32),
        "davao-borracharia" => Mix(traffic: 20, factory: 18),
        "dublin-earthcam" => Mix(traffic: 18, cafe: 22),
        "rovaniemi-vila-papai-noel" or "mammoth-mountain-main-lodge" => Mix(wind: 14, fire: 38),
        "bangkok-sukhumvit-soi-11" => Mix(rain: 20, traffic: 24, thunder: 12),
        "bonde-vista-da-cabine" or "trem-noruega-outono-inverno" => Mix(wind: 12, train: 42),
        "cataratas-niagara" => Mix(42, 15, 42, 0, 0),
        "deserto-namibe" or "vulcao-kilauea" or "whitehorse-aurora" => Mix(0, 42, 0, 0, 0),
        "fauna-atol-midway" or "pacifica-mori-point" => Mix(0, 18, 55, 20, 0),
        "porto-sydney" or "seul-rio-han" => Mix(0, 12, 24, 0, 24),
        "toquio-kabukicho" => Mix(15, 0, 0, 0, 45),
        _ => item.Category switch
        {
            "Natureza" => Mix(0, 22, 0, 52, 0),
            "Praias" or "Vídeos" => Mix(0, 12, 55, 0, 0),
            "Portos" => Mix(0, 18, 40, 0, 12),
            "Montanhas" or "Multicâmeras" => Mix(0, 38, 0, 12, 0),
            "Espaço" => Mix(0, 12, 0, 0, 0),
            "Trens" => Mix(wind: 16, train: 30),
            "Aviação" => Mix(0, 28, 0, 0, 25),
            _ => Mix(0, 10, 0, 0, 40),
        }
    };

    private void InitializeAmbient()
    {
        try
        {
            if (File.Exists(AmbientPath) && JsonSerializer.Deserialize<AmbientSettings>(File.ReadAllText(AmbientPath)) is { Mixes: not null } settings)
                _ambient = settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { AmbientError.Text = "Não foi possível ler os ajustes de som."; }

        AmbientEnabled.IsChecked = _ambient.Enabled;
        SharedAudio.IsChecked = _ambient.Shared;
        SharedAudio.Click += (_, _) =>
        {
            if (_wallpaperItem is not { } item) return;
            _ambient = _ambient with { Shared = SharedAudio.IsChecked == true };
            if (_ambient.Shared)
            {
                _ambient.Mixes[SharedKey] = _channels.Select(slider => (int)slider.Value).ToArray();
                _ambient.OriginalVolumes[SharedKey] = (int)OriginalVolume.Value;
            }
            SelectAmbient(item);
            ScheduleAmbientSave();
            UpdateAmbient(_wallpaper?.GetVideoResolution() != null);
        };
        OriginalVolume.ValueChanged += (_, _) =>
        {
            if (_loadingMix || _wallpaperItem is not { } item) return;
            _ambient.OriginalVolumes[MixKey(item)] = (int)OriginalVolume.Value;
            ScheduleAmbientSave();
            ApplyOriginalVolume();
        };
        _audioSave.Tick += (_, _) => FlushAmbient();
        var rows = new List<DockPanel>();
        foreach (var label in new[] { "Chuva", "Vento", "Ondas", "Pássaros", "Trânsito distante", "Trilhos de trem", "Fogueira", "Cafeteria", "Trovão",
            "Grilos", "Riacho", "Corujas", "Chuva na janela", "Nevasca", "Folhas ao vento", "Máquina de café", "Máquinas industriais", "Trânsito próximo", "Lo-fi instrumental" })
        {
            var row = new DockPanel { Margin = new Thickness(0,6,16,6) };
            var percent = new TextBlock { Width = 50, TextAlignment = TextAlignment.Right };
            DockPanel.SetDock(percent, Dock.Right);
            row.Children.Add(percent);
            row.Children.Add(new TextBlock { Text = label, Width = 148 });
            var slider = new Slider { Minimum = 0, Maximum = 100, IsSnapToTickEnabled = true, TickFrequency = 1, IsMoveToPointEnabled = true };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, _) => { percent.Text = $"{slider.Value:0}%"; ChangeAmbient(); };
            percent.Text = "0%";
            _channels.Add(slider);
            row.Children.Add(slider);
            rows.Add(row);
        }

        // Keep channel indices stable in ambient.json, independently of the visual order.
        void Group(string title, params int[] indices)
        {
            AmbientRows.Children.Add(new TextBlock
            {
                Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 5),
                Foreground = (System.Windows.Media.Brush)FindResource("TextBrush")
            });
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (int index in indices) grid.Children.Add(rows[index]);
            AmbientRows.Children.Add(grid);
        }
        Group("Clima e água", 0, 12, 1, 13, 2, 10, 8, 14);
        Group("Natureza", 3, 11, 9, 6);
        Group("Cidade e música", 4, 17, 5, 16, 7, 15, 18);

        AmbientEnabled.Click += (_, _) =>
        {
            _audioFailed = false;
            AmbientError.Text = "";
            _ambient = _ambient with { Enabled = AmbientEnabled.IsChecked == true };
            ScheduleAmbientSave();
            UpdateAmbient(_wallpaper?.GetVideoResolution() != null);
        };
        AmbientReset.Click += (_, _) =>
        {
            if (_wallpaperItem is not { } item) return;
            if (_ambient.Shared) _ambient.Mixes[SharedKey] = DefaultMix(item);
            else _ambient.Mixes.Remove(item.Id);
            _ambient.OriginalVolumes.Remove(MixKey(item));
            SelectAmbient(item);
            ScheduleAmbientSave();
            UpdateAmbient(_wallpaper?.GetVideoResolution() != null);
        };
        SelectAmbient(null);
    }

    private void SelectAmbient(CatalogItem? item)
    {
        _audio.Dispose();
        _audioFailed = false;
        SharedAudio.IsEnabled = item is not null;
        AmbientReset.Content = _ambient.Shared ? "Usar sugestões desta live em todas" : "Restaurar sons desta live";
        AmbientTitle.Text = item?.Name ?? "Aplique um wallpaper para ajustar os sons.";
        OriginalPanel.Visibility = AmbientRows.Visibility = AmbientReset.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item == null) return;
        var mix = _ambient.Mixes.GetValueOrDefault(MixKey(item));
        if (mix == null || mix.Length > _channels.Count)
            mix = DefaultMix(item);
        else if (mix.Length < _channels.Count)
            Array.Resize(ref mix, _channels.Count); // Existing mixes keep new channels muted.
        _loadingMix = true;
        OriginalVolume.Value = Math.Clamp(_ambient.OriginalVolumes.GetValueOrDefault(MixKey(item)), 0, 100);
        for (int i = 0; i < mix.Length; i++) _channels[i].Value = Math.Clamp(mix[i], 0, 100);
        _loadingMix = false;
        ApplyOriginalVolume();
    }

    private void ApplyOriginalVolume()
    {
        _wallpaper?.SetOriginalVolume((int)OriginalVolume.Value);
        RefreshOriginalStatus();
    }

    private void RefreshOriginalStatus()
    {
        if (_wallpaper == null) return;
        OriginalVolume.IsEnabled = !_wallpaper.UsesSegmentedVideo;
        OriginalStatus.Text = _wallpaper.OriginalAudioStatus;
    }

    private void ChangeAmbient()
    {
        if (_loadingMix || _wallpaperItem is not { } item) return;
        _ambient.Mixes[MixKey(item)] = _channels.Select(s => (int)s.Value).ToArray();
        ScheduleAmbientSave();
        UpdateAmbient(_wallpaper?.GetVideoResolution() != null);
    }

    private void UpdateAmbient(bool ready)
    {
        if (!_ambient.Enabled || _audioFailed || !ready || _wallpaperItem == null ||
            _wallpaper is not { IsSuspended: false, IsManuallyPaused: false, IsBuffering: false })
        {
            _audio.Dispose();
            return;
        }
        var mix = _channels.Select(s => (int)s.Value).ToArray();
        if (mix.All(v => v == 0)) { _audio.Dispose(); return; }
        try { _audio.Play(mix); }
        catch (Exception)
        {
            _audio.Dispose();
            _audioFailed = true;
            AmbientError.Text = "Confira a saída de áudio do Windows e ative o som novamente.";
        }
    }

    private void ScheduleAmbientSave()
    {
        _audioSave.Stop();
        _audioSave.Start();
    }

    private void FlushAmbient()
    {
        if (!_audioSave.IsEnabled) return;
        _audioSave.Stop();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AmbientPath)!);
            File.WriteAllText(AmbientPath + ".tmp", JsonSerializer.Serialize(_ambient));
            File.Move(AmbientPath + ".tmp", AmbientPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AmbientError.Text = "Não foi possível salvar os ajustes de som."; }
    }
}
