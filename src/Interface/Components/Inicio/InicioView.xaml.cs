using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using UserControl = System.Windows.Controls.UserControl;

namespace NaturalLifeWallpaper;

public partial class InicioView : UserControl
{
    private bool _atualizandoLives;
    internal event EventHandler? SelecaoAlterada;
    internal event EventHandler? FiltrosAlterados;
    internal event RoutedEventHandler? FavoritoSolicitado, SalvamentoSolicitado, AplicacaoSolicitada, QualidadeSolicitada;
    internal event RoutedEventHandler? MenuDePlaylistSolicitado, CatalogoSolicitado, CapaCarregada, CapaDescarregada;
    internal event EventHandler? LiveAnteriorSolicitada, ProximaLiveSolicitada, TrocaManualSolicitada;
    internal event Action<int, bool>? DuracaoSolicitada;

    public InicioView() => InitializeComponent();

    internal CatalogItem? LiveSelecionada => ListaDeLivesSalvas.SelectedItem as CatalogItem;
    internal bool SomentePlaylists => FiltroDePlaylists.IsChecked == true;
    internal bool SomenteFavoritas => FiltroDeFavoritas.IsChecked == true;
    internal string? CategoriaSelecionada => FiltroDeCategoria.SelectedIndex > 0
        ? FiltroDeCategoria.SelectedItem as string : null;
    internal bool TemFiltros => CategoriaSelecionada is not null || SomenteFavoritas;
    internal bool CapaVisivel => FotoDaLive.IsVisible;

    internal void DefinirCategorias(IEnumerable<string> categorias)
    {
        var selecao = FiltroDeCategoria.SelectedItem;
        FiltroDeCategoria.ItemsSource = categorias;
        FiltroDeCategoria.SelectedItem = selecao;
        if (FiltroDeCategoria.SelectedIndex < 0) FiltroDeCategoria.SelectedIndex = 0;
    }

    internal void ExibirLivesSalvas(CatalogItem[] lives)
    {
        var idAnterior = LiveSelecionada?.Id;
        _atualizandoLives = true;
        try
        {
            ListaDeLivesSalvas.ItemsSource = lives;
            ListaDeLivesSalvas.SelectedItem = lives.FirstOrDefault(live => live.Id == idAnterior) ?? lives.FirstOrDefault();
        }
        finally { _atualizandoLives = false; }

        ListaDeLivesSalvas.Visibility = SomentePlaylists ? Visibility.Collapsed : Visibility.Visible;
        RolagemDasPlaylists.Visibility = SomentePlaylists ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRowSpan(RolagemDasPlaylists, SomentePlaylists ? 2 : 1);
        PainelSemLivesSalvas.Visibility = !SomentePlaylists && lives.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        TituloSemLives.Text = TemFiltros ? "Nenhuma live corresponde aos filtros" : "Nenhuma live salva ainda";
        OrientacaoSemLives.Text = TemFiltros ? "Altere os filtros para ver mais lives." :
            "Abra o catálogo e use Salvar nas lives que quiser guardar.";
    }

    internal void ExibirLinhasDePlaylists(IEnumerable linhas) => LinhasDePlaylists.ItemsSource = linhas;
    internal bool ContemCartaoDePlaylist(LiveTile cartao) => cartao.IsDescendantOf(LinhasDePlaylists);
    internal bool EhRolagemDasPlaylists(DependencyObject elemento) => ReferenceEquals(elemento, RolagemDasPlaylists);
    internal void RolarPlaylists(double deslocamento) =>
        RolagemDasPlaylists.ScrollToVerticalOffset(RolagemDasPlaylists.VerticalOffset + deslocamento);

    internal void ExibirSelecao(CatalogItem? live, bool estaSalva, bool ehFavorita)
    {
        ColunaDeDetalhes.Width = new GridLength(live is null ? 0 : 285);
        PainelDeDetalhes.Visibility = live is null ? Visibility.Collapsed : Visibility.Visible;
        TituloDaLive.Text = live?.Name ?? "";
        InformacoesDaLive.Text = live?.DisplayMeta ?? "";
        SeloDeTransmissao.DataContext = live;
        BotaoSalvarEmPlaylist.IsEnabled = live is { IsVideo: false };
        BotaoSalvarLive.IsEnabled = live is not null;
        BotaoSalvarLive.Content = estaSalva ? "\uE74D" : "\uE74E";
        BotaoSalvarLive.ToolTip = estaSalva ? "Remover das salvas" : "Salvar live";
        AutomationProperties.SetName(BotaoSalvarLive, (string)BotaoSalvarLive.ToolTip);
        BotaoFavoritar.ToolTip = ehFavorita ? "Desmarcar favorita" : "Marcar como favorita";
        AutomationProperties.SetName(BotaoFavoritar, (string)BotaoFavoritar.ToolTip);
        BotaoFavoritar.Content = ehFavorita ? "★" : "☆";
    }

    internal void ExibirCapa(ImageSource? imagem, System.Windows.Media.Brush? fundoPadrao)
    {
        if (imagem is null)
            FotoDaLive.Background = fundoPadrao;
        else if (FotoDaLive.Background is not ImageBrush pincel || !ReferenceEquals(pincel.ImageSource, imagem))
            FotoDaLive.Background = new ImageBrush(imagem) { Stretch = Stretch.UniformToFill };
    }

    internal void DefinirTextoDeAplicacao(string texto) => TextoAplicarWallpaper.Text = texto;
    internal void RecolherEditorDeDuracao() => BotaoDefinirDuracao.IsChecked = false;
    internal void ExibirMensagemDaDuracao(string mensagem) => MensagemDaDuracao.Text = mensagem;

