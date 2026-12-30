using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record AjustesDeAudio(bool Enabled, Dictionary<string,int[]> Mixes)
    {
        public bool Shared { get; init; }
        public Dictionary<string,int> OriginalVolumes { get; init; } = new();
        public int AmbientVolume { get; init; } = 100;
    }
    private const string ChaveDoAudioCompartilhado = "$shared";
    private string ChaveDaMistura(CatalogItem live) => _ajustesDeAudio.Shared ? ChaveDoAudioCompartilhado : live.Id;

    private readonly AmbientAudio _audio = new();
    private readonly DispatcherTimer _temporizadorDeSalvamentoDoAudio = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private AjustesDeAudio _ajustesDeAudio = new(false, new());
    private string CaminhoDosAjustesDeAudio => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "ambient.json");
    private bool _carregandoMistura, _audioFalhou;

    private static int[] CriarMistura(int chuva = 0, int vento = 0, int ondas = 0, int passaros = 0, int transito = 0,
        int trem = 0, int fogueira = 0, int cafeteria = 0, int trovao = 0,
        int grilos = 0, int riacho = 0, int coruja = 0, int chuvaNaJanela = 0, int nevasca = 0, int folhas = 0,
        int maquinaDeCafe = 0, int maquinasIndustriais = 0, int transitoProximo = 0, int lofi = 0) =>
        [chuva, vento, ondas, passaros, transito, trem, fogueira, cafeteria, trovao, grilos, riacho, coruja, chuvaNaJanela, nevasca, folhas, maquinaDeCafe, maquinasIndustriais, transitoProximo, lofi];

    private static int[] MisturaPadrao(CatalogItem live) => live.Id switch
    {
        "jazzle-house" => CriarMistura(cafeteria: 38, chuvaNaJanela: 10, maquinaDeCafe: 10),
        "coruja-buraqueira-oregon" => CriarMistura(grilos: 18, coruja: 15, vento: 8),
        "dashducks" => CriarMistura(riacho: 24, passaros: 28),
        "fauna-floresta-morten-hilmer" => CriarMistura(folhas: 32, passaros: 18),
        "siberia-inverno" => CriarMistura(nevasca: 20, fogueira: 32),
        "davao-borracharia" => CriarMistura(transito: 20, maquinasIndustriais: 18),
        "dublin-earthcam" => CriarMistura(transito: 18, cafeteria: 22),
        "rovaniemi-vila-papai-noel" or "mammoth-mountain-main-lodge" => CriarMistura(vento: 14, fogueira: 38),
        "bangkok-sukhumvit-soi-11" => CriarMistura(chuva: 20, transito: 24, trovao: 12),
        "bonde-vista-da-cabine" or "trem-noruega-outono-inverno" => CriarMistura(vento: 12, trem: 42),
        "cataratas-niagara" => CriarMistura(42, 15, 42, 0, 0),
        "deserto-namibe" or "vulcao-kilauea" or "whitehorse-aurora" => CriarMistura(0, 42, 0, 0, 0),
        "fauna-atol-midway" or "pacifica-mori-point" => CriarMistura(0, 18, 55, 20, 0),
        "porto-sydney" or "seul-rio-han" => CriarMistura(0, 12, 24, 0, 24),
        "toquio-kabukicho" => CriarMistura(15, 0, 0, 0, 45),
        _ => live.Category switch
        {
            "Natureza" => CriarMistura(0, 22, 0, 52, 0),
            "Praias" or "Vídeos" => CriarMistura(0, 12, 55, 0, 0),
            "Portos" => CriarMistura(0, 18, 40, 0, 12),
            "Montanhas" or "Multicâmeras" => CriarMistura(0, 38, 0, 12, 0),
            "Espaço" => CriarMistura(0, 12, 0, 0, 0),
            "Trens" => CriarMistura(vento: 16, trem: 30),
            "Aviação" => CriarMistura(0, 28, 0, 0, 25),
            _ => CriarMistura(0, 10, 0, 0, 40),
        }
    };

    private void InicializarAudioAmbiente()
    {
        try
        {
            if (File.Exists(CaminhoDosAjustesDeAudio) && JsonSerializer.Deserialize<AjustesDeAudio>(File.ReadAllText(CaminhoDosAjustesDeAudio)) is { Mixes: not null } ajustes)
                _ajustesDeAudio = ajustes;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        { Configuracoes.ExibirErroDeAudio("Não foi possível ler os ajustes de som."); }

        Configuracoes.SonsAmbientesAtivos = _ajustesDeAudio.Enabled;
        Configuracoes.UsaAudioCompartilhado = _ajustesDeAudio.Shared;
        Configuracoes.AudioCompartilhadoAlterado += (_, _) =>
        {
            if (_liveDoWallpaper is not { } live) return;
            _ajustesDeAudio = _ajustesDeAudio with { Shared = Configuracoes.UsaAudioCompartilhado };
            if (_ajustesDeAudio.Shared)
            {
                _ajustesDeAudio.Mixes[ChaveDoAudioCompartilhado] = Configuracoes.LerMisturaDeAudio();
                _ajustesDeAudio.OriginalVolumes[ChaveDoAudioCompartilhado] = Configuracoes.VolumeDaTransmissao;
            }
            SelecionarAudioAmbiente(live);
            AgendarSalvamentoDoAudio();
            AtualizarAudioAmbiente(_sessaoDoWallpaper?.GetVideoResolution() != null);
        };
        Configuracoes.VolumeOriginalAlterado += (_, _) =>
        {
            if (_carregandoMistura || _liveDoWallpaper is not { } live) return;
            DefinirVolumeOriginal(live, Configuracoes.VolumeDaTransmissao);
        };
        Inicio.VolumeDaLiveAlterado += volume =>
        {
            if (LiveDosDetalhes is { } live) DefinirVolumeOriginal(live, volume);
        };
        Inicio.VolumeDoAmbienteAlterado += volume => DefinirVolumeAmbiente(volume > 0,
            volume > 0 ? volume : _ajustesDeAudio.AmbientVolume);
        _temporizadorDeSalvamentoDoAudio.Tick += (_, _) => SalvarAjustesDeAudioPendentes();
        Configuracoes.MisturaDeAudioAlterada += (_, _) => AlterarAudioAmbiente();
        Configuracoes.SonsAmbientesAlterados += (_, _) =>
            DefinirVolumeAmbiente(Configuracoes.SonsAmbientesAtivos, _ajustesDeAudio.AmbientVolume);
        Configuracoes.RestauracaoDoAudioSolicitada += (_, _) =>
        {
            if (_liveDoWallpaper is not { } live) return;
            if (_ajustesDeAudio.Shared) _ajustesDeAudio.Mixes[ChaveDoAudioCompartilhado] = MisturaPadrao(live);
            else _ajustesDeAudio.Mixes.Remove(live.Id);
            _ajustesDeAudio.OriginalVolumes.Remove(ChaveDaMistura(live));
            SelecionarAudioAmbiente(live);
            AgendarSalvamentoDoAudio();
            AtualizarAudioAmbiente(_sessaoDoWallpaper?.GetVideoResolution() != null);
        };
        SelecionarAudioAmbiente(null);
    }

    private void SelecionarAudioAmbiente(CatalogItem? live)
    {
        _audio.Dispose();
        _audioFalhou = false;
        Configuracoes.ExibirSelecaoDeAudio(live?.Name, _ajustesDeAudio.Shared);
        if (live == null) return;
        var mistura = _ajustesDeAudio.Mixes.GetValueOrDefault(ChaveDaMistura(live));
        if (mistura == null || mistura.Length > Configuracoes.QuantidadeDeCanais)
            mistura = MisturaPadrao(live);
        else if (mistura.Length < Configuracoes.QuantidadeDeCanais)
            Array.Resize(ref mistura, Configuracoes.QuantidadeDeCanais); // Misturas salvas mantêm os canais novos no mudo.
        _carregandoMistura = true;
        Configuracoes.VolumeDaTransmissao = Math.Clamp(_ajustesDeAudio.OriginalVolumes.GetValueOrDefault(ChaveDaMistura(live)), 0, 100);
        Configuracoes.DefinirMisturaDeAudio(mistura);
        _carregandoMistura = false;
        AplicarVolumeOriginal();
    }

    private void AplicarVolumeOriginal()
    {
        _sessaoDoWallpaper?.SetOriginalVolume(Configuracoes.VolumeDaTransmissao);
        AtualizarEstadoDoAudioOriginal();
        AtualizarVolumesDoInicio();
    }

    private void DefinirVolumeOriginal(CatalogItem live, int volume)
    {
        string chave = ChaveDaMistura(live);
        _ajustesDeAudio.OriginalVolumes[chave] = volume;
        if (_liveDoWallpaper is { } atual && ChaveDaMistura(atual) == chave)
        {
            _carregandoMistura = true;
            Configuracoes.VolumeDaTransmissao = volume;
            _carregandoMistura = false;
            AplicarVolumeOriginal();
        }
        AgendarSalvamentoDoAudio();
    }

    private void DefinirVolumeAmbiente(bool ativo, int volume)
    {
        _audioFalhou = false;
        Configuracoes.ExibirErroDeAudio("");
        Configuracoes.SonsAmbientesAtivos = ativo;
        _ajustesDeAudio = _ajustesDeAudio with { Enabled = ativo, AmbientVolume = Math.Clamp(volume, 1, 100) };
        AgendarSalvamentoDoAudio();
        AtualizarVolumesDoInicio();
        AtualizarAudioAmbiente(_sessaoDoWallpaper?.GetVideoResolution() != null);
    }

    private void AtualizarVolumesDoInicio()
    {
        if (LiveDosDetalhes is not { } live) return;
        int original = Math.Clamp(_ajustesDeAudio.OriginalVolumes.GetValueOrDefault(ChaveDaMistura(live)), 0, 100);
        int ambiente = _ajustesDeAudio.Enabled ? Math.Clamp(_ajustesDeAudio.AmbientVolume, 1, 100) : 0;
        bool originalDisponivel = live.Id != _liveDoWallpaper?.Id || _sessaoDoWallpaper?.UsesSegmentedVideo != true;
        Inicio.ExibirVolumes(original, ambiente, originalDisponivel);
    }

    private void AtualizarEstadoDoAudioOriginal()
    {
        if (_sessaoDoWallpaper == null) return;
        Configuracoes.ExibirEstadoDoAudioOriginal(!_sessaoDoWallpaper.UsesSegmentedVideo, _sessaoDoWallpaper.OriginalAudioStatus);
    }

    private void AlterarAudioAmbiente()
    {
        if (_carregandoMistura || _liveDoWallpaper is not { } live) return;
        _ajustesDeAudio.Mixes[ChaveDaMistura(live)] = Configuracoes.LerMisturaDeAudio();
        AgendarSalvamentoDoAudio();
        AtualizarAudioAmbiente(_sessaoDoWallpaper?.GetVideoResolution() != null);
    }

    private void AtualizarAudioAmbiente(bool videoPronto)
    {
        if (!_ajustesDeAudio.Enabled || _audioFalhou || !videoPronto || _liveDoWallpaper == null ||
            _sessaoDoWallpaper is not { IsSuspended: false, IsManuallyPaused: false, IsBuffering: false })
        {
            _audio.Dispose();
            return;
        }
        var mistura = Configuracoes.LerMisturaDeAudio();
        if (mistura.All(volume => volume == 0)) { _audio.Dispose(); return; }
        try { _audio.Play(mistura, Math.Clamp(_ajustesDeAudio.AmbientVolume, 1, 100)); }
        catch (Exception)
        {
            _audio.Dispose();
            _audioFalhou = true;
            Configuracoes.ExibirErroDeAudio("Confira a saída de áudio do Windows e ative o som novamente.");
        }
    }

    private void AgendarSalvamentoDoAudio()
    {
        _temporizadorDeSalvamentoDoAudio.Stop();
        _temporizadorDeSalvamentoDoAudio.Start();
    }

    private void SalvarAjustesDeAudioPendentes()
    {
        if (!_temporizadorDeSalvamentoDoAudio.IsEnabled) return;
        _temporizadorDeSalvamentoDoAudio.Stop();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CaminhoDosAjustesDeAudio)!);
            File.WriteAllText(CaminhoDosAjustesDeAudio + ".tmp", JsonSerializer.Serialize(_ajustesDeAudio));
            File.Move(CaminhoDosAjustesDeAudio + ".tmp", CaminhoDosAjustesDeAudio, true);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        { Configuracoes.ExibirErroDeAudio("Não foi possível salvar os ajustes de som."); }
    }
}
