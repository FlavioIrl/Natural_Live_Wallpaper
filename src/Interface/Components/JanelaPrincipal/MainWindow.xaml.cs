using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NaturalLifeWallpaper;

public partial class MainWindow : Window
{
    private const string Categoria4K = "Qualidade 4K";
    private LiveTile? _cartaoExpandido;
    private readonly Forms.ContextMenuStrip _menuDaBandeja;
    private readonly Forms.NotifyIcon _iconeDaBandeja;
    private readonly System.Drawing.Icon _iconeDaMontanha;
    private WindowState _estadoAnteriorDaJanela = WindowState.Normal;
    private bool _saidaSolicitada;
    private readonly List<CatalogItem> _livesDoCatalogo = [];
    private SecaoDaGaleria[] _secoesDoCatalogo = [];
    private WallpaperSession? _sessaoDoWallpaper;
    private CatalogItem? _liveDoWallpaper;
    private bool _wallpaperPronto;
    private sealed record SelecaoDeWallpaper(CatalogItem Live, bool Estabilizar, VideoQuality Qualidade);
    private SelecaoDeWallpaper? _selecaoDeWallpaper;
    private SelecaoDeWallpaper? _ultimoWallpaperConfirmado;
    private bool _restaurandoWallpaper;
    private readonly HashSet<string> _favoritas = new(StringComparer.Ordinal);
    private readonly HashSet<string> _livesSalvas = new(StringComparer.Ordinal);
    private readonly HashSet<string> _falhasDeConexaoNoYouTube = new(StringComparer.Ordinal);
    private readonly string _caminhoDosFavoritos = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NaturalLifeWallpaper", "favorites.json");
    private string CaminhoDasLivesSalvas => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "saved-lives.json");
    private sealed record EstadoDasLivesSalvas(string[] Saved, string[] Favorites);
    private static readonly CultureInfo PortuguesDoBrasil = CultureInfo.GetCultureInfo("pt-BR");
    private readonly HttpClient _clienteDeClima = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly CancellationTokenSource _cancelamentoDoClima = new();
    private readonly DispatcherTimer _temporizador = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<CatalogItem, CurrentWeather> _climaPorLive = [];
    private DateTimeOffset _proximaAtualizacaoDoClima;
    private bool _carregandoClima;
    private bool _climaJaConsultado;
    private enum PlaylistDeClima { Snow, RainOrClouds }
    private bool _atualizandoCategorias;
    private PlaylistDeClima? _playlistDeClimaAtiva;
    private readonly Dictionary<CatalogItem, DateTimeOffset> _proximaTentativaPorLive = [];
    private string? _categoriaEmRecuperacao;
    private DateTimeOffset _proximaTrocaDaPlaylist;

    private sealed record SecaoDaGaleria(string Name, PlaylistDeClima? Playlist = null, PlaylistDoInicio? CustomPlaylist = null)
    {
        public bool IsPlaylist => Playlist is not null || CustomPlaylist is { Entries.Length: > 0 };

    }

    public MainWindow()
    {
        InitializeComponent();
        BarraLateral.NavegacaoAlterada += AoAlterarNavegacao;
        Rodape.ConfiguracoesDoYouTubeSolicitadas += AoClicarEmAbrirConfiguracoesDoYouTube;
        Rodape.QualidadeSolicitada += AoClicarEmQualidade;
        Rodape.ParadaSolicitada += AoClicarEmParar;
        Rodape.InstalacaoDaAtualizacaoSolicitada += AoClicarEmAtualizarAgora;
        Rodape.AdiamentoDaAtualizacaoSolicitado += AoClicarEmMaisTarde;
        Catalogo.FiltrosAlterados += (_, _) => AtualizarResultadosDoCatalogo();
        Catalogo.RolagemVerticalAlterada += (_, _) => _cartaoExpandido?.Collapse();
        Configuracoes.ImagemAlterada += (_, _) => AplicarPreferenciaDeImagem();
        Configuracoes.RestauracaoDeVideoSolicitada += AoClicarEmRestaurarVideo;
        Configuracoes.VerificacaoDeAtualizacoesSolicitada += AoClicarEmVerificarAtualizacoes;
        Configuracoes.SobreposicaoDoWallpaperAlterada += AoAlterarSobreposicaoDoWallpaper;
        Configuracoes.HorarioDaLiveSolicitado += AoSolicitarHorarioDaLive;
        Configuracoes.LiveDoHistoricoAlterada += AtualizarSelecaoDoHistorico;
        Configuracoes.AlteracaoDaInicializacaoSolicitada += DefinirInicializacaoComWindows;
        CarregarPreferenciaDeInicializacao();
        Inicio.SelecaoAlterada += (_, _) =>
        {
            _acompanharWallpaperNoInicio = false;
            AtualizarSelecaoDoInicio();
        };
        Inicio.FiltrosAlterados += (_, _) =>
        {
            if (!_atualizandoCategorias) AtualizarLivesDoInicio();
        };
        Inicio.FavoritoSolicitado += AoClicarEmFavoritar;
        Inicio.SalvamentoSolicitado += AoClicarEmSalvarLive;
        Inicio.AplicacaoSolicitada += AoClicarEmAplicarWallpaper;
        Inicio.AplicacaoDeHorarioSolicitada += AoAplicarHorarioDoInicio;
        Inicio.QualidadeSolicitada += AoClicarEmQualidade;
        Inicio.ConfiguracoesDeSomSolicitadas += (_, _) =>
        {
            BarraLateral.NavegarPara(PaginaDeNavegacao.Configuracoes);
            Configuracoes.AbrirConfiguracoesDeSom();
        };
        Inicio.ImagemAlterada += (brilho, contraste, saturacao) =>
        {
            Configuracoes.Brilho = brilho;
            Configuracoes.Contraste = contraste;
            Configuracoes.Saturacao = saturacao;
        };
        Inicio.RestauracaoDeImagemSolicitada += (_, _) => Configuracoes.RestaurarImagem();
        Inicio.MenuDePlaylistSolicitado += AoClicarEmSalvarEmPlaylist;
        Inicio.CatalogoSolicitado += AoClicarEmAbrirCatalogo;
        Inicio.CapaCarregada += AoCarregarCapa;
        Inicio.CapaDescarregada += AoDescarregarCapa;
        Inicio.LiveAnteriorSolicitada += (_, _) => MudarLiveDaPlaylist(-1);
        Inicio.ProximaLiveSolicitada += (_, _) => AvancarPlaylist();
        Inicio.TrocaManualSolicitada += (_, _) => SalvarDuracaoDaPlaylist(null);
        Inicio.DuracaoSolicitada += (valor, emHoras) => SalvarDuracaoDaPlaylist(new DuracaoDaPlaylist(valor, emHoras));
        InicializarCarregamentoDeCapas();
        Deactivated += (_, _) => _cartaoExpandido?.Collapse();
        CarregarFavoritos();
        CarregarCatalogo();
        InicializarPlaylistsDoInicio();
        InicializarAudioAmbiente();
        _temporizador.Tick += AoAcionarTemporizador;
        Loaded += RestaurarSessao;


        _menuDaBandeja = CriarMenuDaBandeja();

        _iconeDaMontanha = new System.Drawing.Icon(typeof(MainWindow), "Montanha.ico");
        _iconeDaBandeja = new Forms.NotifyIcon
        {
            Icon = _iconeDaMontanha,
            Text = "Natural Life Wallpaper",
            ContextMenuStrip = _menuDaBandeja,
            Visible = true
        };
        _iconeDaBandeja.MouseClick += (_, evento) =>
        {
            if (evento.Button == Forms.MouseButtons.Left)
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, RestaurarDaBandeja);
        };

    }

    private void AtualizarLivesDoInicio()
    {
        if (Inicio is null || Catalogo.Visibility == Visibility.Visible)
            return;

        foreach (var live in _livesDoCatalogo)
            live.IsFavorite = _favoritas.Contains(live.Id);
        Inicio.ExibirLivesSalvas(FiltrarLivesDoInicio().ToArray(),
            _acompanharWallpaperNoInicio ? _liveDoWallpaper?.Id : null);
        AtualizarSelecaoDoInicio();
        if (ExibindoPlaylistsDoInicio) AtualizarLinhasDePlaylists();
    }

    private CurrentWeather? ObterClimaDaLive(CatalogItem live) =>
        _climaPorLive.TryGetValue(live, out var leitura) && DateTimeOffset.UtcNow - leitura.ObservedAt <= TimeSpan.FromMinutes(45)
            ? leitura
            : null;

    private bool CorrespondeAoFiltroDeClima(CatalogItem live) => Catalogo.IndiceDoFiltroDeClima switch
    {
        1 => ObterClimaDaLive(live)?.IsRainy == true,
        2 => TemPaisagemComNeve(live),
        3 => ObterClimaDaLive(live)?.IsDay == true,
        4 => ObterClimaDaLive(live)?.IsDay == false,
        5 => ObterClimaDaLive(live)?.IsRainyOrCloudy == true,
        _ => true
    };

    private bool CorrespondeAPlaylistDeClima(CatalogItem live, PlaylistDeClima playlist) => !live.IsVideo && live.IsOnline != false && playlist switch
    {
        PlaylistDeClima.Snow => live.SnowDestination || TemPaisagemComNeve(live),
        PlaylistDeClima.RainOrClouds => !live.SnowDestination && !TemPaisagemComNeve(live) && ObterClimaDaLive(live)?.IsRainyOrCloudy == true,
        _ => false
    };

    private CatalogItem? _liveSelecionadaNaPlaylist;
    private bool _acompanharWallpaperNoInicio = true;

    private CatalogItem? LiveDosDetalhes =>
        _acompanharWallpaperNoInicio && _liveDoWallpaper is { } wallpaper ? wallpaper
        : ExibindoPlaylistsDoInicio
            ? _liveSelecionadaNaPlaylist ?? _liveDoWallpaper ?? Inicio?.LiveSelecionada
            : Inicio?.LiveSelecionada ?? (_playlistEmReproducao is null ? null : _liveDoWallpaper);
    private static string ObterNomeDaPlaylistDeClima(PlaylistDeClima playlist) =>
        playlist == PlaylistDeClima.Snow ? "Nevando" : "Céu nublado ou chuva";

    private bool TemPaisagemComNeve(CatalogItem live) => live.SnowyRecording
        || ObterClimaDaLive(live) is { HasSnowOnGround: true } or { IsSnowy: true };

    private bool TemDadosDaCondicaoDoClima(CatalogItem live) => Catalogo.IndiceDoFiltroDeClima is 3 or 4
        ? ObterClimaDaLive(live)?.IsDay is not null
        : ObterClimaDaLive(live) is not null;

    private static readonly TimeSpan IntervaloDeAtualizacaoDoClima = TimeSpan.FromMinutes(20);

    private async void AoAcionarTemporizador(object? origem, EventArgs evento)
    {
        if (Program.ActivationEvent?.WaitOne(0) == true)
            RestaurarDaBandeja();

        var agora = DateTimeOffset.UtcNow;
        if (agora >= _proximaVerificacaoDeAtualizacoes)
            _ = VerificarAtualizacoesAsync();
        if (agora >= _proximaAtualizacaoDoCatalogo)
            _ = AtualizarCatalogoOnlineAsync();
        if (agora >= _proximaVerificacaoDasLives)
            _ = AtualizarEstadoDasLivesAsync();
        var sessaoObservada = _sessaoDoWallpaper;
        string? resolucaoDoVideo = sessaoObservada?.GetVideoResolution();
        AtualizarAudioAmbiente(resolucaoDoVideo != null);
        if (Configuracoes.IsVisible) AtualizarEstadoDoAudioOriginal();
        if (_liveDoWallpaper is { } liveEmReproducao && _sessaoDoWallpaper is { } sessao && !liveEmReproducao.CanRetry)
        {
            if (sessao.IsManuallyPaused) liveEmReproducao.SetAvailability("Live pausada");
            else if (sessao.IsSuspended) liveEmReproducao.SetAvailability("Pausada para economizar recursos");
            else if (sessao.IsBuffering) liveEmReproducao.SetAvailability("Carregando vídeo para continuar…");
            else if (resolucaoDoVideo is not null) liveEmReproducao.SetAvailability("Em reprodução");
            else liveEmReproducao.SetAvailability("Conectando…");
        }
        if (_playlistEmReproducao is not null)
            AtualizarReproducaoDaPlaylist(resolucaoDoVideo);
        else if (_playlistDeClimaAtiva is null)
            AtualizarWallpaperManual(resolucaoDoVideo);
        if (Configuracoes.MostrarInformacoesDoWallpaper) AtualizarDadosDeLocalizacao();
        if (_cartaoExpandido is { DataContext: CatalogItem liveDoCartao } cartao)
            AtualizarClimaDoCartao(cartao, liveDoCartao);
        if (Configuracoes.IsVisible) AtualizarEstadoDoHistorico();
        if (Inicio.IsVisible)
        {
            AtualizarVolumesDoInicio();
            if (_liveDoWallpaper?.Id == LiveDosDetalhes?.Id && _sessaoDoWallpaper?.AvisoDoHorario is not null)
                Inicio.ExibirFalhaAoReproduzirHorario();
        }
        Rodape.Resolucao = ReferenceEquals(sessaoObservada, _sessaoDoWallpaper) ? resolucaoDoVideo ?? "" : "";
        Rodape.DescricaoDeDesempenho = _sessaoDoWallpaper?.PerformanceSummary;
        Configuracoes.ExibirDesempenho(_sessaoDoWallpaper switch
        {
            null => "Aplique um wallpaper para acompanhar o desempenho.",
            { IsSuspended: true } => "Reprodução pausada",
            { PerformanceSummary: { } resumo } => resumo,
            _ => "Aguardando dados da transmissão…"
        });
        AtualizarAparenciaDaReproducao();
        AtualizarPlaylistDeClima();
        if (_livesDoCatalogo.Count == 0 || _carregandoClima || DateTimeOffset.UtcNow < _proximaAtualizacaoDoClima)
            return;

        _carregandoClima = true;
        int revisaoDoCatalogo = _revisaoDoCatalogo;
        try
        {
            var clima = await CurrentWeather.FetchAsync(_clienteDeClima, _livesDoCatalogo.ToArray(), _cancelamentoDoClima.Token);
            if (revisaoDoCatalogo == _revisaoDoCatalogo) _climaPorLive = clima;
        }
        catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            // A última observação continua válida até completar 45 minutos.
        }
        finally
        {
            _carregandoClima = false;
        }

        if (_cancelamentoDoClima.IsCancellationRequested || revisaoDoCatalogo != _revisaoDoCatalogo)
            return;

        _climaJaConsultado = true;
        AtualizarResultadosDoCatalogo();
        _proximaAtualizacaoDoClima = DateTimeOffset.UtcNow + IntervaloDeAtualizacaoDoClima;
        AtualizarDadosDeLocalizacao();
        AtualizarPlaylistDeClima();
    }

    private void AoAlterarSobreposicaoDoWallpaper(object origem, RoutedEventArgs evento)
    {
        AtualizarDadosDeLocalizacao();
        SalvarSessao();
    }

    private void AtualizarDadosDeLocalizacao()
    {
        if (_sessaoDoWallpaper is null || _liveDoWallpaper is not { } live)
            return;

        WallpaperInfo? informacoes = null;
        if (Configuracoes.MostrarInformacoesDoWallpaper)
        {
            var horaDoComputador = DateTimeOffset.Now;
            var horaDoTrecho = _sessaoDoWallpaper.HorarioEmReproducao;
            var horaDoLocal = horaDoTrecho is { } trecho ? TimeZoneInfo.ConvertTime(trecho, ObterFusoDoHistorico(live))
                : ObterDataEHoraLocal(live, horaDoComputador);
            var horaExibida = horaDoLocal ?? horaDoComputador;
            string data = horaExibida.ToString(horaDoLocal.HasValue ? "dd MMM" : "dddd", PortuguesDoBrasil);
            var clima = horaDoTrecho is null ? ObterClimaDaLive(live) : null;
            informacoes = new(live.DisplayPrimary ?? live.Name, live.DisplaySecondary, horaExibida.ToString("HH:mm", PortuguesDoBrasil),
                data, clima is null ? null : CurrentWeather.FormatTemperature(clima.Temperature));
        }

        try
        {
            bool mostrarSacada = Configuracoes.MostrarSacadaJaponesa
                && live.Id is "fuji-kawaguchi-teleferico" or "sakurajima-vulcao";
            _sessaoDoWallpaper.SetOverlay(informacoes, mostrarSacada);
        }
        catch (InvalidOperationException)
        {
            Rodape.MensagemDeStatus = "Não foi possível exibir a sobreposição do wallpaper";
        }
    }

    private static string? FormatarHoraLocalDaLive(CatalogItem live) =>
        ObterDataEHoraLocal(live, DateTimeOffset.UtcNow)?.ToString("dd/MM · HH:mm", PortuguesDoBrasil);

    private static DateTimeOffset? ObterDataEHoraLocal(CatalogItem live, DateTimeOffset horario) =>
        live.TimeZone is { Length: > 0 } idDoFuso && TimeZoneInfo.TryFindSystemTimeZoneById(idDoFuso, out var fuso)
            ? TimeZoneInfo.ConvertTime(horario, fuso)
            : null;

    private void AtualizarResultadosDoCatalogo()
    {
        if (Catalogo is null) return;

        string busca = Catalogo.Busca;
        bool playlistsDeClima = Catalogo.ExibePlaylistsDeClima;
        string? categoria = Catalogo.CategoriaSelecionada;
        bool filtrarPorClima = !playlistsDeClima && Catalogo.IndiceDoFiltroDeClima > 0;
        bool somente4K = !playlistsDeClima && categoria == Categoria4K;

        bool CorrespondeABusca(string texto) => PortuguesDoBrasil.CompareInfo.IndexOf(texto, busca,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var linhasVisiveis = _secoesDoCatalogo
            .Where(secao => secao.IsPlaylist == playlistsDeClima
                && (playlistsDeClima || categoria is null || somente4K || secao.Name == categoria))
            .Select(secao =>
            {
                var livesFiltradas = _livesDoCatalogo.Where(live => secao.Playlist is { } playlist
                        ? CorrespondeAPlaylistDeClima(live, playlist) : secao.Name == ObterCategoriaDaLive(live))
                    .Where(live => (!filtrarPorClima || CorrespondeAoFiltroDeClima(live)) && (!somente4K || live.Supports4K)
                        && (CorrespondeABusca(secao.Name) || CorrespondeABusca($"{live.Name} {live.Region} {live.DisplayPrimary} {live.DisplaySecondary}")))
                    .ToArray();
                return new { Section = secao, Lives = livesFiltradas,
                    EmptyVisibility = livesFiltradas.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
            })
            .Where(linha => linha.Lives.Length > 0 || playlistsDeClima && CorrespondeABusca(linha.Section.Name))
            .OrderBy(linha => !playlistsDeClima && linha.Section.Name == CategoriaOffline)
            .ThenByDescending(linha => playlistsDeClima ? 0 : linha.Lives.Length)
            .ToArray();
        _cartaoExpandido?.Collapse();
        int quantidade = playlistsDeClima ? linhasVisiveis.Length : linhasVisiveis.Sum(linha => linha.Lives.Length);
        string textoDaContagem = playlistsDeClima ? quantidade == 1 ? "1 playlist" : $"{quantidade} playlists"
            : quantidade == 1 ? "1 resultado" : $"{quantidade} resultados";
        string mensagemSemResultados = playlistsDeClima ? "Nenhuma playlist encontrada."
            : filtrarPorClima && !_climaJaConsultado ? "Consultando as condições locais…"
            : filtrarPorClima && !_livesDoCatalogo.Any(TemDadosDaCondicaoDoClima) ? "Dados sobre as condições locais indisponíveis."
            : "Nenhum resultado corresponde aos filtros.";
        Catalogo.ExibirResultados(linhasVisiveis, textoDaContagem, mensagemSemResultados, linhasVisiveis.Length == 0);
    }

    private void AtualizarSelecaoDoInicio()
    {
        if (Inicio is null) return;
        if (_acompanharWallpaperNoInicio && _liveDoWallpaper is { } wallpaper)
            Inicio.SelecionarWallpaperNasSalvas(wallpaper.Id);
        var live = LiveDosDetalhes;
        bool estaSalva = live is not null && _livesSalvas.Contains(live.Id);
        Inicio.ExibirSelecao(live, estaSalva, live is not null && _favoritas.Contains(live.Id));
        AtualizarHorarioDoInicio();
        AtualizarVolumesDoInicio();
        if (BarraLateral.PaginaSelecionada == PaginaDeNavegacao.Inicio)
    _ = AtualizarResolucoesDaLiveAsync(live);

        foreach (var cartao in _cartoesComCapa.OfType<LiveTile>().Where(cartao => !cartao.CanExpand))
            cartao.SetPlaylistSelected(ExibindoPlaylistsDoInicio && cartao.DataContext is CatalogItem item && item.Id == live?.Id);
        AtualizarPainelDaPlaylist();
        AgendarAtualizacaoDeCapas();
        AtualizarAparenciaDaReproducao();
        AtualizarDadosDeLocalizacao();
    }

    private void AoClicarEmAplicarWallpaper(object origem, RoutedEventArgs evento)
    {
        if (LiveDosDetalhes is not CatalogItem live)
        {
            Rodape.MensagemDeStatus = "Selecione uma live no catálogo";
            return;
        }

        if (PodeConsultarHistorico(live))
        {
            if (!Inicio.TentarLerHorario(out var horario)) return;
            if (!SalvarHorarioDaLive(live, horario))
            {
                Inicio.ExibirResultadoDoHorario("Não foi possível salvar o horário.", erro: true);
                return;
            }
        }
        AplicarWallpaperSelecionado(live);
    }

    private void AplicarWallpaperSelecionado(CatalogItem live, bool pelaBandeja = false)
    {
        try
        {
            PararPlaylist();
            bool jaAcompanhavaWallpaper = _acompanharWallpaperNoInicio;
            ReproduzirWallpaper(live);
            _acompanharWallpaperNoInicio = true;
            if (!pelaBandeja && BarraLateral.PaginaSelecionada != PaginaDeNavegacao.Inicio)
                BarraLateral.NavegarPara(PaginaDeNavegacao.Inicio);
            else if (!jaAcompanhavaWallpaper && BarraLateral.PaginaSelecionada == PaginaDeNavegacao.Inicio)
                AtualizarSelecaoDoInicio();
        }
        catch (Exception erro)
        {
            live.SetAvailability(erro.Message, true);
            Rodape.MensagemDeStatus = "Não foi possível iniciar o wallpaper";
            if (pelaBandeja) ExibirErroDeReproducaoNaBandeja(Rodape.MensagemDeStatus);
            else System.Windows.MessageBox.Show(this, erro.Message, "Erro no wallpaper",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReproduzirWallpaper(CatalogItem live)
    {
        IniciarWallpaper(new SelecaoDeWallpaper(live, Configuracoes.Estabilizar, Configuracoes.ResolucaoPreferida));
    }

    private void IniciarWallpaper(SelecaoDeWallpaper selecao, bool restaurando = false, bool iniciarPausado = false)
    {
        var live = selecao.Live;
        var novaSessao = WallpaperSession.Start(live, selecao.Estabilizar, selecao.Qualidade, iniciarPausado,
            useFirefoxSession: Configuracoes.UsarSessaoDoFirefox,
            consultarVarianteHls: ObterConsultaDaVarianteHls(live.Url, selecao.Qualidade),
            horarioLocal: ObterHorarioDaLive(live), fusoDaLive: ObterFusoDoHistorico(live));
        _sessaoDoWallpaper?.Dispose();
        if (_liveDoWallpaper is { } anterior && !anterior.CanRetry)
            anterior.SetAvailability(_wallpaperPronto ? "Última reprodução confirmada" : "Ainda não testada");

        novaSessao.SetPerformance(FpsSelecionado, Configuracoes.PausarQuandoCoberto);
        _sessaoDoWallpaper = novaSessao;
        _liveDoWallpaper = live;
        SelecionarAudioAmbiente(live);
        _selecaoDeWallpaper = selecao;
        _restaurandoWallpaper = restaurando;
        _wallpaperPronto = false;
        Rodape.Resolucao = "";
        live.SetAvailability("Aguardando reprodução");

        AtualizarControlesDaReproducao();
        AplicarAjustesDeImagem();
        Rodape.MensagemDeStatus = iniciarPausado ? "Live pausada" : $"Conectando a {live.Name}.";
        if (_acompanharWallpaperNoInicio && Inicio.IsVisible)
            AtualizarSelecaoDoInicio();
        else
            AtualizarDadosDeLocalizacao();
    }

    private void ConfirmarReproducaoDoWallpaper()
    {
        if (_wallpaperPronto || _selecaoDeWallpaper is not { } selecao)
            return;

        _wallpaperPronto = true;
        _ultimoWallpaperConfirmado = selecao;
        _idDaLiveSolicitada = selecao.Live.Id;
        if (!selecao.Live.IsVideo && YoutubeDvrStream.Supports(selecao.Live.Url))
        {
            _falhasDeConexaoNoYouTube.Clear();
            AtualizarAvisoDeConexaoDoYouTube();
        }
        SalvarSessao();
    }

    private void RegistrarFalhaDeConexaoDoYouTube(CatalogItem live)
    {
        if (!_wallpaperPronto && !live.IsVideo && live.IsOnline != false && YoutubeDvrStream.Supports(live.Url)
            && _falhasDeConexaoNoYouTube.Add(live.Url))
            AtualizarAvisoDeConexaoDoYouTube();
    }

    private void AtualizarAvisoDeConexaoDoYouTube() =>
        Rodape.ExibirAvisoDoYouTube(_falhasDeConexaoNoYouTube.Count >= 3 &&
            BarraLateral.PaginaSelecionada != PaginaDeNavegacao.Configuracoes);

    private void AoClicarEmAbrirConfiguracoesDoYouTube(object origem, RoutedEventArgs evento)
    {
        BarraLateral.NavegarPara(PaginaDeNavegacao.Configuracoes);
        Configuracoes.AbrirConfiguracoesDoYouTube();
    }

    private void AtualizarWallpaperManual(string? resolucaoDoVideo)
    {
        if (_sessaoDoWallpaper is null && _categoriaEmRecuperacao is not null)
        {
            TentarOutraLiveDaCategoria();
            return;
        }
        if (_sessaoDoWallpaper is null || _sessaoDoWallpaper.IsSuspended || _liveDoWallpaper is not { } live)
            return;

        string? falha = _sessaoDoWallpaper.GetPlaybackFailure();
        bool foraDoAr = live.IsOnline == false;
        if (foraDoAr || falha is not null || _sessaoDoWallpaper.HasTimedOut)
        {
            if (resolucaoDoVideo is null)
                RegistrarFalhaDeConexaoDoYouTube(live);
            string motivo = foraDoAr ? "Fora do ar" : falha ?? "A transmissão demorou a responder.";
            live.SetAvailability(motivo, true);
            if (_wallpaperPronto || foraDoAr || _categoriaEmRecuperacao is not null || _idDaLiveSolicitada == live.Id)
            {
                _categoriaEmRecuperacao = live.Category;
                _proximaTentativaPorLive[live] = DateTimeOffset.UtcNow.AddMinutes(2);
                EncerrarSessaoDoWallpaper();
                TentarOutraLiveDaCategoria();
                return;
            }
            var anterior = !_wallpaperPronto && !_restaurandoWallpaper &&
                _ultimoWallpaperConfirmado != _selecaoDeWallpaper ? _ultimoWallpaperConfirmado : null;
            bool estavaRestaurando = _restaurandoWallpaper;
            EncerrarSessaoDoWallpaper();

            if (anterior is not null)
            {
                try
                {
                    IniciarWallpaper(anterior, restaurando: true);
                    Rodape.MensagemDeStatus = $"Não foi possível abrir {live.Name}. Voltando para {anterior.Live.Name}.";
                    return;
                }
                catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    EncerrarSessaoDoWallpaper();
                    anterior.Live.SetAvailability(erro.Message, true);
                    motivo = $"Não foi possível restaurar {anterior.Live.Name}.";
                    _idDaLiveSolicitada = null;
                }
            }

            if (_idDaLiveSolicitada == live.Id)
                _idDaLiveSolicitada = null;
            SalvarSessao();
            AtualizarControlesDaReproducao();
            Rodape.MensagemDeStatus = estavaRestaurando ? $"Não foi possível restaurar {live.Name}. {motivo}" : motivo;
            return;
        }

        if (resolucaoDoVideo is not null && !_wallpaperPronto)
        {
            _categoriaEmRecuperacao = null;
            ConfirmarReproducaoDoWallpaper();
            Rodape.MensagemDeStatus = _sessaoDoWallpaper.AvisoDoHorario ?? "Em reprodução";
            AtualizarDadosDeLocalizacao();
        }
    }

    private void TentarOutraLiveDaCategoria()
    {
        var agora = DateTimeOffset.UtcNow;
        var proxima = _livesDoCatalogo.FirstOrDefault(live => live.Category == _categoriaEmRecuperacao
            && live.IsOnline != false && _proximaTentativaPorLive.GetValueOrDefault(live) <= agora);
        if (proxima is null)
        {
            Rodape.MensagemDeStatus = $"Aguardando uma live disponível em {_categoriaEmRecuperacao}.";
            AtualizarControlesDaReproducao();
            return;
        }
        try
        {
            ReproduzirWallpaper(proxima);
        }
        catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _proximaTentativaPorLive[proxima] = agora.AddMinutes(2);
            proxima.SetAvailability(erro.Message, true);
            EncerrarSessaoDoWallpaper();
        }
    }

    private void AoClicarEmParar(object origem, RoutedEventArgs evento) => PararWallpaper();

    private void PararWallpaper()
    {
        PararPlaylist();
        EncerrarSessaoDoWallpaper();
        _ultimoWallpaperConfirmado = null;
        _idDaLiveSolicitada = null;
        AtualizarLivesDoInicio();
        AtualizarControlesDaReproducao();
        SalvarSessao();
        Rodape.MensagemDeStatus = "Wallpaper parado";
    }

    private void EncerrarSessaoDoWallpaper()
    {
        _sessaoDoWallpaper?.Dispose();
        _sessaoDoWallpaper = null;
        if (_liveDoWallpaper is { } anterior && !anterior.CanRetry)
            anterior.SetAvailability(_wallpaperPronto ? "Última reprodução confirmada" : "Ainda não testada");
        _liveDoWallpaper = null;
        SelecionarAudioAmbiente(null);
        _selecaoDeWallpaper = null;
        _wallpaperPronto = false;
        _restaurandoWallpaper = false;
        Rodape.Resolucao = "";
        AtualizarAvisoDeRenderizacaoPorSoftware();
    }

    private void PararPlaylist()
    {
        LimparReproducaoDaPlaylist();
        _playlistDeClimaAtiva = null;
        _categoriaEmRecuperacao = null;
        _proximaTentativaPorLive.Clear();
        AtualizarControlesDaReproducao();
    }

    private void AtualizarAvisoDeRenderizacaoPorSoftware() =>
        Rodape.ExibirAvisoDeRenderizacaoPorSoftware(_sessaoDoWallpaper?.UsesSoftwareFallback == true);

    private void AtualizarAparenciaDaReproducao()
    {
        AtualizarAvisoDeRenderizacaoPorSoftware();
        bool aplicado = _liveDoWallpaper is not null && _sessaoDoWallpaper is not null;
        bool visivel = aplicado && _sessaoDoWallpaper!.IsSuspended == false && Rodape.Resolucao.Length > 0;
        Rodape.ExibirEstadoDaReproducao(_liveDoWallpaper?.Name ?? "", visivel);
        Inicio?.DefinirTextoDeAplicacao(aplicado && LiveDosDetalhes?.Id == _liveDoWallpaper?.Id
            ? (_sessaoDoWallpaper!.IsSuspended || visivel ? "Wallpaper aplicado" : "Conectando…") : LiveDosDetalhes is CatalogItem { CanRetry: true } ? "Tentar novamente" : "Aplicar wallpaper");
    }

    private void AtualizarControlesDaReproducao()
    {
        bool ativo = _playlistDeClimaAtiva is not null || _playlistEmReproducao is not null || _sessaoDoWallpaper is not null || _idDaLiveSolicitada is not null || _categoriaEmRecuperacao is not null;
        AtualizarAparenciaDaReproducao();
        Rodape.ExibirBotaoParar(ativo, _playlistDeClimaAtiva is not null || _playlistEmReproducao is not null,
            ativo || Catalogo.Visibility != Visibility.Visible);
    }

    private void AoClicarEmReproduzirPlaylist(object origem, RoutedEventArgs evento)
    {
        if ((origem as FrameworkElement)?.DataContext is not SecaoDaGaleria secao) return;
        if (secao.CustomPlaylist is { } playlistPersonalizada)
        {
            IniciarPlaylistDoInicio(playlistPersonalizada);
            return;
        }
        if (secao.Playlist is not { } playlist) return;

        PararPlaylist();
        _playlistDeClimaAtiva = playlist;
        _idDaLiveSolicitada = null;
        SalvarSessao();
        _proximaTrocaDaPlaylist = DateTimeOffset.MinValue;
        _categoriaEmRecuperacao = null;
        _proximaTentativaPorLive.Clear();
        AtualizarControlesDaReproducao();
        AtualizarPlaylistDeClima();
    }

    private void AtualizarPlaylistDeClima()
    {
        if (_playlistDeClimaAtiva is not { } playlist || _sessaoDoWallpaper?.IsSuspended == true)
            return;

        DateTimeOffset agora = DateTimeOffset.UtcNow;
        var atual = _liveDoWallpaper;
        bool aindaCorresponde = atual is not null && CorrespondeAPlaylistDeClima(atual, playlist);
        string? falha = _sessaoDoWallpaper?.GetPlaybackFailure();
        bool falhou = falha is not null || _sessaoDoWallpaper?.HasTimedOut == true || (atual is not null && atual.IsOnline == false);
        if (falhou) atual?.SetAvailability(falha ?? "A transmissão demorou a responder.", true);
        if (!falhou && _sessaoDoWallpaper?.GetVideoResolution() is not null)
            ConfirmarReproducaoDoWallpaper();
        if (falhou && atual is not null)
        {
            if (_sessaoDoWallpaper?.GetVideoResolution() is null)
                RegistrarFalhaDeConexaoDoYouTube(atual);
            _proximaTentativaPorLive[atual] = agora.AddMinutes(2);
        }

        if (!falhou && atual is not null && !_climaJaConsultado && agora < _proximaTrocaDaPlaylist) return;
        if (aindaCorresponde && !falhou && agora < _proximaTrocaDaPlaylist)
            return;

        int indiceAtual = atual is null ? -1 : _livesDoCatalogo.IndexOf(atual);
        var proxima = _livesDoCatalogo.Skip(indiceAtual + 1).Concat(_livesDoCatalogo.Take(indiceAtual + 1))
            .Where(live => live != atual && CorrespondeAPlaylistDeClima(live, playlist)
                                && _proximaTentativaPorLive.GetValueOrDefault(live) <= agora)
            .OrderByDescending(live => falhou && live.Category == atual?.Category)
            .FirstOrDefault();
        if (proxima is null)
        {
            if (aindaCorresponde && !falhou)
            {
                _proximaTrocaDaPlaylist = agora.AddMinutes(15);
                Rodape.MensagemDeStatus = $"{ObterNomeDaPlaylistDeClima(playlist)} · {atual!.Name}";
                return;
            }

            EncerrarSessaoDoWallpaper();
            _idDaLiveSolicitada = null;
            SalvarSessao();
            Rodape.MensagemDeStatus = $"{ObterNomeDaPlaylistDeClima(playlist)} · aguardando câmeras disponíveis";
            return;
        }

        try
        {
            ReproduzirWallpaper(proxima);
            _proximaTrocaDaPlaylist = agora.AddMinutes(15);
            Rodape.MensagemDeStatus = $"{ObterNomeDaPlaylistDeClima(playlist)} · {proxima.Name}";
        }
        catch (Exception erro)
        {
            proxima.SetAvailability(erro.Message, true);
            _proximaTentativaPorLive[proxima] = agora.AddMinutes(2);
            Rodape.MensagemDeStatus = $"{ObterNomeDaPlaylistDeClima(playlist)} · procurando outra câmera";
        }
    }

    private void AoClicarEmQualidade(object origem, RoutedEventArgs evento)
    {
        BarraLateral.NavegarPara(PaginaDeNavegacao.Configuracoes);
        Configuracoes.AbrirQualidade();
    }

    private void AplicarPreferenciaDeImagem()
    {
        Inicio.ExibirAjustesDeImagem(Configuracoes.Brilho, Configuracoes.Contraste, Configuracoes.Saturacao);
        SalvarSessao();
        if (_sessaoDoWallpaper is null)
            return;

        try
        {
            AplicarAjustesDeImagem();
        }
        catch (InvalidOperationException)
        {
            Rodape.MensagemDeStatus = "Não foi possível ajustar a imagem";
        }
    }

    private void AoAlterarSuavizacaoDeBordas(object origem, RoutedEventArgs evento)
    {
        AplicarAjustesDeImagem();
        SalvarSessao();
    }

    private void AplicarAjustesDeImagem() =>
        _sessaoDoWallpaper?.SetImageAdjustments(Configuracoes.Brilho, Configuracoes.Contraste,
            Configuracoes.Saturacao, Configuracoes.SuavizarBordas);

    private string ObterSimboloDeFavorito(CatalogItem? live) =>
        live is not null && _favoritas.Contains(live.Id) ? "★" : "☆";

    private void AoClicarEmFavoritar(object? origem, EventArgs evento) => AtualizarLiveSalva(origem, alternarFavorito: true);

    private void AoClicarEmSalvarLive(object? origem, EventArgs evento) => AtualizarLiveSalva(origem, alternarFavorito: false);

    private void AtualizarLiveSalva(object? origem, bool alternarFavorito)
    {
        if ((origem is LiveTile cartao ? cartao.DataContext : LiveDosDetalhes) is not CatalogItem live)
            return;

        try
        {
            string diretorio = Path.GetDirectoryName(CaminhoDasLivesSalvas)!;
            Directory.CreateDirectory(diretorio);
            using var bloqueioDeGravacao = File.Open(Path.Combine(diretorio, "favorites.lock"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None);
            var estado = LerLivesSalvas();
            var salvas = new HashSet<string>(estado.Saved, StringComparer.Ordinal);
            var favoritas = new HashSet<string>(estado.Favorites, StringComparer.Ordinal);
            if (alternarFavorito)
            {
                if (!favoritas.Remove(live.Id))
                {
                    favoritas.Add(live.Id);
                    salvas.Add(live.Id);
                }
            }
            else if (salvas.Remove(live.Id))
                favoritas.Remove(live.Id);
            else
                salvas.Add(live.Id);

            string arquivoTemporario = CaminhoDasLivesSalvas + ".tmp";
            File.WriteAllText(arquivoTemporario, JsonSerializer.Serialize(new EstadoDasLivesSalvas([.. salvas], [.. favoritas])));
            File.Move(arquivoTemporario, CaminhoDasLivesSalvas, overwrite: true);
            _livesSalvas.Clear();
            _livesSalvas.UnionWith(salvas);
            _favoritas.Clear();
            _favoritas.UnionWith(favoritas);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        {
            Rodape.MensagemDeStatus = "Não foi possível atualizar as lives salvas.";
            return;
        }

        if (origem is LiveTile cartaoDaGaleria)
        {
            AtualizarBotoesDaLiveSalva(cartaoDaGaleria, live);
            if (ExibindoPlaylistsDoInicio) AtualizarLinhasDePlaylists();
        }
        else
            AtualizarLivesDoInicio();
    }

    private void AtualizarBotoesDaLiveSalva(LiveTile cartao, CatalogItem live)
    {
        cartao.TilePlaylistButton.Visibility = live.IsVideo ? Visibility.Collapsed : Visibility.Visible;
        cartao.Save.Content = _livesSalvas.Contains(live.Id) ? "Remover" : "Salvar";
        cartao.Favorite.Content = ObterSimboloDeFavorito(live);
        cartao.Favorite.ToolTip = _favoritas.Contains(live.Id) ? "Desmarcar favorita" : "Marcar como favorita";
        AutomationProperties.SetName(cartao.Favorite, (string)cartao.Favorite.ToolTip);
    }

    private void AoAlterarNavegacao(object? origem, EventArgs evento)
    {
        bool exibirCatalogo = BarraLateral.PaginaSelecionada == PaginaDeNavegacao.Catalogo;
        bool exibirConfiguracoes = BarraLateral.PaginaSelecionada == PaginaDeNavegacao.Configuracoes;
        _cartaoExpandido?.Collapse();
        Catalogo.Visibility = exibirCatalogo ? Visibility.Visible : Visibility.Collapsed;
        Configuracoes.Visibility = exibirConfiguracoes ? Visibility.Visible : Visibility.Collapsed;
        if (exibirConfiguracoes && Configuracoes.LiveDoHistorico is null && _liveDoWallpaper is { } live)
            Configuracoes.SelecionarLiveDoHistorico(live.Id);
        Inicio.Visibility = exibirCatalogo || exibirConfiguracoes ? Visibility.Collapsed : Visibility.Visible;
        AgendarAtualizacaoDeCapas();
        if (exibirCatalogo) AtualizarResultadosDoCatalogo();
        else if (!exibirConfiguracoes) AtualizarLivesDoInicio();
        AtualizarAvisoDeConexaoDoYouTube();
        AtualizarControlesDaReproducao();
    }

    private void AoClicarEmAbrirCatalogo(object origem, RoutedEventArgs evento) => BarraLateral.NavegarPara(PaginaDeNavegacao.Catalogo);

    private void AoRolarJanela(object origem, System.Windows.Input.MouseWheelEventArgs evento)
    {
        ScrollViewer? linha = null;
        bool sobrePlaylistsDoInicio = false;
        var elemento = evento.OriginalSource as DependencyObject;
        while (elemento is not null)
        {
            if (Catalogo.EhSobreposicaoDoCartao(elemento) && _cartaoExpandido is { } expandido)
            {
                elemento = expandido;
                continue;
            }
            if (elemento is ScrollViewer { Name: "RolagemDaLinha", Content: ItemsControl { HasItems: true } } rolagem)
            {
                linha = rolagem;
                if (Catalogo.IsVisible) break;
            }
            if (Inicio.EhRolagemDasPlaylists(elemento))
            {
                sobrePlaylistsDoInicio = true;
                break;
            }
            elemento = elemento is Visual ? VisualTreeHelper.GetParent(elemento) : LogicalTreeHelper.GetParent(elemento);
        }

        if (!Catalogo.IsVisible && !sobrePlaylistsDoInicio) return;
        evento.Handled = true;
        _cartaoExpandido?.Collapse();
        if (linha is { ScrollableWidth: > 1 })
        {
            RolarLinhaDaGaleria(linha, evento);
        }
        else if (sobrePlaylistsDoInicio) Inicio.RolarPlaylists(-evento.Delta * .5);
        else Catalogo.RolarLinhas(-evento.Delta * .5);
    }

    private static void RolarLinhaDaGaleria(ScrollViewer linha, System.Windows.Input.MouseWheelEventArgs evento)
    {
        double passo = evento.Delta * .5;
        double destino = Math.Clamp(linha.HorizontalOffset - passo, 0, linha.ScrollableWidth);
        if (Math.Abs(destino - linha.HorizontalOffset) > .1)
        {
            ApagarBrilhoDaLinha(linha);
            linha.ScrollToHorizontalOffset(destino);
        }
        else
        {
            if (linha.ScrollableWidth > 1 && linha.Parent is Grid painel)
            {
                var lado = evento.Delta > 0 ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right;
                var borda = painel.Children.OfType<System.Windows.Shapes.Rectangle>()
                    .First(retangulo => retangulo.HorizontalAlignment == lado);
                borda.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                    .56, 0, TimeSpan.FromMilliseconds(480)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }

        }
    }

    private void AoSairDaLinhaDaGaleria(object origem, System.Windows.Input.MouseEventArgs evento) =>
        ApagarBrilhoDaLinha((ScrollViewer)origem);

    private static void ApagarBrilhoDaLinha(ScrollViewer linha)
    {
        if (linha.Parent is Grid painel)
            foreach (var borda in painel.Children.OfType<System.Windows.Shapes.Rectangle>())
                borda.BeginAnimation(OpacityProperty, null);
    }

    private void AoClicarEmLivesAnteriores(object origem, RoutedEventArgs evento) => NavegarPelasLivesDaLinha(origem, -1);
    private void AoClicarEmProximasLives(object origem, RoutedEventArgs evento) => NavegarPelasLivesDaLinha(origem, 1);

    private static void NavegarPelasLivesDaLinha(object origem, int direcao)
    {
        if (origem is System.Windows.Controls.Button { Tag: ScrollViewer linha })
            linha.ScrollToHorizontalOffset(linha.HorizontalOffset + direcao * Math.Max(210, Math.Floor(linha.ViewportWidth / 210) * 210));
    }

    private void AoCarregarRolagemDaLinha(object origem, RoutedEventArgs evento) => AtualizarSetasDaLinha((ScrollViewer)origem);
    private void AoAlterarRolagemDaLinha(object origem, ScrollChangedEventArgs evento)
    {
        var linha = (ScrollViewer)origem;
        if (ReferenceEquals(evento.OriginalSource, linha) && evento.HorizontalChange != 0)
            _cartaoExpandido?.Collapse();
        AtualizarSetasDaLinha(linha);
    }

    private static void AtualizarSetasDaLinha(ScrollViewer linha)
    {
        if (linha.Tag is not StackPanel setas)
            return;
        setas.Visibility = linha.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
        setas.Children[0].IsEnabled = linha.HorizontalOffset > 1;
        setas.Children[1].IsEnabled = linha.HorizontalOffset < linha.ScrollableWidth - 1;
    }

    private void AoCarregarCartaoDaLive(object origem, RoutedEventArgs evento)
    {
        AoCarregarCapa(origem, evento);
        if (origem is LiveTile { DataContext: CatalogItem live } cartao)
        {
            cartao.CanExpand = !Inicio.ContemCartaoDePlaylist(cartao);
            if (!cartao.CanExpand)
                cartao.SetPlaylistSelected(ExibindoPlaylistsDoInicio && live.Id == LiveDosDetalhes?.Id);
            AtualizarBotoesDaLiveSalva(cartao, live);
        }
    }
   private void AoSelecionarCartaoDaLive(object? origem, EventArgs evento)
    {
        if (origem is not LiveTile { DataContext: CatalogItem live })
            return;

        if (BarraLateral.PaginaSelecionada == PaginaDeNavegacao.Catalogo)
        {
            _ = AtualizarResolucoesDaLiveAsync(live);
            return;
        }

        if (!ExibindoPlaylistsDoInicio)
            return;

        _acompanharWallpaperNoInicio = false;
        _liveSelecionadaNaPlaylist = live;
        AtualizarSelecaoDoInicio();
    }
    private void AoExpandirCartaoDaLive(object? origem, EventArgs evento)
    {
        if (origem is not LiveTile { DataContext: CatalogItem live } cartao) return;
        if (_cartaoExpandido is { IsPinned: true } && !cartao.IsPinned)
        {
            cartao.Collapse();
            return;
        }
        _cartaoExpandido?.Collapse();
        _cartaoExpandido = cartao;
        AtualizarBotoesDaLiveSalva(cartao, live);
        AtualizarClimaDoCartao(cartao, live);
        Catalogo.ExibirCartaoSobreposto(cartao);
    }

    private void AoRecolherCartaoDaLive(object? origem, EventArgs evento)
    {
        if (ReferenceEquals(origem, _cartaoExpandido)) _cartaoExpandido = null;
    }

    private void AoAplicarLiveDoCartao(object? origem, EventArgs evento)
    {
        if (origem is LiveTile { DataContext: CatalogItem live }) AplicarWallpaperSelecionado(live);
    }

    private void AtualizarClimaDoCartao(LiveTile cartao, CatalogItem live)
    {
        string? horaLocal = FormatarHoraLocalDaLive(live);
        var leitura = ObterClimaDaLive(live);
        cartao.WeatherSymbol.Text = leitura?.Symbol ?? "◷";
        cartao.Temperature.Visibility = leitura is null ? Visibility.Collapsed : Visibility.Visible;
        cartao.Temperature.Text = leitura is null ? "" : CurrentWeather.FormatTemperature(leitura.Temperature);
        cartao.Condition.Text = leitura?.Condition ?? (_climaJaConsultado ? "Clima indisponível" : "Buscando o clima…");
        cartao.LocalTime.Visibility = horaLocal is null ? Visibility.Collapsed : Visibility.Visible;
        cartao.LocalTime.Text = horaLocal is null ? "" : $"Hora local · {horaLocal}";
    }

    private HashSet<string> LerFavoritos()
    {
        string[]? ids;
        try
        {
            ids = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_caminhoDosFavoritos));
        }
        catch (Exception erro) when (erro is FileNotFoundException or DirectoryNotFoundException)
        {
            ids = null;
        }
        return new HashSet<string>(ids ?? [], StringComparer.Ordinal);
    }

    private EstadoDasLivesSalvas LerLivesSalvas()
    {
        try
        {
            return JsonSerializer.Deserialize<EstadoDasLivesSalvas>(File.ReadAllText(CaminhoDasLivesSalvas))
                is { Saved: not null, Favorites: not null } estado
                ? estado : throw new JsonException("Lista de lives salvas inválida.");
        }
        catch (Exception erro) when (erro is FileNotFoundException or DirectoryNotFoundException)
        {
            string[] favoritosAnteriores = LerFavoritos().ToArray();
            return new EstadoDasLivesSalvas(favoritosAnteriores, favoritosAnteriores);
        }
    }

    private void CarregarFavoritos()
    {
        try
        {
            var estado = LerLivesSalvas();
            _livesSalvas.UnionWith(estado.Saved);
            _favoritas.UnionWith(estado.Favorites);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        {
            // O catálogo continua disponível se o arquivo de preferências não puder ser lido.
        }
    }

    private void AoClicarEmMaximizar(object origem, RoutedEventArgs evento) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void AoClicarEmMinimizar(object origem, RoutedEventArgs evento) =>
        WindowState = WindowState.Minimized;

    private void AoClicarEmFechar(object origem, RoutedEventArgs evento) => Close();

    private void RestaurarDaBandeja()
    {
        if (_saidaSolicitada) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
            WindowState = _estadoAnteriorDaJanela;

        if (!Activate() && !Topmost)
        {
            Topmost = true;
            Activate();
            Topmost = false;
        }
        Focus();
    }

    protected override void OnStateChanged(EventArgs evento)
    {
        base.OnStateChanged(evento);
        if (WindowState == WindowState.Minimized)
            OcultarNaBandeja();
        else
            _estadoAnteriorDaJanela = WindowState;
    }

    private void OcultarNaBandeja()
    {
        _cartaoExpandido?.Collapse();
        Hide();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs evento)
    {
        base.OnClosing(evento);
        if (_saidaSolicitada)
            return;

        evento.Cancel = true;
        OcultarNaBandeja();
    }

    protected override void OnClosed(EventArgs evento)
    {
        LiberarAtalhoDaPlaylist();
        SalvarSessao();
        _sessaoCarregada = false;
        _iconeDaBandeja.Visible = false;
        _iconeDaBandeja.Dispose();
        _iconeDaMontanha.Dispose();
        _menuDaBandeja.Dispose();
        PararWallpaper();
        _temporizador.Stop();
        _cancelamentoDoClima.Cancel();
        _clienteDeAtualizacoes.Dispose();
        _clienteDoCatalogo.Dispose();
        _clienteDeEstadoDasLives.Dispose();
        _clienteDeClima.Dispose();
        _cancelamentoDoClima.Dispose();
        SalvarAjustesDeAudioPendentes();
        base.OnClosed(evento);
    }
}
