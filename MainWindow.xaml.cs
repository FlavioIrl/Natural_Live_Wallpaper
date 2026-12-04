using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class MainWindow : Window
{
    private const int CatalogPageSize = 6;
    private readonly List<CatalogItem> _items = [];
    private CategoryTile[] _galleryEntries = [];
    private CategoryTile[] _categoryTiles = [];
    private CatalogItem[] _filteredItems = [];
    private int _catalogPage;
    private WallpaperForm? _wallpaper;
    private CatalogItem? _wallpaperItem;
    private readonly HashSet<string> _favorites = new(StringComparer.Ordinal);
    private readonly string _favoritesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NaturalLifeWallpaper", "favorites.json");
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private readonly HttpClient _weatherClient = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly CancellationTokenSource _weatherLifetime = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<CatalogItem, CurrentWeather> _weather = [];
    private DateTimeOffset _nextWeatherRefresh;
    private bool _weatherLoading;
    private bool _weatherAttempted;
    private enum WeatherPlaylist { Snow, RainOrClouds, Rain }
    private WeatherPlaylist? _browsedPlaylist;
    private WeatherPlaylist? _activePlaylist;
    private readonly Dictionary<CatalogItem, DateTimeOffset> _playlistRetryAfter = [];
    private DateTimeOffset _nextPlaylistChange;
    private DateTimeOffset? _playlistLoadDeadline;

    private sealed record CategoryTile(string Name, WeatherPlaylist? Playlist = null)
    {
        public bool IsPlaylist => Playlist is not null;

    }

    public MainWindow()
    {
        InitializeComponent();
        LoadFavorites();
        LoadCatalog();
        _clock.Tick += Clock_Tick;
        Loaded += (_, _) => _clock.Start();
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
                item.CoverSource = LoadCover(item.Cover);
                _items.Add(item);
            }

            _categoryTiles = _items.GroupBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.Create(Portuguese, ignoreCase: true))
                .Select(group => new CategoryTile(group.Key))
                .ToArray();
            CategoryCombo.ItemsSource = _categoryTiles.Select(tile => tile.Name).Prepend("Todas").ToArray();
            CategoryCombo.SelectedIndex = 0;
            CategoryTile[] playlists = _items.Count == 0 ? [] :
            [
                new(PlaylistName(WeatherPlaylist.Snow), WeatherPlaylist.Snow),
                new(PlaylistName(WeatherPlaylist.Rain), WeatherPlaylist.Rain),
                new(PlaylistName(WeatherPlaylist.RainOrClouds), WeatherPlaylist.RainOrClouds)
            ];
            _galleryEntries = playlists.Concat(_categoryTiles).ToArray();
            var scenery = _items.FirstOrDefault(item => item.Id == "canmore-ha-ling")?.CoverSource;
            if (scenery is not null)
                CatalogScenery.Background = new ImageBrush(scenery) { Stretch = Stretch.UniformToFill };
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

    private static BitmapImage? LoadCover(string? cover)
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
        if (CatalogList is null || CategoryCombo is null || WeatherCombo is null || SearchBox is null
            || CategoryGallery.Visibility == Visibility.Visible)
            return;

        string query = SearchBox.Text.Trim();
        string? category = CategoryCombo.SelectedItem as string;
        bool favoritesOnly = HomeNav.IsChecked == true;
        var previous = CatalogList.SelectedItem as CatalogItem;
        CatalogHeading.Text = favoritesOnly ? "Suas lives favoritas"
            : _browsedPlaylist is { } playlist ? PlaylistName(playlist)
            : category is null or "Todas" ? "Todas as lives" : category;

        _filteredItems = favoritesOnly
            ? _items.Where(item => _favorites.Contains(item.Id)).ToArray()
            : _items.Where(item =>
            (category is null or "Todas" || string.Equals(item.Category, category, StringComparison.OrdinalIgnoreCase))
            && MatchesWeather(item)
            && (_browsedPlaylist is not { } playlistFilter || MatchesPlaylist(item, playlistFilter))
            && CultureInfo.CurrentCulture.CompareInfo.IndexOf(
                $"{item.Name} {item.Category} {item.Region}", query,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToArray();

        int previousIndex = previous is null ? -1 : Array.IndexOf(_filteredItems, previous);
        _catalogPage = previousIndex < 0 ? 0 : previousIndex / CatalogPageSize;
        ShowCatalogPage(previous);
        EmptyCatalog.Visibility = !favoritesOnly && _filteredItems.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyCatalog.Text = _browsedPlaylist is not null && !favoritesOnly
            ? _weatherAttempted ? "Nenhuma câmera corresponde à playlist agora." : "Buscando condições do tempo…"
            : WeatherCombo.SelectedIndex switch
        {
            > 0 when !_weatherAttempted => "Consultando as condições locais…",
            > 0 when !_items.Any(HasConditionData) => "Dados sobre as condições locais indisponíveis no momento.",
            > 0 when !_items.All(HasConditionData) => "Nenhum local com dados disponíveis corresponde ao filtro.",
            _ => "Nenhuma live encontrada."
        };
    }

    private CurrentWeather? WeatherFor(CatalogItem item) =>
        _weather.TryGetValue(item, out var reading) && DateTimeOffset.UtcNow - reading.ObservedAt <= TimeSpan.FromMinutes(30)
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

    private bool MatchesPlaylist(CatalogItem item, WeatherPlaylist playlist) => playlist switch
    {
        WeatherPlaylist.Snow => IsSnowyLandscape(item),
        WeatherPlaylist.Rain => WeatherFor(item)?.IsRainy == true,
        WeatherPlaylist.RainOrClouds => WeatherFor(item)?.IsRainyOrCloudy == true,
        _ => false
    };

    private static string PlaylistName(WeatherPlaylist playlist) =>
        playlist switch { WeatherPlaylist.Snow => "Paisagens com neve", WeatherPlaylist.Rain => "Chovendo agora", _ => "Chuva ou céu nublado" };

    private bool IsSnowyLandscape(CatalogItem item) => item.SnowyRecording
        || WeatherFor(item) is { HasSnowOnGround: true } or { IsSnowy: true };

    private bool HasConditionData(CatalogItem item) => WeatherCombo.SelectedIndex is 3 or 4
        ? WeatherFor(item)?.IsDay is not null
        : WeatherFor(item) is not null;

    private async void Clock_Tick(object? sender, EventArgs e)
    {
        UpdateLocationInfo();
        if (LivePopover.IsOpen && LivePopover.DataContext is CatalogItem openItem)
            UpdatePopoverWeather(openItem);
        string? videoResolution = _wallpaper?.GetVideoResolution();
        VideoResolutionText.Text = videoResolution ?? "";
        UpdatePlaylist(videoResolution);
        if (_items.Count == 0 || _weatherLoading || DateTimeOffset.UtcNow < _nextWeatherRefresh)
            return;

        _weatherLoading = true;
        try
        {
            _weather = await CurrentWeather.FetchAsync(_weatherClient, _items, _weatherLifetime.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            // A última observação continua válida até completar 30 minutos.
        }
        finally
        {
            _weatherLoading = false;
        }

        if (_weatherLifetime.IsCancellationRequested)
            return;

        _weatherAttempted = true;
        RefreshGallery();
        _nextWeatherRefresh = DateTimeOffset.UtcNow.AddMinutes(5);
        if (CatalogFilters.IsVisible && (_browsedPlaylist is not null || WeatherCombo.SelectedIndex > 0))
            RefreshCatalog();
        else
            UpdateLocationInfo();
        UpdatePlaylist(_wallpaper?.GetVideoResolution());
    }

    private void WallpaperInfo_Changed(object sender, RoutedEventArgs e)
    {
        if (_wallpaper is not null)
            UpdateLocationInfo();
    }

    private void UpdateLocationInfo()
    {
        if (CatalogList.SelectedItem is CatalogItem selected)
        {
            string? time = LocalTimeFor(selected);
            var reading = WeatherFor(selected);
            string weather = reading?.Label ?? (_weatherAttempted ? "Clima sem dados no momento" : "Buscando informações do clima…");
            if (CatalogNav.IsChecked == true && (_browsedPlaylist == WeatherPlaylist.Snow || WeatherCombo.SelectedIndex == 2))
            {
                if (selected.SnowyRecording)
                    weather += "\nGravação com neve";
                else if (reading is { HasSnowOnGround: true })
                    weather += "\nNeve no solo estimada";
            }
            WeatherDetails.Text = time is null ? weather : $"{time}\n{weather}";
            WeatherDetails.ToolTip = reading is null ? null : "Dados do clima fornecidos pelo serviço Open-Meteo.";
        }

        if (_wallpaper is null || _wallpaperItem is not { } item)
            return;

        WallpaperInfo? overlay = null;
        if (WallpaperInfoCheckBox.IsChecked == true)
        {
            var local = LocalDateTimeFor(item, DateTimeOffset.UtcNow);
            var weather = WeatherFor(item);
            string? weatherTime = weather is null ? null
                : LocalDateTimeFor(item, weather.ObservedAt)?.ToString("HH:mm", Portuguese);
            overlay = new(item.Name, local?.ToString("HH:mm", Portuguese),
                local?.ToString("dd MMM", Portuguese), weather, weatherTime);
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

    private void ShowCatalogPage(CatalogItem? preferred = null)
    {
        CatalogItem[] page = _filteredItems.Skip(_catalogPage * CatalogPageSize).Take(CatalogPageSize).ToArray();
        CatalogList.ItemsSource = page;
        CatalogList.SelectedItem = page.Contains(preferred) ? preferred : page.FirstOrDefault();
        CatalogPaging.Visibility = _filteredItems.Length > CatalogPageSize ? Visibility.Visible : Visibility.Collapsed;
        PreviousPageButton.IsEnabled = _catalogPage > 0;
        NextPageButton.IsEnabled = (_catalogPage + 1) * CatalogPageSize < _filteredItems.Length;
        UpdateSelection();
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e)
    {
        _catalogPage--;
        ShowCatalogPage();
    }

    private void NextPage_Click(object sender, RoutedEventArgs e)
    {
        _catalogPage++;
        ShowCatalogPage();
    }

    private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshCatalog();

    private void GalleryKind_Changed(object sender, RoutedEventArgs e) => RefreshGallery();

    private void GalleryQuery_Changed(object sender, TextChangedEventArgs e) => RefreshGallery();

    private void GalleryScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer viewer || e.OriginalSource != viewer || GalleryEdge is null)
            return;

        if (e.VerticalChange != 0 && LivePopover.IsOpen)
            LivePopover.IsOpen = false;
        GalleryEdge.Opacity = Math.Clamp(viewer.VerticalOffset / 24, 0, 1);
        // Só reduza a altura quando ainda houver conteúdo para rolar após a mudança.
        if (viewer.VerticalOffset >= 16 && viewer.ScrollableHeight > 80)
        {
            GalleryTitle.FontSize = 25;
            GalleryIntro.Visibility = Visibility.Collapsed;
        }
        else if (viewer.VerticalOffset <= 1)
        {
            GalleryTitle.FontSize = 36;
            GalleryIntro.Visibility = Visibility.Visible;
        }
    }

    private void RefreshGallery()
    {
        if (GalleryCount is null || CategoryTiles is null || EmptyCategoryGallery is null)
            return;

        string query = GalleryQuery.Text.Trim();
        bool Contains(string value) => Portuguese.CompareInfo.IndexOf(value, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var visible = _galleryEntries
            .Where(section => (GalleryCategories.IsChecked != true || !section.IsPlaylist)
                && (GalleryPlaylists.IsChecked != true || section.IsPlaylist))
            .Select(section =>
            {
                var lives = _items.Where(item => section.Playlist is { } playlist
                        ? MatchesPlaylist(item, playlist) : section.Name == item.Category)
                    .Where(item => Contains(section.Name) || Contains(item.Name + " " + item.Region))
                    .ToArray();
                return new { Section = section, Lives = lives,
                    EmptyVisibility = lives.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
            })
            .Where(row => row.Lives.Length > 0 || Contains(row.Section.Name))
            .ToArray();
        LivePopover.IsOpen = false;
        CategoryTiles.ItemsSource = visible;
        GalleryCount.Text = query.Length > 0 ? "Resultados da busca" : GalleryPlaylists.IsChecked == true
            ? "Playlists de clima" : GalleryCategories.IsChecked == true ? "Categorias" : $"{_items.Count} transmissões no catálogo";
        EmptyCategoryGallery.Text = "Nenhuma categoria ou playlist encontrada.";
        EmptyCategoryGallery.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshCatalog();

    private void CatalogList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var item = CatalogList.SelectedItem as CatalogItem;
        bool emptyHome = item is null && HomeNav.IsChecked == true;
        DetailsPanel.Visibility = item is null ? Visibility.Hidden : Visibility.Visible;
        LiveBadge.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        OpenCatalogButton.Visibility = emptyHome ? Visibility.Visible : Visibility.Collapsed;
        PreviewLocation.Text = item?.Name ?? (emptyHome ? "Nenhuma live favoritada" : "Nenhuma live selecionada");
        PreviewMeta.Text = item?.DisplayMeta ?? (emptyHome ? "Favorite uma live em Catálogos para vê-la aqui." : "");
        LocationTitle.Text = item?.Name ?? "";
        LocationMeta.Text = item?.DisplayMeta ?? "";
        LocationDescription.Text = item?.Description ?? "";

        var cover = item?.CoverSource is { } source
            ? new System.Windows.Media.ImageBrush(source) { Stretch = System.Windows.Media.Stretch.UniformToFill }
            : null;
        HeroPhoto.Background = cover;
        DetailPhoto.Background = cover;
        FavoriteButton.Content = item is not null && _favorites.Contains(item.Id) ? "★  Favoritado" : "☆  Favoritar";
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

    private void ApplySelectedWallpaper(CatalogItem item)
    {
        try
        {
            StopPlaylist();
            PlayWallpaper(item);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Não foi possível iniciar o wallpaper";
            System.Windows.MessageBox.Show(this, ex.Message, "Erro no wallpaper",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PlayWallpaper(CatalogItem item)
    {
        VideoQuality quality = QualityCombo.SelectedIndex switch
        {
            1 => VideoQuality.Economy,
            2 => VideoQuality.High,
            _ => VideoQuality.Automatic
        };

        if (_wallpaper is null)
        {
            var wallpaper = new WallpaperForm();
            wallpaper.Show();
            try
            {
                wallpaper.Start(item.Url, StabilizeCheckBox.IsChecked == true, quality);
                _wallpaper = wallpaper;
            }
            catch
            {
                wallpaper.Close();
                throw;
            }
        }
        else
        {
            _wallpaper.Play(item.Url, StabilizeCheckBox.IsChecked == true, quality);
        }

        UpdatePlaybackControls();
        _wallpaperItem = item;
        ApplyImageAdjustments();
        StatusText.Text = $"{item.Name} aplicada";
        UpdateLocationInfo();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopWallpaper();

    private void StopWallpaper()
    {
        StopPlaylist();
        CloseWallpaper();
        UpdatePlaybackControls();
        StatusText.Text = "Wallpaper parado";
    }

    private void CloseWallpaper()
    {
        _wallpaper?.Close();
        _wallpaper = null;
        _wallpaperItem = null;
        VideoResolutionText.Text = "";
    }

    private void StopPlaylist()
    {
        _activePlaylist = null;
        _playlistLoadDeadline = null;
        _playlistRetryAfter.Clear();
        UpdatePlaybackControls();
    }

    private void UpdatePlaybackControls()
    {
        bool active = _activePlaylist is not null || _wallpaper is not null;
        StopButton.IsEnabled = active;
        StopButton.Content = _activePlaylist is not null ? "Parar playlist" : "Parar wallpaper";
        StopButton.Visibility = active || CategoryGallery.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (_browsedPlaylist is not { } playlist)
            return;

        _activePlaylist = playlist;
        _nextPlaylistChange = DateTimeOffset.MinValue;
        _playlistLoadDeadline = null;
        _playlistRetryAfter.Clear();
        UpdatePlaybackControls();
        UpdatePlaylist(_wallpaper?.GetVideoResolution());
    }

    private void UpdatePlaylist(string? videoResolution)
    {
        if (_activePlaylist is not { } playlist)
            return;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var current = _wallpaperItem;
        bool stillMatches = current is not null && MatchesPlaylist(current, playlist);
        bool failed = _playlistLoadDeadline is { } deadline && now >= deadline && videoResolution is null;
        if (failed && current is not null)
            _playlistRetryAfter[current] = now.AddMinutes(2);

        if (stillMatches && !failed && now < _nextPlaylistChange)
            return;

        int currentIndex = current is null ? -1 : _items.IndexOf(current);
        var next = _items.Skip(currentIndex + 1).Concat(_items.Take(currentIndex + 1))
            .FirstOrDefault(item => item != current && MatchesPlaylist(item, playlist)
                                    && _playlistRetryAfter.GetValueOrDefault(item) <= now);
        if (next is null)
        {
            if (stillMatches && !failed)
            {
                _nextPlaylistChange = now.AddMinutes(15);
                _playlistLoadDeadline ??= now.AddSeconds(30);
                StatusText.Text = $"{PlaylistName(playlist)} · {current!.Name}";
                return;
            }

            CloseWallpaper();
            _playlistLoadDeadline = null;
            StatusText.Text = $"{PlaylistName(playlist)} · aguardando câmeras disponíveis";
            return;
        }

        try
        {
            PlayWallpaper(next);
            _nextPlaylistChange = now.AddMinutes(15);
            _playlistLoadDeadline = now.AddSeconds(30);
            StatusText.Text = $"{PlaylistName(playlist)} · {next.Name}";
        }
        catch (Exception)
        {
            _playlistRetryAfter[next] = now.AddMinutes(2);
            StatusText.Text = $"{PlaylistName(playlist)} · procurando outra câmera";
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        BrightnessSlider.Value = 0;
        ContrastSlider.Value = 5;
        SaturationSlider.Value = 5;
    }

    private void ImageAdjustment_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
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

    private void ApplyImageAdjustments() =>
        _wallpaper?.SetImageAdjustments((int)BrightnessSlider.Value, (int)ContrastSlider.Value, (int)SaturationSlider.Value);

    private void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (CatalogList.SelectedItem is not CatalogItem item)
            return;

        try
        {
            string directory = Path.GetDirectoryName(_favoritesPath)!;
            Directory.CreateDirectory(directory);
            using var writeLock = File.Open(Path.Combine(directory, "favorites.lock"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None);
            var saved = ReadFavorites();
            if (_favorites.Contains(item.Id))
                saved.Remove(item.Id);
            else
                saved.Add(item.Id);

            string pending = _favoritesPath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(saved));
            File.Move(pending, _favoritesPath, overwrite: true);
            _favorites.Clear();
            _favorites.UnionWith(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            StatusText.Text = "Não foi possível salvar os favoritos.";
            return;
        }

        if (HomeNav.IsChecked == true)
            RefreshCatalog();
        else
            UpdateSelection();
    }

    private void Navigation_Checked(object sender, RoutedEventArgs e)
    {
        if (CatalogHeading is null || CatalogFilters is null || QualityControls is null)
            return;

        if (CatalogNav.IsChecked == true)
        {
            ShowCategoryGallery();
            return;
        }

        ShowLiveBrowser(showFilters: false);
        RefreshCatalog();
    }

    private void OpenCatalog_Click(object sender, RoutedEventArgs e) => CatalogNav.IsChecked = true;

    private void BackToCategories_Click(object sender, RoutedEventArgs e) => ShowCategoryGallery();

    private void ShowCategoryGallery()
    {
        LiveBrowser.Visibility = Visibility.Collapsed;
        CategoryGallery.Visibility = Visibility.Visible;
        QualityControls.Visibility = Visibility.Collapsed;
        UpdatePlaybackControls();
    }

    private void ShowLiveBrowser(bool showFilters)
    {
        CategoryGallery.Visibility = Visibility.Collapsed;
        LiveBrowser.Visibility = Visibility.Visible;
        CatalogFilters.Visibility = showFilters ? Visibility.Visible : Visibility.Collapsed;
        WeatherFilterControls.Visibility = _browsedPlaylist is null ? Visibility.Visible : Visibility.Collapsed;
        StartPlaylistButton.Visibility = showFilters && _browsedPlaylist is not null ? Visibility.Visible : Visibility.Collapsed;
        BackToCategoriesButton.Visibility = CatalogFilters.Visibility;
        QualityControls.Visibility = Visibility.Visible;
        UpdatePlaybackControls();
    }

    private void GalleryRow_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        GalleryScroll.ScrollToVerticalOffset(GalleryScroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void PreviousLives_Click(object sender, RoutedEventArgs e) => MoveLives(sender, -1);
    private void NextLives_Click(object sender, RoutedEventArgs e) => MoveLives(sender, 1);

    private static void MoveLives(object sender, int direction)
    {
        if (sender is System.Windows.Controls.Button { Tag: ScrollViewer row })
            row.ScrollToHorizontalOffset(row.HorizontalOffset + direction * Math.Max(210, Math.Floor(row.ViewportWidth / 210) * 210));
    }

    private void RowViewer_Loaded(object sender, RoutedEventArgs e) => UpdateRowArrows((ScrollViewer)sender);
    private void RowViewer_Changed(object sender, ScrollChangedEventArgs e) => UpdateRowArrows((ScrollViewer)sender);

    private static void UpdateRowArrows(ScrollViewer row)
    {
        if (row.Tag is not StackPanel arrows)
            return;
        arrows.Visibility = row.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
        arrows.Children[0].IsEnabled = row.HorizontalOffset > 1;
        arrows.Children[1].IsEnabled = row.HorizontalOffset < row.ScrollableWidth - 1;
    }

    private void GalleryLive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: CatalogItem item } anchor)
            return;
        LivePopover.PlacementTarget = anchor;
        LivePopover.DataContext = item;
        UpdatePopoverWeather(item);
        LivePopover.IsOpen = true;
        CloseLiveDetails.Focus();
    }

    private void UpdatePopoverWeather(CatalogItem item)
    {
        string? localTime = LocalTimeFor(item);
        string weather = WeatherFor(item)?.Label ?? (_weatherAttempted ? "Clima indisponível" : "Buscando o clima…");
        PopoverWeather.Text = localTime is null ? weather : $"{localTime}\n{weather}";
    }

    private void CloseLiveDetails_Click(object sender, RoutedEventArgs e) => LivePopover.IsOpen = false;

    private void LivePopover_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            LivePopover.IsOpen = false;
            e.Handled = true;
        }
    }

    private void LivePopover_Closed(object sender, EventArgs e)
    {
        LivePopover.DataContext = null;
        LivePopover.PlacementTarget = null;
    }

    private void ApplyPopover_Click(object sender, RoutedEventArgs e)
    {
        if (LivePopover.DataContext is CatalogItem item)
        {
            LivePopover.IsOpen = false;
            ApplySelectedWallpaper(item);
        }
    }
    private void CategoryTile_Click(object sender, RoutedEventArgs e)
    {
        var tile = (sender as System.Windows.Controls.Button)?.DataContext as CategoryTile;
        if (tile?.Playlist is { } playlist)
        {
            BrowsePlaylist(playlist);
            return;
        }

        bool leavingPlaylist = _browsedPlaylist is not null;
        _browsedPlaylist = null;
        string category = tile?.Name ?? "Todas";
        if (leavingPlaylist || !string.Equals(CategoryCombo.SelectedItem as string, category, StringComparison.Ordinal))
        {
            SearchBox.Clear();
            WeatherCombo.SelectedIndex = 0;
            CategoryCombo.SelectedItem = category;
        }

        ShowLiveBrowser(showFilters: true);
        RefreshCatalog();
        CatalogList.Focus();
    }

    private void BrowsePlaylist(WeatherPlaylist playlist)
    {
        _browsedPlaylist = playlist;
        SearchBox.Clear();
        CategoryCombo.SelectedIndex = 0;
        WeatherCombo.SelectedIndex = 0;
        ShowLiveBrowser(showFilters: true);
        RefreshCatalog();
        StartPlaylistButton.Focus();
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

    private void LoadFavorites()
    {
        try
        {
            _favorites.UnionWith(ReadFavorites());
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

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        StopWallpaper();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _clock.Stop();
        _weatherLifetime.Cancel();
        _weatherClient.Dispose();
        _weatherLifetime.Dispose();
        base.OnClosed(e);
    }
}
