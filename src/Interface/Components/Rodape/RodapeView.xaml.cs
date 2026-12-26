using System.Windows;
using System.Windows.Automation.Peers;
using UserControl = System.Windows.Controls.UserControl;

namespace NaturalLifeWallpaper;

public partial class RodapeView : UserControl
{
    internal event RoutedEventHandler? ConfiguracoesDoYouTubeSolicitadas, QualidadeSolicitada, ParadaSolicitada;
    internal event RoutedEventHandler? InstalacaoDaAtualizacaoSolicitada, AdiamentoDaAtualizacaoSolicitado;

    public RodapeView() => InitializeComponent();

    internal string MensagemDeStatus { get => TextoDoStatus.Text; set => TextoDoStatus.Text = value; }
    internal string Resolucao { get => TextoDaResolucao.Text; set => TextoDaResolucao.Text = value; }
    internal string? DescricaoDeDesempenho { set => TextoDaResolucao.ToolTip = value; }
    internal bool PodeParar => BotaoParar.IsEnabled;
    internal bool OfereceAtualizacao => BotaoAtualizarAgora.Visibility == Visibility.Visible;

    internal void ExibirAvisoDoYouTube(bool visivel) =>
        AvisoDeConexaoDoYouTube.Visibility = visivel ? Visibility.Visible : Visibility.Collapsed;

    internal void ExibirAvisoDeRenderizacaoPorSoftware(bool visivel)
    {
        var visibilidade = visivel ? Visibility.Visible : Visibility.Collapsed;
        if (AvisoDeRenderizacaoPorSoftware.Visibility == visibilidade) return;
        AvisoDeRenderizacaoPorSoftware.Visibility = visibilidade;
        if (visivel)
            UIElementAutomationPeer.CreatePeerForElement(TextoDoAvisoDeRenderizacao)?
                .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void ExibirEstadoDaReproducao(string titulo, bool visivel)
    {
        IndicadorDeReproducao.Fill = (System.Windows.Media.Brush)FindResource(visivel ? "Accent" : "Muted");
        NomeDaLiveEmReproducao.Text = titulo;
    }

    internal void ExibirBotaoParar(bool ativo, bool playlist, bool visivel)
    {
        BotaoParar.IsEnabled = ativo;
        BotaoParar.Content = playlist ? "Parar playlist" : "Parar wallpaper";
        BotaoParar.Visibility = visivel ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ExibirAtualizacao(string mensagem, bool exibirInstalacao)
    {
        MensagemDaAtualizacao.Text = mensagem;
        BotaoAtualizarAgora.IsEnabled = true;
        BotaoAtualizarAgora.Visibility = exibirInstalacao ? Visibility.Visible : Visibility.Collapsed;
        BotaoMaisTarde.Content = exibirInstalacao ? "Mais tarde" : "Fechar";
        AvisoDeAtualizacao.Visibility = Visibility.Visible;
    }

    internal void OcultarAtualizacao() => AvisoDeAtualizacao.Visibility = Visibility.Collapsed;
    internal void ExibirProgressoDaAtualizacao(string mensagem) => MensagemDaAtualizacao.Text = mensagem;

    internal void ExibirInicioDoDownload(string mensagem)
    {
        BotaoAtualizarAgora.IsEnabled = false;
        BotaoMaisTarde.Content = "Cancelar download";
        ExibirProgressoDaAtualizacao(mensagem);
    }

    private void AoClicarEmAbrirConfiguracoesDoYouTube(object origem, RoutedEventArgs evento) => ConfiguracoesDoYouTubeSolicitadas?.Invoke(origem, evento);
    private void AoClicarEmQualidade(object origem, RoutedEventArgs evento) => QualidadeSolicitada?.Invoke(origem, evento);
    private void AoClicarEmParar(object origem, RoutedEventArgs evento) => ParadaSolicitada?.Invoke(origem, evento);
    private void AoClicarEmAtualizarAgora(object origem, RoutedEventArgs evento) => InstalacaoDaAtualizacaoSolicitada?.Invoke(origem, evento);
    private void AoClicarEmMaisTarde(object origem, RoutedEventArgs evento) => AdiamentoDaAtualizacaoSolicitado?.Invoke(origem, evento);
}
