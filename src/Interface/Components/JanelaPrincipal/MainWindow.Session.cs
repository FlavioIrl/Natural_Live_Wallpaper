using System.IO;
using System.Text.Json;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record PreferenciasDaSessao(string? LiveId = null, string? Playlist = null,
        bool Use4K = false, int Brightness = 0, int Contrast = 5, int Saturation = 5,
        bool Stabilize = false, bool ShowInfo = true,
        bool SmoothEdges = true, bool UseFirefoxSession = false,
        VideoQuality? Resolution = null, int FpsLimit = 0, bool AutoPause = true,
        string Profile = "Custom", OpcoesDeVideo? Custom = null, bool ShowFujiBalcony = false,
        Dictionary<string, TimeOnly>? YoutubeStartTimes = null);

    private string CaminhoDaSessao => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "session.json");
    private PreferenciasDaSessao? _sessaoSalva;
    private string? _idDaLiveSolicitada;
    private bool _sessaoCarregada;

    private void CarregarPreferenciaDeInicializacao()
    {
        try { Configuracoes.ExibirOpcaoDeInicializacao(InicializacaoComWindows.EstaAtivada()); }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Configuracoes.ExibirOpcaoDeInicializacao(false, podeAlterar: false,
                mensagem: "Não foi possível consultar a inicialização do Windows.");
        }
    }

    private void DefinirInicializacaoComWindows(bool ativada)
    {
        try
        {
            InicializacaoComWindows.DefinirEstado(ativada);
            Configuracoes.ExibirOpcaoDeInicializacao(ativada);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Configuracoes.ExibirOpcaoDeInicializacao(!ativada, mensagem: "Não foi possível salvar essa opção. " + erro.Message);
        }
    }

    private void RestaurarSessao(object origem, RoutedEventArgs evento)
    {
        Loaded -= RestaurarSessao;
        var preferencias = new PreferenciasDaSessao(FpsLimit: 30, Profile: "Balanced");
        try
        {
            if (File.Exists(CaminhoDaSessao))
                preferencias = JsonSerializer.Deserialize<PreferenciasDaSessao>(File.ReadAllText(CaminhoDaSessao)) ?? preferencias;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        {
            Rodape.MensagemDeStatus = "Não foi possível ler a sessão anterior.";
        }

        Configuracoes.DefinirResolucaoPreferida(preferencias.Resolution is { } qualidade && ResolucaoDeVideo.EhValida(qualidade)
            ? qualidade : preferencias.Use4K ? VideoQuality.High : VideoQuality.Performance);
        Configuracoes.QuadrosPorSegundo = preferencias.FpsLimit;
        Configuracoes.PausarQuandoCoberto = preferencias.AutoPause;
        Configuracoes.Brilho = Math.Clamp(preferencias.Brightness, -100, 100);
        Configuracoes.Contraste = Math.Clamp(preferencias.Contrast, -100, 100);
        Configuracoes.Saturacao = Math.Clamp(preferencias.Saturation, -100, 100);
        Configuracoes.Estabilizar = preferencias.Stabilize;
        Configuracoes.SuavizarBordas = preferencias.SmoothEdges;
        Configuracoes.UsarSessaoDoFirefox = preferencias.UseFirefoxSession;
        Configuracoes.MostrarInformacoesDoWallpaper = preferencias.ShowInfo;
        Configuracoes.MostrarSacadaJaponesa = preferencias.ShowFujiBalcony;
        _horariosDasLives = preferencias.YoutubeStartTimes ?? new(StringComparer.Ordinal);
        if (Configuracoes.LiveDoHistorico is null && preferencias.LiveId is { } idSalvo)
            Configuracoes.SelecionarLiveDoHistorico(idSalvo);
        AtualizarSelecaoDoHistorico();
        RestaurarPerfil(preferencias);
        _sessaoSalva = preferencias;
        _idDaLiveSolicitada = preferencias.LiveId;
        var live = _livesDoCatalogo.FirstOrDefault(candidata => candidata.Id == preferencias.LiveId);
        if (Enum.TryParse<PlaylistDeClima>(preferencias.Playlist, out var playlist) && Enum.IsDefined(playlist))
            _playlistDeClimaAtiva = playlist;

        try
        {
            if (live is not null)
            {
                ReproduzirWallpaper(live);
                _proximaTrocaDaPlaylist = DateTimeOffset.UtcNow.AddMinutes(15);
            }
            else if (_playlistDeClimaAtiva.HasValue)
                AtualizarPlaylistDeClima();
        }
        catch (Exception erro)
        {
            live?.SetAvailability(erro.Message, true);
            Rodape.MensagemDeStatus = "Não foi possível restaurar a transmissão.";
        }

        _sessaoCarregada = true;
        Configuracoes.PerfilAlterado += PerfilAlterado;
        Configuracoes.ResolucaoAlterada += AoAlterarQualidade;
        Configuracoes.SuavizacaoAlterada += AoAlterarSuavizacaoDeBordas;
        Configuracoes.PreferenciaDoFirefoxAlterada += AoAlterarPreferenciaDoFirefox;
        Configuracoes.EstabilizacaoAlterada += ReiniciarVideo;
        Configuracoes.DesempenhoAlterado += DesempenhoAlterado;
        _temporizador.Start();
        _ = AtualizarResolucoesDaLiveAsync(LiveDosDetalhes);
    }

    private void AoAlterarPreferenciaDoFirefox(object origem, RoutedEventArgs evento)
    {
        SalvarSessao();
        if (_urlDaConsultaDeResolucao is { } url && YoutubeDvrStream.Supports(url))
            _ = AtualizarResolucoesDoEnderecoAsync(url, forcar: true);
        if (_selecaoDeWallpaper is not { } selecao || !YoutubeDvrStream.Supports(selecao.Live.Url))
            return;

        try
        {
            IniciarWallpaper(selecao, iniciarPausado: _sessaoDoWallpaper?.IsManuallyPaused == true);
        }
        catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Rodape.MensagemDeStatus = "Não foi possível reiniciar o wallpaper. Tente aplicar novamente.";
        }
    }

    private int FpsSelecionado => Configuracoes.QuadrosPorSegundo;

    private void DesempenhoAlterado(object origem, RoutedEventArgs evento)
    {
        if (_alterandoPerfil) return;
        _sessaoDoWallpaper?.SetPerformance(FpsSelecionado, Configuracoes.PausarQuandoCoberto);
        SalvarSessao();
    }

    private void AoAlterarQualidade(object origem, System.Windows.Controls.SelectionChangedEventArgs evento)
    {
        if (_alterandoPerfil) return;
        var qualidade = QualidadeDeVideoSelecionada;
        if (qualidade == VideoQuality.High && !ConfirmarModo4K())
        {
            Configuracoes.DefinirResolucaoPreferida(Configuracoes.ResolucaoPreferida);
            return;
        }
        Configuracoes.DefinirResolucaoPreferida(qualidade);
        ReiniciarVideo(origem, evento);
    }

    private void AoClicarEmRestaurarVideo(object origem, RoutedEventArgs evento)
    {
        AplicarPerfil("Balanced", PerfisPredefinidos["Balanced"]);
        Configuracoes.RestaurarImagem();
    }

    private void ReiniciarVideo(object origem, RoutedEventArgs evento)
    {
        SalvarSessao();
        if (_selecaoDeWallpaper is not { } selecao) return;
        var proximaSelecao = selecao with { Qualidade = Configuracoes.ResolucaoPreferida, Estabilizar = Configuracoes.Estabilizar };
        if (proximaSelecao == selecao) return;
        try { IniciarWallpaper(proximaSelecao, iniciarPausado: _sessaoDoWallpaper?.IsManuallyPaused == true); }
        catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Rodape.MensagemDeStatus = "Não foi possível reiniciar a live. Aplique o wallpaper novamente.";
        }
    }

    private bool ConfirmarModo4K()
    {
        var janela = new Quality4KDialog();
        if (IsVisible) janela.Owner = this;
        else
        {
            janela.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            janela.Topmost = true;
        }
        return janela.ShowDialog() == true;
    }

    private bool SalvarSessao()
    {
        if (!_sessaoCarregada || _alterandoPerfil) return false;
        SincronizarPerfil();
        var qualidadePreferida = Configuracoes.ResolucaoPreferida;
        var preferencias = new PreferenciasDaSessao(_idDaLiveSolicitada, _playlistDeClimaAtiva?.ToString(),
            qualidadePreferida == VideoQuality.High, Configuracoes.Brilho, Configuracoes.Contraste,
            Configuracoes.Saturacao, Configuracoes.Estabilizar,
            Configuracoes.MostrarInformacoesDoWallpaper,
            Configuracoes.SuavizarBordas, Configuracoes.UsarSessaoDoFirefox,
            qualidadePreferida, FpsSelecionado, Configuracoes.PausarQuandoCoberto, _perfil, _perfilPersonalizado,
            Configuracoes.MostrarSacadaJaponesa, _horariosDasLives.Count == 0 ? null : _horariosDasLives);
        if (preferencias == _sessaoSalva) return true;

        string arquivo = CaminhoDaSessao;
        string arquivoTemporario = arquivo + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            File.WriteAllText(arquivoTemporario, JsonSerializer.Serialize(preferencias));
            File.Move(arquivoTemporario, arquivo, overwrite: true);
            _sessaoSalva = preferencias;
            return true;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            Rodape.MensagemDeStatus = "Não foi possível salvar a sessão.";
            return false;
        }
    }
}
