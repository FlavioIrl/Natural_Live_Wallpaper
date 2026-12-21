using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NaturalLifeWallpaper;

public partial class MainWindow : Window
{
    private const string FourKCategory = "Qualidade 4K";
    private LiveTile? _expandedTile;
    private readonly Forms.ContextMenuStrip _trayMenu;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly System.Drawing.Icon _mountainIcon;
    private WindowState _restoreState = WindowState.Normal;
    private bool _exitRequested;
    private readonly List<CatalogItem> _items = [];
    private CategoryTile[] _galleryEntries = [];
    private CategoryTile[] _categoryTiles = [];
    private WallpaperSession? _wallpaper;
    private CatalogItem? _wallpaperItem;
    private bool _wallpaperReady;
    private sealed record WallpaperSelection(CatalogItem Item, bool Stabilize, VideoQuality Quality);
    private WallpaperSelection? _wallpaperSelection;
    private WallpaperSelection? _lastConfirmedWallpaper;
    private bool _restoringWallpaper;
    private readonly HashSet<string> _favorites = new(StringComparer.Ordinal);
    private readonly HashSet<string> _savedLives = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedYouTubeLives = new(StringComparer.Ordinal);
    private readonly string _favoritesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NaturalLifeWallpaper", "favorites.json");
    private string SavedLivesPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "saved-lives.json");
    private sealed record SavedLivesState(string[] Saved, string[] Favorites);
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private readonly HttpClient _weatherClient = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly CancellationTokenSource _weatherLifetime = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<CatalogItem, CurrentWeather> _weather = [];
    private DateTimeOffset _nextWeatherRefresh;
    private bool _weatherLoading;
    private bool _weatherAttempted;
    private enum WeatherPlaylist { Snow, RainOrClouds }
    private bool _clearingGalleryFilters;
    private WeatherPlaylist? _activePlaylist;
    private readonly Dictionary<CatalogItem, DateTimeOffset> _retryAfter = [];
    private string? _recoveryCategory;
    private DateTimeOffset _nextPlaylistChange;

    private sealed record CategoryTile(string Name, WeatherPlaylist? Playlist = null)
    {
        public bool IsPlaylist => Playlist is not null;

    }

    public MainWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => _expandedTile?.Collapse();
        LoadFavorites();
        LoadCatalog();
        InitializeAmbient();
        _clock.Tick += Clock_Tick;
        Loaded += RestoreSession;

        _trayMenu = CreateTrayMenu();

        _mountainIcon = new System.Drawing.Icon(typeof(MainWindow), "Montanha.ico");
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _mountainIcon,
            Text = "Natural Life Wallpaper",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, RestoreFromTray);
        };
    }

    private void LoadCatalog()
    {
        try
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "catalog.json");
            var items = JsonSerializer.Deserialize<List<CatalogItem>>(System.IO.File.ReadAllText(path));
            if (items is null)
                throw new InvalidDataException("O catálogo está vazio ou inválido.");

            _items.Clear();
            foreach (CatalogItem item in items)
            {
                item.CoverSource = LoadCover(item.Cover, decodeWidth: 640);
                _items.Add(item);
            }

            _categoryTiles = _items.GroupBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Create(Portuguese, ignoreCase: true))
                .Select(group => new CategoryTile(group.Key))
                .Append(new CategoryTile(OfflineCategory))
                .ToArray();
            CategoryCombo.ItemsSource = _categoryTiles.Select(tile => tile.Name)
                .Prepend(FourKCategory).Prepend("Todas as categorias").ToArray();
            CategoryCombo.SelectedIndex = 0;
            CategoryTile[] playlists = _items.Count == 0 ? [] :
            [
                new(PlaylistName(WeatherPlaylist.Snow), WeatherPlaylist.Snow),
                new(PlaylistName(WeatherPlaylist.RainOrClouds), WeatherPlaylist.RainOrClouds)
            ];
            _galleryEntries = playlists.Concat(_categoryTiles).ToArray();
            var scenery = LoadCover("Assets/aurora-catalogo.jpg");
            if (scenery is not null)
                CatalogScenery.Background = new ImageBrush(scenery)
                {
                    Viewbox = new Rect(0, .32, 1, .50),
                    ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                    Stretch = Stretch.UniformToFill
                };

            var forest = LoadCover("Assets/floresta-neblina.jpg");
            if (forest is not null)
                SidebarScenery.Background = new ImageBrush(forest) { Stretch = Stretch.UniformToFill, Opacity = .72 };
            RefreshGallery();
            EmptyCategoryGallery.Visibility = _categoryTiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshCatalog();
            StatusText.Text = $"{_items.Count} live(s) no catálogo";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Não foi possível carregar o catalogo";
            System.Windows.MessageBox.Show(this, ex.Message, "Erro no catálogo",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static BitmapImage? LoadCover(string? cover, int decodeWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(cover))
            return null;

        try
        {
            string path = Path.GetFullPath(cover, AppContext.BaseDirectory);
            if (!File.Exists(path))
                return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                   or FormatException)
        {
            return null;
        }
    }

    private void RefreshCatalog()
    {
        if (CatalogList is null || CategoryGallery.Visibility == Visibility.Visible)
            return;

        var previous = CatalogList.SelectedItem as CatalogItem;
        foreach (var item in _items)
            item.IsFavorite = _favorites.Contains(item.Id);
        var saved = _items.Where(item => _savedLives.Contains(item.Id))
            .OrderByDescending(item => item.IsFavorite)
            .ToArray();
        CatalogList.ItemsSource = saved;
        CatalogList.SelectedItem = saved.Contains(previous) ? previous : saved.FirstOrDefault();
        EmptySavedLives.Visibility = saved.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private CurrentWeather? WeatherFor(CatalogItem item) =>
        _weather.TryGetValue(item, out var reading) && DateTimeOffset.UtcNow - reading.ObservedAt <= TimeSpan.FromMinutes(45)
            ? reading
            : null;

    private bool MatchesWeather(CatalogItem item) => WeatherCombo.SelectedIndex switch
    {
        1 => WeatherFor(item)?.IsRainy == true,
        2 => IsSnowyLandscape(item),
        3 => WeatherFor(item)?.IsDay == true,
        4 => WeatherFor(item)?.IsDay == false,
        5 => WeatherFor(item)?.IsRainyOrCloudy == true,
        _ => true
    };

    private bool MatchesPlaylist(CatalogItem item, WeatherPlaylist playlist) => !item.IsVideo && item.IsOnline != false && playlist switch
    {
        WeatherPlaylist.Snow => item.SnowDestination || IsSnowyLandscape(item),
        WeatherPlaylist.RainOrClouds => !item.SnowDestination && !IsSnowyLandscape(item) && WeatherFor(item)?.IsRainyOrCloudy == true,
        _ => false
    };

    private static string PlaylistName(WeatherPlaylist playlist) =>
        playlist == WeatherPlaylist.Snow ? "Nevando" : "Céu nublado ou chuva";

    private bool IsSnowyLandscape(CatalogItem item) => item.SnowyRecording
        || WeatherFor(item) is { HasSnowOnGround: true } or { IsSnowy: true };

    private bool HasConditionData(CatalogItem item) => WeatherCombo.SelectedIndex is 3 or 4
        ? WeatherFor(item)?.IsDay is not null
        : WeatherFor(item) is not null;

    private static readonly TimeSpan ClockRefreshInterval = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan WeatherRefreshInterval = TimeSpan.FromMinutes(20);
    private DateTimeOffset _nextClockRefresh;

    private async void Clock_Tick(object? sender, EventArgs e)
    {
        if (Program.ActivationEvent?.WaitOne(0) == true)
            RestoreFromTray();

        var now = DateTimeOffset.UtcNow;
        if (now >= _nextStatusCheck)
            _ = RefreshStreamStatusAsync();
        if (now >= _nextClockRefresh)
        {
            _nextClockRefresh = now + ClockRefreshInterval;
            UpdateLocationInfo();
            if (_expandedTile is { DataContext: CatalogItem openItem } tile)
                UpdateTileWeather(tile, openItem);
        }
        var observedSession = _wallpaper;
        string? videoResolution = observedSession?.GetVideoResolution();
        UpdateAmbient(videoResolution != null);
        if (SettingsPage.IsVisible) RefreshOriginalStatus();
        if (_wallpaperItem is { } playing && _wallpaper is { } session && !playing.CanRetry)
        {
            if (session.IsManuallyPaused) playing.SetAvailability("Live pausada");
            else if (session.IsSuspended) playing.SetAvailability("Pausada para economizar recursos");
            else if (session.IsBuffering) playing.SetAvailability("Carregando vídeo para continuar…");
            else if (videoResolution is not null) playing.SetAvailability("Em reprodução");
            else playing.SetAvailability("Conectando…");
        }
        if (_activePlaylist is null)
            UpdateManualWallpaper(videoResolution);
        VideoResolutionText.Text = ReferenceEquals(observedSession, _wallpaper) ? videoResolution ?? "" : "";
        VideoResolutionText.ToolTip = _wallpaper?.PerformanceSummary;
        PerformanceReadout.Text = _wallpaper switch
        {
            null => "Aplique um wallpaper para acompanhar o desempenho.",
            { IsSuspended: true } => "Reprodução pausada",
            { PerformanceSummary: { } summary } => summary,
            _ => "Aguardando dados da transmissão…"
        };
        UpdatePlaybackAppearance();
        UpdatePlaylist();
        if (_items.Count == 0 || _weatherLoading || DateTimeOffset.UtcNow < _nextWeatherRefresh)
            return;

        _weatherLoading = true;
        try
        {
            _weather = await CurrentWeather.FetchAsync(_weatherClient, _items, _weatherLifetime.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            // A última observação continua válida até completar 45 minutos.
        }
        finally
        {
            _weatherLoading = false;
        }

        if (_weatherLifetime.IsCancellationRequested)
            return;

        _weatherAttempted = true;
        RefreshGallery();
        _nextWeatherRefresh = DateTimeOffset.UtcNow + WeatherRefreshInterval;
        UpdateLocationInfo();
        UpdatePlaylist();
    }

    private void WallpaperInfo_Changed(object sender, RoutedEventArgs e)
    {
        if (_wallpaper is not null)
            UpdateLocationInfo();
    }

    private void UpdateLocationInfo()
    {
        if (_wallpaper is null || _wallpaperItem is not { } item)
            return;

        WallpaperInfo? overlay = null;
        if (WallpaperInfoCheckBox.IsChecked == true)
        {
            var computerTime = DateTimeOffset.Now;
            var locationTime = LocalDateTimeFor(item, computerTime);
            var clockTime = locationTime ?? computerTime;
            string date = clockTime.ToString(locationTime.HasValue ? "dd MMM" : "dddd", Portuguese);
            var weather = WeatherFor(item);
            overlay = new(item.DisplayPrimary ?? item.Name, item.DisplaySecondary, clockTime.ToString("HH:mm", Portuguese),
                date, weather is null ? null : CurrentWeather.FormatTemperature(weather.Temperature));
        }

        try
        {
            _wallpaper.SetLocationOverlay(overlay);
        }
        catch (InvalidOperationException)
        {
            StatusText.Text = "Não foi possível exibir as informações sobre o wallpaper";
        }
    }

    private static string? LocalTimeFor(CatalogItem item) =>
        LocalDateTimeFor(item, DateTimeOffset.UtcNow)?.ToString("dd/MM · HH:mm", Portuguese);

    private static DateTimeOffset? LocalDateTimeFor(CatalogItem item, DateTimeOffset time) =>
        item.TimeZone is { Length: > 0 } zoneId && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone)
            ? TimeZoneInfo.ConvertTime(time, zone)
            : null;

    private void GalleryFilter_Changed(object sender, SelectionChangedEventArgs e) => ApplyGalleryFilters();

    private void GalleryKind_Changed(object sender, RoutedEventArgs e) => ApplyGalleryFilters();

    private void GalleryQuery_Changed(object sender, TextChangedEventArgs e) => ApplyGalleryFilters();

    private void ApplyGalleryFilters()
    {
        if (_clearingGalleryFilters) return;
        RefreshGallery();
        GalleryScroll?.ScrollToTop();
    }

    private void ClearGalleryFilters_Click(object sender, RoutedEventArgs e)
    {
        _clearingGalleryFilters = true;
        try
        {
            GalleryQuery.Clear();
            if (GalleryPlaylists.IsChecked != true)
            {
                CategoryCombo.SelectedIndex = 0;
                WeatherCombo.SelectedIndex = 0;
            }
        }
        finally { _clearingGalleryFilters = false; }
        ApplyGalleryFilters();
        GalleryQuery.Focus();
    }

    private void GalleryScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer viewer || e.OriginalSource != viewer || GalleryEdge is null)
            return;

        if (e.VerticalChange != 0) _expandedTile?.Collapse();
        GalleryEdge.Opacity = Math.Clamp(viewer.VerticalOffset / 24, 0, 1);
    }

    private void RefreshGallery()
    {
        if (GalleryCount is null || CategoryTiles is null || EmptyCategoryGallery is null)
            return;

        string query = GalleryQuery.Text.Trim();
        bool playlists = GalleryPlaylists.IsChecked == true;
        string? category = CategoryCombo.SelectedIndex > 0 ? CategoryCombo.SelectedItem as string : null;
        bool filterWeather = !playlists && WeatherCombo.SelectedIndex > 0;
        bool only4K = !playlists && category == FourKCategory;
        GalleryFilters.Visibility = playlists ? Visibility.Collapsed : Visibility.Visible;
        GallerySearchLabel.Text = playlists ? "Buscar playlist, câmera ou cidade" : "Buscar câmera, cidade ou vídeo";
        ClearGalleryFilters.IsEnabled = query.Length > 0 || !playlists && (category is not null || filterWeather);

        bool Contains(string value) => Portuguese.CompareInfo.IndexOf(value, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var visible = _galleryEntries
            .Where(section => section.IsPlaylist == playlists
                && (playlists || category is null || only4K || section.Name == category))
            .Select(section =>
            {
                var lives = _items.Where(item => section.Playlist is { } playlist
                        ? MatchesPlaylist(item, playlist) : section.Name == CategoryFor(item))
                    .Where(item => (!filterWeather || MatchesWeather(item)) && (!only4K || item.Supports4K)
                        && (Contains(section.Name) || Contains($"{item.Name} {item.Region} {item.DisplayPrimary} {item.DisplaySecondary}")))
                    .ToArray();
                return new { Section = section, Lives = lives,
                    EmptyVisibility = lives.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
            })
            .Where(row => row.Lives.Length > 0 || playlists && Contains(row.Section.Name))
            .OrderBy(row => !playlists && row.Section.Name == OfflineCategory)
            .ThenByDescending(row => playlists ? 0 : row.Lives.Length)
            .ToArray();
        _expandedTile?.Collapse();
        CategoryTiles.ItemsSource = visible;
        int count = playlists ? visible.Length : visible.Sum(row => row.Lives.Length);
        GalleryCount.Text = playlists ? count == 1 ? "1 playlist" : $"{count} playlists"
            : count == 1 ? "1 resultado" : $"{count} resultados";
        EmptyCategoryGallery.Text = playlists ? "Nenhuma playlist encontrada."
            : filterWeather && !_weatherAttempted ? "Consultando as condições locais…"
            : filterWeather && !_items.Any(HasConditionData) ? "Dados sobre as condições locais indisponíveis."
            : "Nenhum resultado corresponde aos filtros.";
        EmptyCategoryGallery.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CatalogList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var item = CatalogList.SelectedItem as CatalogItem;
        if (DetailsPanel is null) return;
        DetailsColumn.Width = new GridLength(item is null ? 0 : 285);
        DetailsPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewLocation.Text = item?.Name ?? "";
        PreviewMeta.Text = item?.DisplayMeta ?? "";

        var cover = item?.CoverSource is { } source
            ? new System.Windows.Media.ImageBrush(source) { Stretch = System.Windows.Media.Stretch.UniformToFill }
            : null;
        HeroPhoto.Background = cover ?? CatalogScenery.Background;
        UpdatePlaybackAppearance();
        FavoriteButton.ToolTip = _favorites.Contains(item?.Id ?? "") ? "Desmarcar favorita" : "Marcar como favorita";
        AutomationProperties.SetName(FavoriteButton, (string)FavoriteButton.ToolTip);
        FavoriteButton.Content = FavoriteLabel(item);
        UpdateLocationInfo();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (CatalogList.SelectedItem is not CatalogItem item)
        {
            StatusText.Text = "Selecione uma live no catálogo";
            return;
        }

        ApplySelectedWallpaper(item);
    }

    private void ApplySelectedWallpaper(CatalogItem item, bool fromTray = false)
    {
        try
        {
            StopPlaylist();
            PlayWallpaper(item);
        }
        catch (Exception ex)
        {
            item.SetAvailability(ex.Message, true);
            StatusText.Text = "Não foi possível iniciar o wallpaper";
            if (fromTray) ShowTrayPlaybackError(StatusText.Text);
            else System.Windows.MessageBox.Show(this, ex.Message, "Erro no wallpaper",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PlayWallpaper(CatalogItem item)
    {
        StartWallpaper(new WallpaperSelection(item, StabilizeCheckBox.IsChecked == true, SelectedVideoQuality));
    }

    private void StartWallpaper(WallpaperSelection selection, bool restoring = false, bool startPaused = false)
    {
        var item = selection.Item;
        var replacement = WallpaperSession.Start(item, selection.Stabilize, selection.Quality, startPaused,
            useFirefoxSession: FirefoxSessionCheckBox.IsChecked == true);
        _wallpaper?.Dispose();
        if (_wallpaperItem is { } previous && !previous.CanRetry)
            previous.SetAvailability(_wallpaperReady ? "Última reprodução confirmada" : "Ainda não testada");

        replacement.SetPerformance(SelectedFps, AutoPause.IsChecked == true);
        _wallpaper = replacement;
        _wallpaperItem = item;
        SelectAmbient(item);
        _wallpaperSelection = selection;
        _restoringWallpaper = restoring;
        _wallpaperReady = false;
        VideoResolutionText.Text = "";
        item.SetAvailability("Aguardando reprodução");

        UpdatePlaybackControls();
        ApplyImageAdjustments();
        StatusText.Text = startPaused ? "Live pausada" : $"Conectando a {item.Name}.";
        UpdateLocationInfo();
    }

    private void ConfirmWallpaper()
    {
        if (_wallpaperReady || _wallpaperSelection is not { } selection)
            return;

        _wallpaperReady = true;
        _lastConfirmedWallpaper = selection;
        _requestedLiveId = selection.Item.Id;
        if (!selection.Item.IsVideo && YoutubeDvrStream.Supports(selection.Item.Url))
        {
            _failedYouTubeLives.Clear();
            UpdateYouTubeConnectionNotice();
        }
        SaveSession();
    }

    private void RecordYouTubeConnectionFailure(CatalogItem item)
    {
        if (!_wallpaperReady && !item.IsVideo && item.IsOnline != false && YoutubeDvrStream.Supports(item.Url)
            && _failedYouTubeLives.Add(item.Url))
            UpdateYouTubeConnectionNotice();
    }

    private void UpdateYouTubeConnectionNotice() =>
        YouTubeConnectionNotice.Visibility = _failedYouTubeLives.Count >= 3 && SettingsNav.IsChecked != true
            ? Visibility.Visible : Visibility.Collapsed;

    private void OpenYouTubeSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsNav.IsChecked = true;
        SettingsTabs.SelectedIndex = 2;
        FirefoxSessionCheckBox.BringIntoView();
        FirefoxSessionCheckBox.Focus();
    }

    private void UpdateManualWallpaper(string? videoResolution)
    {
        if (_wallpaper is null && _recoveryCategory is not null)
        {
            TryCategoryReplacement();
            return;
        }
        if (_wallpaper is null || _wallpaper.IsSuspended || _wallpaperItem is not { } item)
            return;

        string? failure = _wallpaper.GetPlaybackFailure();
        bool offline = item.IsOnline == false;
        if (offline || failure is not null || _wallpaper.HasTimedOut)
        {
            if (videoResolution is null)
                RecordYouTubeConnectionFailure(item);
            string reason = offline ? "Fora do ar" : failure ?? "A transmissão demorou a responder.";
            item.SetAvailability(reason, true);
            if (_wallpaperReady || offline || _recoveryCategory is not null || _requestedLiveId == item.Id)
            {
                _recoveryCategory = item.Category;
                _retryAfter[item] = DateTimeOffset.UtcNow.AddMinutes(2);
                CloseWallpaper();
                TryCategoryReplacement();
                return;
            }
            var previous = !_wallpaperReady && !_restoringWallpaper &&
                _lastConfirmedWallpaper != _wallpaperSelection ? _lastConfirmedWallpaper : null;
            bool wasRestoring = _restoringWallpaper;
            CloseWallpaper();

            if (previous is not null)
            {
                try
                {
                    StartWallpaper(previous, restoring: true);
                    StatusText.Text = $"Não foi possível abrir {item.Name}. Voltando para {previous.Item.Name}.";
                    return;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    CloseWallpaper();
                    previous.Item.SetAvailability(ex.Message, true);
                    reason = $"Não foi possível restaurar {previous.Item.Name}.";
                    _requestedLiveId = null;
                }
            }

            if (_requestedLiveId == item.Id)
                _requestedLiveId = null;
            SaveSession();
            UpdatePlaybackControls();
            StatusText.Text = wasRestoring ? $"Não foi possível restaurar {item.Name}. {reason}" : reason;
            return;
        }

        if (videoResolution is not null && !_wallpaperReady)
        {
            _recoveryCategory = null;
            ConfirmWallpaper();
            StatusText.Text = "Em reprodução";
        }
    }

    private void TryCategoryReplacement()
    {
        var now = DateTimeOffset.UtcNow;
        var next = _items.FirstOrDefault(item => item.Category == _recoveryCategory
            && item.IsOnline != false && _retryAfter.GetValueOrDefault(item) <= now);
        if (next is null)
        {
            StatusText.Text = $"Aguardando uma live disponível em {_recoveryCategory}.";
            UpdatePlaybackControls();
            return;
        }
        try
        {
            PlayWallpaper(next);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _retryAfter[next] = now.AddMinutes(2);
            next.SetAvailability(ex.Message, true);
            CloseWallpaper();
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopWallpaper();

    private void StopWallpaper()
    {
        StopPlaylist();
        CloseWallpaper();
        _lastConfirmedWallpaper = null;
        _requestedLiveId = null;
        UpdatePlaybackControls();
        SaveSession();
        StatusText.Text = "Wallpaper parado";
    }

    private void CloseWallpaper()
    {
        _wallpaper?.Dispose();
        _wallpaper = null;
        if (_wallpaperItem is { } previous && !previous.CanRetry)
            previous.SetAvailability(_wallpaperReady ? "Última reprodução confirmada" : "Ainda não testada");
        _wallpaperItem = null;
        SelectAmbient(null);
        _wallpaperSelection = null;
        _wallpaperReady = false;
        _restoringWallpaper = false;
        VideoResolutionText.Text = "";
        UpdateGraphicsFallbackNotice();
    }

    private void StopPlaylist()
    {
        _activePlaylist = null;
        _recoveryCategory = null;
        _retryAfter.Clear();
        UpdatePlaybackControls();
    }

    private void UpdateGraphicsFallbackNotice()
    {
        var next = _wallpaper?.UsesSoftwareFallback == true ? Visibility.Visible : Visibility.Collapsed;
        if (GraphicsFallbackNotice.Visibility == next) return;
        GraphicsFallbackNotice.Visibility = next;
        if (next == Visibility.Visible)
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(GraphicsFallbackNoticeText)?
                .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private void UpdatePlaybackAppearance()
    {
        UpdateGraphicsFallbackNotice();
        bool applied = _wallpaperItem is not null && _wallpaper is not null;
        bool visible = applied && _wallpaper!.IsSuspended == false && VideoResolutionText.Text.Length > 0;
        PlaybackLight.Fill = (System.Windows.Media.Brush)FindResource(visible ? "Accent" : "Muted");
        PlayingName.Text = _wallpaperItem?.Name ?? "";
        ApplyLabel.Text = applied && ReferenceEquals(CatalogList.SelectedItem, _wallpaperItem)
            ? (_wallpaper!.IsSuspended || visible ? "Wallpaper aplicado" : "Conectando…") : CatalogList.SelectedItem is CatalogItem { CanRetry: true } ? "Tentar novamente" : "Aplicar wallpaper";
    }

    private void UpdatePlaybackControls()
    {
        bool active = _activePlaylist is not null || _wallpaper is not null || _requestedLiveId is not null || _recoveryCategory is not null;
        UpdatePlaybackAppearance();
        StopButton.IsEnabled = active;
        StopButton.Content = _activePlaylist is not null ? "Parar playlist" : "Parar wallpaper";
        StopButton.Visibility = active || CategoryGallery.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CategoryTile { Playlist: { } playlist })
            return;

        _activePlaylist = playlist;
        _requestedLiveId = null;
        SaveSession();
        _nextPlaylistChange = DateTimeOffset.MinValue;
        _recoveryCategory = null;
        _retryAfter.Clear();
        UpdatePlaybackControls();
        UpdatePlaylist();
    }

    private void UpdatePlaylist()
    {
        if (_activePlaylist is not { } playlist || _wallpaper?.IsSuspended == true)
            return;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var current = _wallpaperItem;
        bool stillMatches = current is not null && MatchesPlaylist(current, playlist);
        string? failure = _wallpaper?.GetPlaybackFailure();
        bool failed = failure is not null || _wallpaper?.HasTimedOut == true || (current is not null && current.IsOnline == false);
        if (failed) current?.SetAvailability(failure ?? "A transmissão demorou a responder.", true);
        if (!failed && _wallpaper?.GetVideoResolution() is not null)
            ConfirmWallpaper();
        if (failed && current is not null)
        {
            if (_wallpaper?.GetVideoResolution() is null)
                RecordYouTubeConnectionFailure(current);
            _retryAfter[current] = now.AddMinutes(2);
        }

        if (!failed && current is not null && !_weatherAttempted && now < _nextPlaylistChange) return;
        if (stillMatches && !failed && now < _nextPlaylistChange)
            return;

        int currentIndex = current is null ? -1 : _items.IndexOf(current);
        var next = _items.Skip(currentIndex + 1).Concat(_items.Take(currentIndex + 1))
            .Where(item => item != current && MatchesPlaylist(item, playlist)
                                && _retryAfter.GetValueOrDefault(item) <= now)
            .OrderByDescending(item => failed && item.Category == current?.Category)
            .FirstOrDefault();
        if (next is null)
        {
            if (stillMatches && !failed)
            {
                _nextPlaylistChange = now.AddMinutes(15);
                StatusText.Text = $"{PlaylistName(playlist)} · {current!.Name}";
                return;
            }

            CloseWallpaper();
            _requestedLiveId = null;
            SaveSession();
            StatusText.Text = $"{PlaylistName(playlist)} · aguardando câmeras disponíveis";
            return;
        }

        try
        {
            PlayWallpaper(next);
            _nextPlaylistChange = now.AddMinutes(15);
            StatusText.Text = $"{PlaylistName(playlist)} · {next.Name}";
        }
        catch (Exception ex)
        {
            next.SetAvailability(ex.Message, true);
            _retryAfter[next] = now.AddMinutes(2);
            StatusText.Text = $"{PlaylistName(playlist)} · procurando outra câmera";
        }
    }

    private void OpenQuality_Click(object sender, RoutedEventArgs e)
    {
        SettingsNav.IsChecked = true;
        SettingsTabs.SelectedIndex = 1;
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        BrightnessSlider.Value = 0;
        ContrastSlider.Value = 5;
        SaturationSlider.Value = 5;
    }

    private void ImageAdjustment_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        SaveSession();
        if (_wallpaper is null)
            return;

        try
        {
            ApplyImageAdjustments();
        }
        catch (InvalidOperationException)
        {
            StatusText.Text = "Não foi possível ajustar a imagem";
        }
    }

    private void SmoothEdges_Changed(object sender, RoutedEventArgs e)
    {
        ApplyImageAdjustments();
        SaveSession();
    }

    private void ApplyImageAdjustments() =>
        _wallpaper?.SetImageAdjustments((int)BrightnessSlider.Value, (int)ContrastSlider.Value,
            (int)SaturationSlider.Value, SmoothEdgesCheckBox?.IsChecked == true);

    private string FavoriteLabel(CatalogItem? item) =>
        item is not null && _favorites.Contains(item.Id) ? "★" : "☆";

    private void FavoriteButton_Click(object? sender, EventArgs e) => UpdateSavedLive(sender, toggleFavorite: true);

    private void SaveLive_Click(object? sender, EventArgs e) => UpdateSavedLive(sender, toggleFavorite: false);

    private void UpdateSavedLive(object? sender, bool toggleFavorite)
    {
        if ((sender is LiveTile tile ? tile.DataContext : CatalogList.SelectedItem) is not CatalogItem item)
            return;

        try
        {
            string directory = Path.GetDirectoryName(SavedLivesPath)!;
            Directory.CreateDirectory(directory);
            using var writeLock = File.Open(Path.Combine(directory, "favorites.lock"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None);
            var state = ReadSavedLives();
            var saved = new HashSet<string>(state.Saved, StringComparer.Ordinal);
            var favorites = new HashSet<string>(state.Favorites, StringComparer.Ordinal);
            if (toggleFavorite)
            {
                if (!favorites.Remove(item.Id))
                {
                    favorites.Add(item.Id);
                    saved.Add(item.Id);
                }
            }
            else if (!saved.Add(item.Id))
                favorites.Remove(item.Id);

            string pending = SavedLivesPath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(new SavedLivesState([.. saved], [.. favorites])));
            File.Move(pending, SavedLivesPath, overwrite: true);
            _savedLives.Clear();
            _savedLives.UnionWith(saved);
            _favorites.Clear();
            _favorites.UnionWith(favorites);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            StatusText.Text = "Não foi possível atualizar as lives salvas.";
            return;
        }

        if (sender is LiveTile galleryTile)
            UpdateTileSavedControls(galleryTile, item);
        else
            RefreshCatalog();
    }

    private void UpdateTileSavedControls(LiveTile tile, CatalogItem item)
    {
        tile.Save.Content = _savedLives.Contains(item.Id) ? "Remover" : "Salvar";
        tile.Favorite.Content = FavoriteLabel(item);
        tile.Favorite.ToolTip = _favorites.Contains(item.Id) ? "Desmarcar favorita" : "Marcar como favorita";
        AutomationProperties.SetName(tile.Favorite, (string)tile.Favorite.ToolTip);
    }

    private void Navigation_Checked(object sender, RoutedEventArgs e)
    {
        if (LiveBrowser is null || CategoryGallery is null || SettingsPage is null ||
            YouTubeConnectionNotice is null || QualityControls is null)
            return;

        bool showCatalog = CatalogNav.IsChecked == true;
        bool showSettings = SettingsNav.IsChecked == true;
        _expandedTile?.Collapse();
        CategoryGallery.Visibility = showCatalog ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        LiveBrowser.Visibility = showCatalog || showSettings ? Visibility.Collapsed : Visibility.Visible;
        if (!showCatalog && !showSettings) RefreshCatalog();
        UpdateYouTubeConnectionNotice();
        UpdatePlaybackControls();
    }

    private void OpenCatalog_Click(object sender, RoutedEventArgs e) => CatalogNav.IsChecked = true;

    private void Window_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (!CategoryGallery.IsVisible) return;

        ScrollViewer? row = null;
        var source = e.OriginalSource as DependencyObject;
        while (source is not null)
        {
            if (source == TileOverlay && _expandedTile is { } expanded)
            {
                source = expanded;
                continue;
            }
            if (source is ScrollViewer { Name: "RowViewer", Content: ItemsControl { HasItems: true } } viewer)
            {
                row = viewer;
                break;
            }
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }

        e.Handled = true;
        _expandedTile?.Collapse();
        if (row is not null)
        {
            if (row.ScrollableWidth > 1) ScrollGalleryRow(row, e);
        }
        else
        {
            GalleryScroll.ScrollToVerticalOffset(GalleryScroll.VerticalOffset - e.Delta * .5);
        }
    }

    private static void ScrollGalleryRow(ScrollViewer row, System.Windows.Input.MouseWheelEventArgs e)
    {
        double step = e.Delta * .5;
        double target = Math.Clamp(row.HorizontalOffset - step, 0, row.ScrollableWidth);
        if (Math.Abs(target - row.HorizontalOffset) > .1)
        {
            ClearRowGlow(row);
            row.ScrollToHorizontalOffset(target);
        }
        else
        {
            if (row.ScrollableWidth > 1 && row.Parent is Grid container)
            {
                var side = e.Delta > 0 ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right;
                var edge = container.Children.OfType<System.Windows.Shapes.Rectangle>()
                    .First(rectangle => rectangle.HorizontalAlignment == side);
                edge.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                    .56, 0, TimeSpan.FromMilliseconds(480)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }

        }
    }

    private void GalleryRow_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) =>
        ClearRowGlow((ScrollViewer)sender);

    private static void ClearRowGlow(ScrollViewer row)
    {
        if (row.Parent is Grid container)
            foreach (var edge in container.Children.OfType<System.Windows.Shapes.Rectangle>())
                edge.BeginAnimation(OpacityProperty, null);
    }

    private void PreviousLives_Click(object sender, RoutedEventArgs e) => MoveLives(sender, -1);
    private void NextLives_Click(object sender, RoutedEventArgs e) => MoveLives(sender, 1);

    private static void MoveLives(object sender, int direction)
    {
        if (sender is System.Windows.Controls.Button { Tag: ScrollViewer row })
            row.ScrollToHorizontalOffset(row.HorizontalOffset + direction * Math.Max(210, Math.Floor(row.ViewportWidth / 210) * 210));
    }

    private void RowViewer_Loaded(object sender, RoutedEventArgs e) => UpdateRowArrows((ScrollViewer)sender);
    private void RowViewer_Changed(object sender, ScrollChangedEventArgs e)
    {
        var row = (ScrollViewer)sender;
        if (ReferenceEquals(e.OriginalSource, row) && e.HorizontalChange != 0)
            _expandedTile?.Collapse();
        UpdateRowArrows(row);
    }

    private static void UpdateRowArrows(ScrollViewer row)
    {
        if (row.Tag is not StackPanel arrows)
            return;
        arrows.Visibility = row.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
        arrows.Children[0].IsEnabled = row.HorizontalOffset > 1;
        arrows.Children[1].IsEnabled = row.HorizontalOffset < row.ScrollableWidth - 1;
    }

    private void LiveTile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is LiveTile { DataContext: CatalogItem item } tile)
            UpdateTileSavedControls(tile, item);
    }

    private void LiveTile_Expanded(object? sender, EventArgs e)
    {
        if (sender is not LiveTile { DataContext: CatalogItem item } tile) return;
        if (_expandedTile is { IsPinned: true } && !tile.IsPinned)
        {
            tile.Collapse();
            return;
        }
        _expandedTile?.Collapse();
        _expandedTile = tile;
        UpdateTileSavedControls(tile, item);
        UpdateTileWeather(tile, item);
        tile.ShowOverlay(TileOverlay);
    }

    private void LiveTile_Collapsed(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, _expandedTile)) _expandedTile = null;
    }

    private void ApplyTile_Click(object? sender, EventArgs e)
    {
        if (sender is LiveTile { DataContext: CatalogItem item }) ApplySelectedWallpaper(item);
    }

    private void UpdateTileWeather(LiveTile tile, CatalogItem item)
    {
        string? localTime = LocalTimeFor(item);
        var reading = WeatherFor(item);
        tile.WeatherSymbol.Text = reading?.Symbol ?? "◷";
        tile.Temperature.Visibility = reading is null ? Visibility.Collapsed : Visibility.Visible;
        tile.Temperature.Text = reading is null ? "" : CurrentWeather.FormatTemperature(reading.Temperature);
        tile.Condition.Text = reading?.Condition ?? (_weatherAttempted ? "Clima indisponível" : "Buscando o clima…");
        tile.LocalTime.Visibility = localTime is null ? Visibility.Collapsed : Visibility.Visible;
        tile.LocalTime.Text = localTime is null ? "" : $"Hora local · {localTime}";
    }

    private HashSet<string> ReadFavorites()
    {
        string[]? ids;
        try
        {
            ids = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_favoritesPath));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            ids = null;
        }
        return new HashSet<string>(ids ?? [], StringComparer.Ordinal);
    }

    private SavedLivesState ReadSavedLives()
    {
        try
        {
            return JsonSerializer.Deserialize<SavedLivesState>(File.ReadAllText(SavedLivesPath))
                is { Saved: not null, Favorites: not null } state
                ? state : throw new JsonException("Lista de lives salvas inválida.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            string[] legacy = ReadFavorites().ToArray();
            return new SavedLivesState(legacy, legacy);
        }
    }

    private void LoadFavorites()
    {
        try
        {
            var state = ReadSavedLives();
            _savedLives.UnionWith(state.Saved);
            _favorites.UnionWith(state.Favorites);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // O catálogo continua disponível se o arquivo de preferências não puder ser lido.
        }
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void RestoreFromTray()
    {
        if (_exitRequested) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
            WindowState = _restoreState;

        if (!Activate() && !Topmost)
        {
            Topmost = true;
            Activate();
            Topmost = false;
        }
        Focus();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized)
            HideToTray();
        else
            _restoreState = WindowState;
    }

    private void HideToTray()
    {
        _expandedTile?.Collapse();
        Hide();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exitRequested)
            return;

        e.Cancel = true;
        HideToTray();
    }

    protected override void OnClosed(EventArgs e)
    {
        SaveSession();
        _sessionLoaded = false;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _mountainIcon.Dispose();
        _trayMenu.Dispose();
        StopWallpaper();
        _clock.Stop();
        _weatherLifetime.Cancel();
        _statusClient.Dispose();
        _weatherClient.Dispose();
        _weatherLifetime.Dispose();
        FlushAmbient();
        base.OnClosed(e);
    }
}