    internal void DefinirDuracao(int? valor, bool emHoras)
    {
        CampoDeDuracao.Text = valor?.ToString() ?? "";
        UnidadeDeDuracao.SelectedIndex = emHoras ? 1 : 0;
        ExibirMensagemDaDuracao("");
    }

    internal void ExibirReproducaoDaPlaylist(bool visivel, string nome = "", string live = "", string contagem = "",
        bool podeNavegar = false)
    {
        PainelDeReproducaoDaPlaylist.Visibility = visivel ? Visibility.Visible : Visibility.Collapsed;
        NomeDaPlaylistEmReproducao.Text = nome;
        LiveAtualDaPlaylist.Text = live;
        ContagemRegressivaDaPlaylist.Text = contagem;
        BotaoLiveAnterior.IsEnabled = BotaoProximaLive.IsEnabled = podeNavegar;
    }

    private void AoSelecionarLiveSalva(object origem, SelectionChangedEventArgs evento)
    {
        if (!_atualizandoLives) SelecaoAlterada?.Invoke(this, EventArgs.Empty);
    }

    private void AoAlterarFiltros(object origem, RoutedEventArgs evento) => FiltrosAlterados?.Invoke(this, EventArgs.Empty);
    private void AoAlterarFiltroDePlaylists(object origem, RoutedEventArgs evento) => AoAlterarFiltros(origem, evento);
    private void AoClicarEmFavoritar(object origem, RoutedEventArgs evento) => FavoritoSolicitado?.Invoke(origem, evento);
    private void AoClicarEmSalvarLive(object origem, RoutedEventArgs evento) => SalvamentoSolicitado?.Invoke(origem, evento);
    private void AoClicarEmAplicarWallpaper(object origem, RoutedEventArgs evento) => AplicacaoSolicitada?.Invoke(origem, evento);
    private void AoClicarEmQualidade(object origem, RoutedEventArgs evento) => QualidadeSolicitada?.Invoke(origem, evento);
    private void AoClicarEmSalvarEmPlaylist(object origem, RoutedEventArgs evento) => MenuDePlaylistSolicitado?.Invoke(origem, evento);
    private void AoClicarEmAbrirCatalogo(object origem, RoutedEventArgs evento) => CatalogoSolicitado?.Invoke(origem, evento);
    private void AoCarregarCapa(object origem, RoutedEventArgs evento) => CapaCarregada?.Invoke(origem, evento);
    private void AoDescarregarCapa(object origem, RoutedEventArgs evento) => CapaDescarregada?.Invoke(origem, evento);
    private void AoClicarEmLiveAnterior(object origem, RoutedEventArgs evento) => LiveAnteriorSolicitada?.Invoke(this, EventArgs.Empty);
    private void AoClicarEmProximaLive(object origem, RoutedEventArgs evento) => ProximaLiveSolicitada?.Invoke(this, EventArgs.Empty);
    private void AoClicarEmTrocaManual(object origem, RoutedEventArgs evento) => TrocaManualSolicitada?.Invoke(this, EventArgs.Empty);

    private void AoClicarEmSalvarDuracao(object origem, RoutedEventArgs evento)
    {
        if (!int.TryParse(CampoDeDuracao.Text, out int valor) || valor is < 1 or > 9999)
        {
            ExibirMensagemDaDuracao("Informe um número inteiro entre 1 e 9999.");
            CampoDeDuracao.Focus();
            return;
        }
        DuracaoSolicitada?.Invoke(valor, UnidadeDeDuracao.SelectedIndex == 1);
    }

    private void AoAlterarEditorDeDuracao(object origem, RoutedEventArgs evento)
    {
        if (AreaDaDuracao is not { } painel) return;

        bool abrindo = BotaoDefinirDuracao.IsChecked == true;
        double alturaInicial = painel.ActualHeight;
        double opacidadeInicial = painel.Opacity;
        painel.IsEnabled = abrindo;

        void ConcluirTransicao()
        {
            painel.BeginAnimation(HeightProperty, null);
            painel.BeginAnimation(OpacityProperty, null);
            painel.Height = abrindo ? double.NaN : 0;
            painel.Opacity = abrindo ? 1 : 0;
            painel.Visibility = abrindo ? Visibility.Visible : Visibility.Collapsed;
        }

        double largura = BotaoDefinirDuracao.ActualWidth;
        if (!SystemParameters.ClientAreaAnimation || largura <= 0 || !PainelDeReproducaoDaPlaylist.IsVisible)
        {
            ConcluirTransicao();
            return;
        }

        painel.Visibility = Visibility.Visible;
        FormularioDeDuracao.Measure(new System.Windows.Size(largura, double.PositiveInfinity));
        double alturaFinal = abrindo ? FormularioDeDuracao.DesiredSize.Height : 0;
        var duracao = TimeSpan.FromMilliseconds(abrindo ? 220 : 180);
        var animacaoDeAltura = new DoubleAnimation(alturaInicial, alturaFinal, duracao)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animacaoDeAltura.Completed += (_, _) =>
        {
            if ((BotaoDefinirDuracao.IsChecked == true) == abrindo) ConcluirTransicao();
        };
        painel.BeginAnimation(HeightProperty, animacaoDeAltura);
        painel.BeginAnimation(OpacityProperty, new DoubleAnimation(opacidadeInicial, abrindo ? 1 : 0, duracao));
    }
}
