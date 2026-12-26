using System.Windows;
using System.Windows.Controls;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record OpcoesDeVideo(VideoQuality Resolution, int Fps, bool Smooth,
        bool Pause = true, bool Stabilize = false);

    private static readonly Dictionary<string, OpcoesDeVideo> PerfisPredefinidos = new()
    {
        ["Eco"] = new(VideoQuality.Low, 15, false),
        ["Balanced"] = new(VideoQuality.Performance, 30, true),
        ["Quality"] = new(VideoQuality.FullHd, 60, true)
    };

    private string _perfil = "Custom";
    private OpcoesDeVideo? _perfilPersonalizado;
    private bool _alterandoPerfil;

    private OpcoesDeVideo OpcoesDeVideoAtuais => new(Configuracoes.ResolucaoPreferida, FpsSelecionado,
        Configuracoes.SuavizarBordas, Configuracoes.PausarQuandoCoberto, Configuracoes.Estabilizar);

    private void RestaurarPerfil(PreferenciasDaSessao preferencias)
    {
        _perfil = preferencias.Profile ?? "Custom";
        if (preferencias.Custom is { } salvo && ResolucaoDeVideo.EhValida(salvo.Resolution) &&
            salvo.Fps is 0 or 10 or 15 or 20 or 24 or 30 or 60)
            _perfilPersonalizado = salvo;
        SincronizarPerfil();
    }

    private void SincronizarPerfil()
    {
        var opcoes = OpcoesDeVideoAtuais;
        if (!PerfisPredefinidos.TryGetValue(_perfil, out var predefinicao) || predefinicao != opcoes)
        {
            _perfil = "Custom";
            _perfilPersonalizado = opcoes;
        }
        Configuracoes.PerfilDeVideo = _perfil;
        string descricao = _perfil switch
        {
            "Eco" => "Prefere 480p e limita a 15 FPS, sem suavização de bordas.",
            "Balanced" => "Resolução automática e até 30 FPS. Recomendado para o dia a dia.",
            "Quality" => "Prefere 1080p e limita a 60 FPS. Exige mais da placa de vídeo.",
            _ => "Ajuste os controles abaixo. Sua combinação fica salva neste perfil."
        };
        Configuracoes.ExibirDescricaoDoPerfil(descricao, opcoes.Resolution is VideoQuality.QuadHd or VideoQuality.High);
    }

    private void PerfilAlterado(object origem, SelectionChangedEventArgs evento)
    {
        if (_alterandoPerfil || Configuracoes.PerfilDeVideo is not string nome || nome == _perfil) return;
        var opcoes = PerfisPredefinidos.TryGetValue(nome, out var predefinicao) ? predefinicao : _perfilPersonalizado ?? OpcoesDeVideoAtuais;
        if (opcoes.Resolution == VideoQuality.High && QualidadeDeVideoSelecionada != VideoQuality.High && !ConfirmarModo4K())
        {
            Configuracoes.PerfilDeVideo = _perfil;
            return;
        }
        AplicarPerfil(nome, opcoes);
    }

    private void AplicarPerfil(string nome, OpcoesDeVideo opcoes)
    {
        // Atualiza todos os controles antes de salvar ou reconectar a transmissão atual.
        _alterandoPerfil = true;
        try
        {
            _perfil = nome;
            Configuracoes.PerfilDeVideo = nome;
            Configuracoes.DefinirResolucaoPreferida(opcoes.Resolution);
            Configuracoes.QuadrosPorSegundo = opcoes.Fps;
            Configuracoes.PausarQuandoCoberto = opcoes.Pause;
            Configuracoes.Estabilizar = opcoes.Stabilize;
            Configuracoes.SuavizarBordas = opcoes.Smooth;
        }
        finally { _alterandoPerfil = false; }
        _sessaoDoWallpaper?.SetPerformance(opcoes.Fps, opcoes.Pause);
        ReiniciarVideo(this, new RoutedEventArgs());
    }
}
