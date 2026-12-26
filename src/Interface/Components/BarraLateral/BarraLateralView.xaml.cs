using System.Windows;
using System.Windows.Media;
using UserControl = System.Windows.Controls.UserControl;

namespace NaturalLifeWallpaper;

internal enum PaginaDeNavegacao { Inicio, Catalogo, Configuracoes }

public partial class BarraLateralView : UserControl
{
    internal event EventHandler? NavegacaoAlterada;

    public BarraLateralView() => InitializeComponent();

    internal PaginaDeNavegacao PaginaSelecionada => BotaoCatalogo?.IsChecked == true ? PaginaDeNavegacao.Catalogo
        : BotaoConfiguracoes?.IsChecked == true ? PaginaDeNavegacao.Configuracoes : PaginaDeNavegacao.Inicio;

    internal void NavegarPara(PaginaDeNavegacao pagina)
    {
        var botao = pagina switch
        {
            PaginaDeNavegacao.Catalogo => BotaoCatalogo,
            PaginaDeNavegacao.Configuracoes => BotaoConfiguracoes,
            _ => BotaoInicio
        };
        botao.IsChecked = true;
    }

    internal void DefinirCenario(ImageSource cenario) =>
        CenarioDaBarraLateral.Background = new ImageBrush(cenario) { Stretch = Stretch.UniformToFill, Opacity = .72 };

    private void AoMarcarPagina(object origem, RoutedEventArgs evento) =>
        NavegacaoAlterada?.Invoke(this, EventArgs.Empty);
}
