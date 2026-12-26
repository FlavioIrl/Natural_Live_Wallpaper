using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private readonly HashSet<FrameworkElement> _cartoesComCapa = [];
    private readonly HashSet<CatalogItem> _livesSemCapa = [];
    private readonly HashSet<CatalogItem> _livesComCapaCarregada = [];
    private readonly HashSet<CatalogItem> _livesBaixandoCapa = [];
    private readonly Dictionary<CatalogItem, DateTimeOffset> _proximaTentativaDeCapa = [];
    private HashSet<CatalogItem> _livesComCapaVisivel = [];
    private DispatcherOperation? _atualizacaoDeCapas;

    private void InicializarCarregamentoDeCapas()
    {
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(AoRolarAreaDasCapas), handledEventsToo: true);
        SizeChanged += (_, _) => AgendarAtualizacaoDeCapas();
        IsVisibleChanged += (_, _) => AgendarAtualizacaoDeCapas();
    }

    private void AoRolarAreaDasCapas(object origem, ScrollChangedEventArgs evento) => AgendarAtualizacaoDeCapas();

    private void AoCarregarCapa(object origem, RoutedEventArgs evento)
    {
        if (origem is FrameworkElement cartao) _cartoesComCapa.Add(cartao);
        AgendarAtualizacaoDeCapas();
    }

    private void AoDescarregarCapa(object origem, RoutedEventArgs evento)
    {
        if (origem is FrameworkElement cartao) _cartoesComCapa.Remove(cartao);
        AgendarAtualizacaoDeCapas();
    }

    private void AgendarAtualizacaoDeCapas()
    {
        if (_saidaSolicitada || _atualizacaoDeCapas?.Status == DispatcherOperationStatus.Pending) return;
        _atualizacaoDeCapas = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AtualizarCapasVisiveis));
    }

    private void AtualizarCapasVisiveis()
    {
        if (_saidaSolicitada) return;
        var livesQuePrecisamDeCapa = new HashSet<CatalogItem>();
        foreach (var cartao in _cartoesComCapa)
        {
            if (cartao.DataContext is CatalogItem live && CartaoEstaNaAreaVisivel(cartao))
                livesQuePrecisamDeCapa.Add(live);
        }

        var selecionada = Inicio.CapaVisivel ? LiveDosDetalhes : null;
        if (selecionada is not null) livesQuePrecisamDeCapa.Add(selecionada);
        _livesComCapaVisivel = livesQuePrecisamDeCapa;

        // Uma live pode aparecer em várias linhas. Mantém a imagem enquanto algum cartão precisar dela.
        foreach (var live in _livesComCapaCarregada.Where(live => !livesQuePrecisamDeCapa.Contains(live)).ToArray())
        {
            live.CoverSource = null;
            _livesComCapaCarregada.Remove(live);
        }

        foreach (var live in livesQuePrecisamDeCapa)
        {
            if (_livesComCapaCarregada.Contains(live) || _livesSemCapa.Contains(live) || _livesBaixandoCapa.Contains(live)
                || _proximaTentativaDeCapa.GetValueOrDefault(live) > DateTimeOffset.UtcNow) continue;
            live.CoverSource = CoverImage.Load(live.Cover, CoverImage.LiveCoverWidth);
            if (live.CoverSource is not null) _livesComCapaCarregada.Add(live);
            else if (FonteDoCatalogo.ObterEnderecoDaCapa(live.Cover) is { } endereco) _ = BaixarCapaAsync(live, endereco);
            else _livesSemCapa.Add(live);
        }

        Inicio.ExibirCapa(selecionada?.CoverSource, selecionada is null ? null : Catalogo.FundoDoCenario);
    }

    private async Task BaixarCapaAsync(CatalogItem live, Uri endereco)
    {
        _livesBaixandoCapa.Add(live);
        var cancelamento = _cancelamentoDoClima.Token;
        try
        {
            byte[] bytes = await _clienteDoCatalogo.GetByteArrayAsync(endereco, cancelamento);
            if (cancelamento.IsCancellationRequested || !_livesComCapaVisivel.Contains(live)) return;
            using var fluxo = new MemoryStream(bytes, writable: false);
            live.CoverSource = CoverImage.Decode(fluxo, CoverImage.LiveCoverWidth);
            _proximaTentativaDeCapa.Remove(live);
            _livesComCapaCarregada.Add(live);
            AgendarAtualizacaoDeCapas();
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested) { }
        catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException or IOException
            or NotSupportedException or FormatException or ArgumentException)
        {
            _proximaTentativaDeCapa[live] = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally { _livesBaixandoCapa.Remove(live); }
    }

    private bool CartaoEstaNaAreaVisivel(FrameworkElement cartao)
    {
        if (!cartao.IsVisible || cartao.ActualWidth <= 0 || cartao.ActualHeight <= 0) return false;

        var areaVisivel = cartao.TransformToAncestor(this).TransformBounds(new Rect(cartao.RenderSize));
        areaVisivel.Intersect(new Rect(RenderSize));
        // As linhas do catálogo rolam horizontalmente dentro de uma área de rolagem vertical.
        for (DependencyObject? elementoPai = VisualTreeHelper.GetParent(cartao); elementoPai is not null && elementoPai != this;
             elementoPai = VisualTreeHelper.GetParent(elementoPai))
        {
            if (elementoPai is ScrollContentPresenter areaDeRolagem)
                areaVisivel.Intersect(areaDeRolagem.TransformToAncestor(this).TransformBounds(new Rect(areaDeRolagem.RenderSize)));
            if (areaVisivel.IsEmpty || areaVisivel.Width <= 0 || areaVisivel.Height <= 0) return false;
        }

        return !areaVisivel.IsEmpty && areaVisivel.Width > 0 && areaVisivel.Height > 0;
    }
}
