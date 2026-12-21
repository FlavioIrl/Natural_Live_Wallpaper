using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private readonly HashSet<FrameworkElement> _coverCards = [];
    private readonly HashSet<CatalogItem> _missingCovers = [];
    private readonly HashSet<CatalogItem> _loadedCovers = [];
    private readonly HashSet<CatalogItem> _loadingOnlineCovers = [];
    private readonly Dictionary<CatalogItem, DateTimeOffset> _coverRetryAfter = [];
    private HashSet<CatalogItem> _visibleCoverItems = [];
    private DispatcherOperation? _coverRefresh;

    private void InitializeCoverLoading()
    {
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(CoverViewport_Scrolled), handledEventsToo: true);
        SizeChanged += (_, _) => QueueCoverRefresh();
        IsVisibleChanged += (_, _) => QueueCoverRefresh();
    }

    private void CoverViewport_Scrolled(object sender, ScrollChangedEventArgs e) => QueueCoverRefresh();

    private void CoverCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement card) _coverCards.Add(card);
        QueueCoverRefresh();
    }

    private void CoverCard_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement card) _coverCards.Remove(card);
        QueueCoverRefresh();
    }

    private void QueueCoverRefresh()
    {
        if (_exitRequested || _coverRefresh?.Status == DispatcherOperationStatus.Pending) return;
        _coverRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshVisibleCovers));
    }

    private void RefreshVisibleCovers()
    {
        if (_exitRequested) return;
        var needed = new HashSet<CatalogItem>();
        foreach (var card in _coverCards)
        {
            if (card.DataContext is CatalogItem item && CardIsInViewport(card))
                needed.Add(item);
        }

        var selected = HeroPhoto.IsVisible ? DetailsItem : null;
        if (selected is not null) needed.Add(selected);
        _visibleCoverItems = needed;

        // A live can appear in several rows. Retain one image while any of its cards needs it.
        foreach (var item in _loadedCovers.Where(item => !needed.Contains(item)).ToArray())
        {
            item.CoverSource = null;
            _loadedCovers.Remove(item);
        }

        foreach (var item in needed)
        {
            if (_loadedCovers.Contains(item) || _missingCovers.Contains(item) || _loadingOnlineCovers.Contains(item)
                || _coverRetryAfter.GetValueOrDefault(item) > DateTimeOffset.UtcNow) continue;
            item.CoverSource = CoverImage.Load(item.Cover, CoverImage.LiveCoverWidth);
            if (item.CoverSource is not null) _loadedCovers.Add(item);
            else if (CatalogSource.CoverUri(item.Cover) is { } url) _ = LoadOnlineCoverAsync(item, url);
            else _missingCovers.Add(item);
        }

        var preview = selected?.CoverSource;
        if (preview is null)
            HeroPhoto.Background = selected is null ? null : CatalogScenery.Background;
        else if (HeroPhoto.Background is not ImageBrush brush || !ReferenceEquals(brush.ImageSource, preview))
            HeroPhoto.Background = new ImageBrush(preview) { Stretch = Stretch.UniformToFill };
    }

    private async Task LoadOnlineCoverAsync(CatalogItem item, Uri url)
    {
        _loadingOnlineCovers.Add(item);
        var token = _weatherLifetime.Token;
        try
        {
            byte[] bytes = await _catalogClient.GetByteArrayAsync(url, token);
            if (token.IsCancellationRequested || !_visibleCoverItems.Contains(item)) return;
            using var stream = new MemoryStream(bytes, writable: false);
            item.CoverSource = CoverImage.Decode(stream, CoverImage.LiveCoverWidth);
            _coverRetryAfter.Remove(item);
            _loadedCovers.Add(item);
            QueueCoverRefresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or NotSupportedException or FormatException or ArgumentException)
        {
            _coverRetryAfter[item] = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally { _loadingOnlineCovers.Remove(item); }
    }

    private bool CardIsInViewport(FrameworkElement card)
    {
        if (!card.IsVisible || card.ActualWidth <= 0 || card.ActualHeight <= 0) return false;

        var visible = card.TransformToAncestor(this).TransformBounds(new Rect(card.RenderSize));
        visible.Intersect(new Rect(RenderSize));
        // Catalog rows scroll sideways inside a separate vertical scroll area.
        for (DependencyObject? parent = VisualTreeHelper.GetParent(card); parent is not null && parent != this;
             parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollContentPresenter viewport)
                visible.Intersect(viewport.TransformToAncestor(this).TransformBounds(new Rect(viewport.RenderSize)));
            if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0) return false;
        }

        return !visible.IsEmpty && visible.Width > 0 && visible.Height > 0;
    }
}
