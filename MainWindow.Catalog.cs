using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private static readonly TimeSpan CatalogRefreshInterval = TimeSpan.FromMinutes(5);
    private readonly HttpClient _catalogClient = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private DateTimeOffset _nextCatalogRefresh;
    private EntityTagHeaderValue? _catalogETag;
    private int _catalogRevision;
    private string CatalogCachePath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "catalog-cache.json");

    private void LoadCatalog()
    {
        CatalogItem[]? items = null;
        if (File.Exists(CatalogCachePath))
        {
            try { items = CatalogSource.ReadLocal(CatalogCachePath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                Trace.TraceWarning("Catálogo em cache inválido: {0}", error.Message);
            }
        }

        try
        {
            ApplyCatalog(items ?? CatalogSource.ReadLocal(Path.Combine(AppContext.BaseDirectory, "catalog.json")));
            StatusText.Text = $"{_items.Count} live(s) no catálogo";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            StatusText.Text = "Não foi possível carregar o catálogo local.";
            Trace.TraceWarning("Catálogo local: {0}", error.Message);
        }

        var scenery = CoverImage.Load("Assets/aurora-catalogo.jpg");
        if (scenery is not null)
            CatalogScenery.Background = new ImageBrush(scenery)
            {
                Viewbox = new Rect(0, .32, 1, .50),
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Stretch = Stretch.UniformToFill
            };

        var forest = CoverImage.Load("Assets/floresta-neblina.jpg");
        if (forest is not null)
            SidebarScenery.Background = new ImageBrush(forest) { Stretch = Stretch.UniformToFill, Opacity = .72 };
    }

    private async Task RefreshOnlineCatalogAsync()
    {
        _nextCatalogRefresh = DateTimeOffset.MaxValue;
        var token = _weatherLifetime.Token;
        try
        {
            var result = await CatalogSource.FetchAsync(_catalogClient, _catalogETag, token);
            if (!token.IsCancellationRequested) QueueCoverRefresh();
            if (result is not { } update || token.IsCancellationRequested) return;
            ApplyCatalog(update.Items);
            _catalogETag = update.ETag;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CatalogCachePath)!);
                string pending = CatalogCachePath + ".tmp";
                await File.WriteAllBytesAsync(pending, update.Content, token);
                token.ThrowIfCancellationRequested();
                File.Move(pending, CatalogCachePath, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _catalogETag = null;
                Trace.TraceWarning("Não foi possível guardar o catálogo em cache: {0}", error.Message);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidDataException)
        {
            Trace.TraceWarning("Não foi possível consultar o catálogo online: {0}", error.Message);
        }
        finally { _nextCatalogRefresh = DateTimeOffset.UtcNow + CatalogRefreshInterval; }
    }

    private void ApplyCatalog(CatalogItem[] incoming)
    {
        var previous = _items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var current = incoming.Select(item =>
        {
            return previous.TryGetValue(item.Id, out var old) &&
                JsonSerializer.Serialize(old) == JsonSerializer.Serialize(item) ? old : item;
        }).ToArray();
        if (_catalogRevision != 0 && _items.SequenceEqual(current)) return;

        _items.Clear();
        _items.AddRange(current);
        _missingCovers.IntersectWith(current);
        foreach (var old in _coverRetryAfter.Keys.Where(item => !current.Contains(item)).ToArray())
            _coverRetryAfter.Remove(old);
        _catalogRevision++;
        _nextFullCheck = _nextWeatherRefresh = DateTimeOffset.MinValue;
        if (_nextStatusCheck != DateTimeOffset.MaxValue) _nextStatusCheck = DateTimeOffset.MinValue;
        var byId = current.ToDictionary(item => item.Id, StringComparer.Ordinal);
        if (_playlistPreviewItem is { } preview)
            _playlistPreviewItem = byId.GetValueOrDefault(preview.Id);
        if (_lastConfirmedWallpaper is { } confirmed)
            _lastConfirmedWallpaper = byId.TryGetValue(confirmed.Item.Id, out var item)
                ? confirmed with { Item = item } : null;

        var categoryTiles = current.GroupBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Create(Portuguese, ignoreCase: true))
            .Select(group => new CategoryTile(group.Key))
            .Append(new CategoryTile(OfflineCategory)).ToArray();
        CategoryTile[] playlists = current.Length == 0 ? [] :
        [
            new(PlaylistName(WeatherPlaylist.Snow), WeatherPlaylist.Snow),
            new(PlaylistName(WeatherPlaylist.RainOrClouds), WeatherPlaylist.RainOrClouds)
        ];
        _galleryEntries = playlists.Concat(categoryTiles).ToArray();
        _clearingGalleryFilters = true;
        try
        {
            var category = CategoryCombo.SelectedItem as string;
            CategoryCombo.ItemsSource = categoryTiles.Select(tile => tile.Name)
                .Prepend(FourKCategory).Prepend("Todas as categorias").ToArray();
            CategoryCombo.SelectedItem = category;
            if (CategoryCombo.SelectedIndex < 0) CategoryCombo.SelectedIndex = 0;
            RefreshHomeCategoryOptions();
        }
        finally { _clearingGalleryFilters = false; }
        RefreshGallery();
        RefreshCatalog();
    }
}
