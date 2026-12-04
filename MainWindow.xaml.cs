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
    private const int CategoryPageSize = 8;
    private readonly List<CatalogItem> _items = [];
    private CategoryTile[] _categoryTiles = [];
    private int _categoryPage;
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

    private sealed record CategoryTile(string Name, ImageSource? Cover, int Count)
    {
        public string CountLabel => Count == 1 ? "1 live" : $"{Count} lives";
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
                .Select(group => new CategoryTile(group.Key,
                    group.Select(item => item.CoverSource).FirstOrDefault(cover => cover is not null),
                    group.Count()))
                .ToArray();
            CategoryCombo.ItemsSource = _categoryTiles.Select(tile => tile.Name).Prepend("Todas").ToArray();
            CategoryCombo.SelectedIndex = 0;
            ShowCategoryPage();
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
        CatalogHeading.Text = favoritesOnly ? "Suas lives favoritas" : category is null or "Todas" ? "Todas as lives" : category;

        _filteredItems = favoritesOnly
            ? _items.Where(item => _favorites.Contains(item.Id)).ToArray()
            : _items.Where(item =>
            (category is null or "Todas" || string.Equals(item.Category, category, StringComparison.OrdinalIgnoreCase))
            && MatchesWeather(item)
            && CultureInfo.CurrentCulture.CompareInfo.IndexOf(
                $"{item.Name} {item.Category} {item.Region}", query,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToArray();

        int previousIndex = previous is null ? -1 : Array.IndexOf(_filteredItems, previous);
        _catalogPage = previousIndex < 0 ? 0 : previousIndex / CatalogPageSize;
        ShowCatalogPage(previous);
        EmptyCatalog.Visibility = !favoritesOnly && _filteredItems.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyCatalog.Text = WeatherCombo.SelectedIndex switch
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
        2 => WeatherFor(item)?.IsSnowy == true,
        3 => WeatherFor(item)?.IsDay == true,
        4 => WeatherFor(item)?.IsDay == false,
        _ => true
    };

    private bool HasConditionData(CatalogItem item) => WeatherCombo.SelectedIndex is 3 or 4
        ? WeatherFor(item)?.IsDay is not null
        : WeatherFor(item) is not null;

    private async void Clock_Tick(object? sender, EventArgs e)
    {
        UpdateLocationInfo();
        VideoResolutionText.Text = _wallpaper?.GetVideoResolution() ?? "";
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
        _nextWeatherRefresh = DateTimeOffset.UtcNow.AddMinutes(5);
        if (CatalogFilters.IsVisible && WeatherCombo.SelectedIndex > 0)
            RefreshCatalog();
        else
            UpdateLocationInfo();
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

        try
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

            StopButton.IsEnabled = true;
            _wallpaperItem = item;
            ApplyImageAdjustments();
            StatusText.Text = $"{item.Name} aplicada";
            UpdateLocationInfo();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Não foi possível iniciar o wallpaper";
            System.Windows.MessageBox.Show(this, ex.Message, "Erro no wallpaper",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopWallpaper();

    private void StopWallpaper()
    {
        _wallpaper?.Close();
        _wallpaper = null;
        _wallpaperItem = null;
        VideoResolutionText.Text = "";
        StopButton.IsEnabled = false;
        if (CategoryGallery.IsVisible)
            StopButton.Visibility = Visibility.Collapsed;
        StatusText.Text = "Wallpaper parado";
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
        StopButton.Visibility = _wallpaper is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowLiveBrowser(bool showFilters)
    {
        CategoryGallery.Visibility = Visibility.Collapsed;
        LiveBrowser.Visibility = Visibility.Visible;
        CatalogFilters.Visibility = showFilters ? Visibility.Visible : Visibility.Collapsed;
        BackToCategoriesButton.Visibility = CatalogFilters.Visibility;
        QualityControls.Visibility = Visibility.Visible;
        StopButton.Visibility = Visibility.Visible;
    }

    private void CategoryTile_Click(object sender, RoutedEventArgs e)
    {
        string category = (sender as System.Windows.Controls.Button)?.DataContext is CategoryTile tile ? tile.Name : "Todas";
        if (!string.Equals(CategoryCombo.SelectedItem as string, category, StringComparison.Ordinal))
        {
            SearchBox.Clear();
            WeatherCombo.SelectedIndex = 0;
            CategoryCombo.SelectedItem = category;
        }

        ShowLiveBrowser(showFilters: true);
        RefreshCatalog();
        CatalogList.Focus();
    }

    private void ShowCategoryPage()
    {
        CategoryTiles.ItemsSource = _categoryTiles.Skip(_categoryPage * CategoryPageSize).Take(CategoryPageSize).ToArray();
        CategoryPaging.Visibility = _categoryTiles.Length > CategoryPageSize ? Visibility.Visible : Visibility.Collapsed;
        PreviousCategoryPage.IsEnabled = _categoryPage > 0;
        NextCategoryPage.IsEnabled = (_categoryPage + 1) * CategoryPageSize < _categoryTiles.Length;
        EmptyCategoryGallery.Visibility = _categoryTiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PreviousCategoryPage_Click(object sender, RoutedEventArgs e)
    {
        _categoryPage--;
        ShowCategoryPage();
    }

    private void NextCategoryPage_Click(object sender, RoutedEventArgs e)
    {
        _categoryPage++;
        ShowCategoryPage();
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
