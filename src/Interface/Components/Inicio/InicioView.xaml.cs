using System.Collections;
using System.Globalization;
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
    private bool _atualizandoAjustes;
    private string? _idDoHorarioExibido;
    private TimeOnly? _horarioSalvoExibido;
    private bool _exibindoRetornoDoHorario;
    internal event EventHandler? SelecaoAlterada;
    internal event EventHandler? FiltrosAlterados;
    internal event RoutedEventHandler? FavoritoSolicitado, SalvamentoSolicitado, AplicacaoSolicitada, QualidadeSolicitada;
    internal event RoutedEventHandler? MenuDePlaylistSolicitado, CatalogoSolicitado, CapaCarregada, CapaDescarregada;
    internal event EventHandler? LiveAnteriorSolicitada, ProximaLiveSolicitada, TrocaManualSolicitada;
    internal event Action<int, bool>? DuracaoSolicitada;
    internal event Action<TimeOnly?>? AplicacaoDeHorarioSolicitada;
    internal event Action<int>? VolumeDaLiveAlterado, VolumeDoAmbienteAlterado;
    internal event Action<int, int, int>? ImagemAlterada;
    internal event EventHandler? ConfiguracoesDeSomSolicitadas, RestauracaoDeImagemSolicitada;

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

    internal void ExibirLivesSalvas(CatalogItem[] lives, string? idDoWallpaper)
    {
        var idAnterior = LiveSelecionada?.Id;
        _atualizandoLives = true;
        try
        {
            ListaDeLivesSalvas.ItemsSource = lives;
            ListaDeLivesSalvas.SelectedItem = idDoWallpaper is not null
                ? lives.FirstOrDefault(live => live.Id == idDoWallpaper)
                : lives.FirstOrDefault(live => live.Id == idAnterior) ?? lives.FirstOrDefault();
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

    internal void SelecionarWallpaperNasSalvas(string id)
    {
        var selecionada = ListaDeLivesSalvas.Items.OfType<CatalogItem>().FirstOrDefault(live => live.Id == id);
        if (ReferenceEquals(ListaDeLivesSalvas.SelectedItem, selecionada)) return;

        _atualizandoLives = true;
        try { ListaDeLivesSalvas.SelectedItem = selecionada; }
        finally { _atualizandoLives = false; }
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

    internal void ExibirHorario(string? id, TimeOnly? horario, string fuso)
    {
        SecaoDeHorario.Visibility = id is null ? Visibility.Collapsed : Visibility.Visible;
        if (id is null) SecaoDeHorario.IsExpanded = false;
        if (_idDoHorarioExibido == id && _horarioSalvoExibido == horario) return;

        _idDoHorarioExibido = id;
        _horarioSalvoExibido = horario;
        _exibindoRetornoDoHorario = false;
        HorarioEscolhido.IsChecked = horario.HasValue;
        HorarioAoVivo.IsChecked = !horario.HasValue;
        CampoHorarioDaLive.Text = (horario ?? TimeOnly.MinValue).ToString("HH:mm", CultureInfo.InvariantCulture);
        FusoDoHorarioDaLive.Text = fuso;
        ExibirAvisoDoHorario(null);
    }

    internal bool TentarLerHorario(out TimeOnly? horario)
    {
        horario = null;
        _exibindoRetornoDoHorario = false;
        ExibirAvisoDoHorario(null);
        if (SecaoDeHorario.Visibility != Visibility.Visible || HorarioEscolhido.IsChecked != true)
            return true;

        if (TimeOnly.TryParseExact(CampoHorarioDaLive.Text.Trim(), ["H:mm", "HH:mm"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var escolhido))
        {
            horario = escolhido;
            CampoHorarioDaLive.Text = escolhido.ToString("HH:mm", CultureInfo.InvariantCulture);
            return true;
        }

        SecaoDeHorario.IsExpanded = true;
        _exibindoRetornoDoHorario = true;
        ExibirAvisoDoHorario("Informe um horário entre 00:00 e 23:59.");
        CampoHorarioDaLive.Focus();
        return false;
    }

    internal void ExibirFalhaAoReproduzirHorario()
    {
        const string aviso = "Horário indisponível. Voltando ao vivo.";
        if (!_exibindoRetornoDoHorario && AvisoDoHorarioDaLive.Text != aviso) ExibirAvisoDoHorario(aviso);
    }

    internal void ExibirResultadoDoHorario(string mensagem, bool erro)
    {
        _exibindoRetornoDoHorario = true;
        ExibirAvisoDoHorario(mensagem, erro);
    }

    private void ExibirAvisoDoHorario(string? aviso, bool erro = true)
    {
        AvisoDoHorarioDaLive.SetResourceReference(TextBlock.ForegroundProperty, erro ? "NoticeTextBrush" : "Muted");
        AvisoDoHorarioDaLive.Text = aviso;
        AvisoDoHorarioDaLive.Visibility = string.IsNullOrEmpty(aviso) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AoEditarHorario(object origem, RoutedEventArgs evento)
    {
        if (AvisoDoHorarioDaLive is null) return;
        _exibindoRetornoDoHorario = false;
        ExibirAvisoDoHorario(null);
    }

    private void AoAplicarHorario(object origem, RoutedEventArgs evento)
    {
        if (TentarLerHorario(out var horario)) AplicacaoDeHorarioSolicitada?.Invoke(horario);
    }

    internal void ExibirVolumes(int original, int ambiente, bool originalDisponivel)
    {
        _atualizandoAjustes = true;
        VolumeDaLive.Value = original;
        VolumeDoAmbiente.Value = ambiente;
        VolumeDaLive.IsEnabled = originalDisponivel;
        VolumeDaLive.ToolTip = originalDisponivel ? null : "O áudio da live está indisponível neste modo de reprodução.";
        _atualizandoAjustes = false;
    }

    internal void ExibirAjustesDeImagem(int brilho, int contraste, int saturacao)
    {
        _atualizandoAjustes = true;
        BrilhoDaLive.Value = brilho;
        ContrasteDaLive.Value = contraste;
        SaturacaoDaLive.Value = saturacao;
        _atualizandoAjustes = false;
    }

    private void AoExpandirOpcao(object origem, RoutedEventArgs evento)
    {
        if (SecaoDeImagem is null || origem is not Expander secao) return;
        if (secao != SecaoDeHorario) SecaoDeHorario.IsExpanded = false;
        if (secao != SecaoDeSons) SecaoDeSons.IsExpanded = false;
        if (secao != SecaoDeImagem) SecaoDeImagem.IsExpanded = false;
        RecolherEditorDeDuracao();
    }

    private void AoAlterarVolumeDaLive(object origem, RoutedPropertyChangedEventArgs<double> evento)
    {
        if (!_atualizandoAjustes) VolumeDaLiveAlterado?.Invoke((int)evento.NewValue);
    }

    private void AoAlterarVolumeDoAmbiente(object origem, RoutedPropertyChangedEventArgs<double> evento)
    {
        if (!_atualizandoAjustes) VolumeDoAmbienteAlterado?.Invoke((int)evento.NewValue);
    }

    private void AoAlterarImagem(object origem, RoutedPropertyChangedEventArgs<double> evento)
    {
        if (!_atualizandoAjustes && SaturacaoDaLive is not null)
            ImagemAlterada?.Invoke((int)BrilhoDaLive.Value, (int)ContrasteDaLive.Value, (int)SaturacaoDaLive.Value);
    }

    private void AoAbrirConfiguracoesDeSom(object origem, RoutedEventArgs evento) =>
        ConfiguracoesDeSomSolicitadas?.Invoke(this, EventArgs.Empty);

    private void AoRestaurarImagem(object origem, RoutedEventArgs evento) =>
        RestauracaoDeImagemSolicitada?.Invoke(this, EventArgs.Empty);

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
        if (abrindo)
        {
            SecaoDeHorario.IsExpanded = false;
            SecaoDeSons.IsExpanded = false;
            SecaoDeImagem.IsExpanded = false;
        }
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
