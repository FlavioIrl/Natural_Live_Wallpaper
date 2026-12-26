using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using UserControl = System.Windows.Controls.UserControl;

namespace NaturalLifeWallpaper;

public partial class CatalogoView : UserControl
{
    private bool _atualizandoFiltros;

    internal event EventHandler? FiltrosAlterados;
    internal event EventHandler? RolagemVerticalAlterada;

    public CatalogoView() => InitializeComponent();

    internal bool ExibePlaylistsDeClima => ModoPlaylistsDeClima.IsChecked == true;
    internal string Busca => CampoDeBusca.Text.Trim();
    internal string? CategoriaSelecionada => FiltroDeCategoria.SelectedIndex > 0
        ? FiltroDeCategoria.SelectedItem as string : null;
    internal int IndiceDoFiltroDeClima => FiltroDeClima.SelectedIndex;
    internal System.Windows.Media.Brush? FundoDoCenario => CenarioDoCatalogo.Background;

    internal void DefinirCategorias(IEnumerable<string> categorias)
    {
        var selecao = FiltroDeCategoria.SelectedItem;
        _atualizandoFiltros = true;
        try
        {
            FiltroDeCategoria.ItemsSource = categorias;
            FiltroDeCategoria.SelectedItem = selecao;
            if (FiltroDeCategoria.SelectedIndex < 0) FiltroDeCategoria.SelectedIndex = 0;
        }
        finally { _atualizandoFiltros = false; }
    }

    internal void DefinirCenario(ImageSource cenario)
    {
        CenarioDoCatalogo.Background = new ImageBrush(cenario)
        {
            Viewbox = new Rect(0, .32, 1, .50),
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Stretch = Stretch.UniformToFill
        };
    }

    internal void ExibirResultados(IEnumerable linhas, string contagem, string mensagemSemResultados, bool semResultados)
    {
        bool playlistsDeClima = ExibePlaylistsDeClima;
        PainelDeFiltros.Visibility = playlistsDeClima ? Visibility.Collapsed : Visibility.Visible;
        RotuloDaBusca.Text = playlistsDeClima ? "Buscar playlist, câmera ou cidade" : "Buscar câmera, cidade ou vídeo";
        BotaoLimparFiltros.IsEnabled = Busca.Length > 0 ||
            !playlistsDeClima && (CategoriaSelecionada is not null || IndiceDoFiltroDeClima > 0);
        LinhasDoCatalogo.ItemsSource = linhas;
        ContagemDeResultados.Text = contagem;
        MensagemSemResultados.Text = mensagemSemResultados;
        MensagemSemResultados.Visibility = semResultados ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool EhSobreposicaoDoCartao(DependencyObject elemento) => ReferenceEquals(elemento, SobreposicaoDoCartao);
    internal void ExibirCartaoSobreposto(LiveTile cartao) => cartao.ShowOverlay(SobreposicaoDoCartao);
    internal void RolarLinhas(double deslocamento) => RolagemDoCatalogo.ScrollToVerticalOffset(RolagemDoCatalogo.VerticalOffset + deslocamento);

    private void AoAlterarFiltro(object origem, SelectionChangedEventArgs evento) => AplicarFiltros();
    private void AoAlterarModoDoCatalogo(object origem, RoutedEventArgs evento) => AplicarFiltros();
    private void AoAlterarBusca(object origem, TextChangedEventArgs evento) => AplicarFiltros();

    private void AplicarFiltros()
    {
        if (_atualizandoFiltros) return;
        FiltrosAlterados?.Invoke(this, EventArgs.Empty);
        RolagemDoCatalogo?.ScrollToTop();
    }

    private void AoClicarEmLimparFiltros(object origem, RoutedEventArgs evento)
    {
        _atualizandoFiltros = true;
        try
        {
            CampoDeBusca.Clear();
            if (!ExibePlaylistsDeClima)
            {
                FiltroDeCategoria.SelectedIndex = 0;
                FiltroDeClima.SelectedIndex = 0;
            }
        }
        finally { _atualizandoFiltros = false; }
        AplicarFiltros();
        CampoDeBusca.Focus();
    }

    private void AoRolarCatalogo(object origem, ScrollChangedEventArgs evento)
    {
        if (origem is not ScrollViewer rolagem || evento.OriginalSource != rolagem || BordaSuperiorDoCatalogo is null)
            return;

        if (evento.VerticalChange != 0) RolagemVerticalAlterada?.Invoke(this, EventArgs.Empty);
        BordaSuperiorDoCatalogo.Opacity = Math.Clamp(rolagem.VerticalOffset / 24, 0, 1);
    }
}
