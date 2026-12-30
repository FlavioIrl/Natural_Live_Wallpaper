using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record EntradaDaPlaylist(string LiveId);
    private sealed record DuracaoDaPlaylist(int Value, bool InHours)
    {
        public TimeSpan? ObterDuracao() => Value is >= 1 and <= 9999
            ? InHours ? TimeSpan.FromHours(Value) : TimeSpan.FromMinutes(Value)
            : null;
    }
    private sealed record PlaylistDoInicio(Guid Id, string Name, EntradaDaPlaylist[] Entries, DuracaoDaPlaylist? Timing = null);
    private List<PlaylistDoInicio> _playlistsDoInicio = [];
    private DuracaoDaPlaylist? _duracaoDosFavoritos;
    private bool ExibindoPlaylistsDoInicio => BarraLateral?.PaginaSelecionada == PaginaDeNavegacao.Inicio && Inicio?.SomentePlaylists == true;
    private PlaylistDoInicio? _playlistEmReproducao;
    private int _indiceDaLiveNaPlaylist;
    private int _falhasDaPlaylist;
    private TimeSpan? _tempoRestanteDaPlaylist;
    private long? _ultimoInstanteEmReproducao;
    private HwndSource? _origemDoAtalhoDaPlaylist;
    private const int IdDoAtalhoDaPlaylist = 27;
    private string CaminhoDasPlaylists => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "playlists.json");

    private void InicializarPlaylistsDoInicio()
    {
        try
        {
            if (File.Exists(CaminhoDasPlaylists))
            {
                var dadosSalvos = JsonSerializer.Deserialize<List<PlaylistDoInicio>>(File.ReadAllText(CaminhoDasPlaylists)) ?? [];
                _duracaoDosFavoritos = dadosSalvos.FirstOrDefault(playlist => playlist.Id == Guid.Empty)?.Timing;
                _playlistsDoInicio = dadosSalvos.Where(playlist => playlist.Id != Guid.Empty).ToList();
            }
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        {
            Rodape.MensagemDeStatus = "Não foi possível carregar as playlists.";
        }

        AtualizarLinhasDePlaylists();
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is not HwndSource origem) return;
            const uint ctrlAltSemRepeticao = 0x4003;
            const uint setaDireita = 0x27;
            if (!RegisterHotKey(origem.Handle, IdDoAtalhoDaPlaylist, ctrlAltSemRepeticao, setaDireita)) return;
            _origemDoAtalhoDaPlaylist = origem;
            origem.AddHook(AoReceberAtalhoDaPlaylist);
        };
    }

    private void AtualizarCategoriasDoInicio()
    {
        Inicio.DefinirCategorias(new[] { "Todas as categorias" }
            .Concat(_livesDoCatalogo.Select(live => live.Category).Distinct().OrderBy(nome => nome)).ToArray());
    }

    private bool CorrespondeAosFiltrosDoInicio(CatalogItem live) =>
        (Inicio.CategoriaSelecionada is not { } categoria || Equals(live.Category, categoria)) &&
        (!Inicio.SomenteFavoritas || _favoritas.Contains(live.Id));

    private IEnumerable<CatalogItem> FiltrarLivesDoInicio()
    {
        var idsDasLivesEmPlaylists = _playlistsDoInicio.SelectMany(playlist => playlist.Entries)
            .Select(entrada => entrada.LiveId).ToHashSet(StringComparer.Ordinal);
        return _livesDoCatalogo.Where(live => (_livesSalvas.Contains(live.Id) || idsDasLivesEmPlaylists.Contains(live.Id))
                && CorrespondeAosFiltrosDoInicio(live))
            .OrderByDescending(live => live.IsFavorite);
    }

    private void AtualizarLinhasDePlaylists()
    {
        if (Inicio is null) return;
        var favoritas = _livesDoCatalogo.Where(live => _favoritas.Contains(live.Id) && !live.IsVideo).ToArray();
        var playlistDosFavoritos = new PlaylistDoInicio(Guid.Empty, "Favoritos",
            favoritas.Select(live => new EntradaDaPlaylist(live.Id)).ToArray(), _duracaoDosFavoritos);
        var linhas = new[] { playlistDosFavoritos }.Concat(_playlistsDoInicio)
            .Select(playlist =>
            {
                var lives = playlist.Entries
                    .Select(entrada => _livesDoCatalogo.FirstOrDefault(live => live.Id == entrada.LiveId))
                    .OfType<CatalogItem>().Where(CorrespondeAosFiltrosDoInicio).ToArray();
                var reproduzivel = playlist with { Entries = playlist.Entries
                    .Where(entrada => lives.Any(live => live.Id == entrada.LiveId)).ToArray() };
                return new
                {
                    Section = new SecaoDaGaleria(playlist.Name, CustomPlaylist: reproduzivel),
                    Lives = lives,
                    HasMatches = lives.Length > 0,
                    EmptyVisibility = Visibility.Collapsed
                };
            })
            .Where(linha => linha.Section.CustomPlaylist?.Id == Guid.Empty || linha.HasMatches || !Inicio.TemFiltros)
            .ToArray();
        _cartaoExpandido?.Collapse();
        Inicio.ExibirLinhasDePlaylists(linhas);
    }

    private bool SalvarPlaylistsDoInicio(List<PlaylistDoInicio> playlistsPropostas) => SalvarPlaylistsDoInicio(playlistsPropostas, _duracaoDosFavoritos);

    private bool SalvarPlaylistsDoInicio(List<PlaylistDoInicio> playlistsPropostas, DuracaoDaPlaylist? duracaoDosFavoritos)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CaminhoDasPlaylists)!);
            string arquivoTemporario = CaminhoDasPlaylists + ".tmp";
            var dadosSalvos = duracaoDosFavoritos is null
                ? playlistsPropostas
                : [.. playlistsPropostas, new PlaylistDoInicio(Guid.Empty, "Favoritos", [], duracaoDosFavoritos)];
            File.WriteAllText(arquivoTemporario, JsonSerializer.Serialize(dadosSalvos));
            File.Move(arquivoTemporario, CaminhoDasPlaylists, overwrite: true);
            _playlistsDoInicio = playlistsPropostas;
            _duracaoDosFavoritos = duracaoDosFavoritos;
            return true;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void IniciarPlaylistDoInicio(PlaylistDoInicio playlist)
    {
        if (playlist.Entries.Length == 0) return;
        PararPlaylist();
        _playlistEmReproducao = playlist;
        _indiceDaLiveNaPlaylist = -1;
        Inicio.RecolherEditorDeDuracao();
        SincronizarEditorDeDuracao();
        AvancarPlaylist();
    }

    private void LimparReproducaoDaPlaylist()
    {
        _playlistEmReproducao = null;
        _tempoRestanteDaPlaylist = null;
        _ultimoInstanteEmReproducao = null;
        _falhasDaPlaylist = 0;
        AtualizarPainelDaPlaylist();
    }

    private void AvancarPlaylist() => MudarLiveDaPlaylist(1);

    private void MudarLiveDaPlaylist(int direcao)
    {
        if (_playlistEmReproducao is not { Entries.Length: > 0 } playlist) return;
        bool pausado = _sessaoDoWallpaper?.IsManuallyPaused == true;
        for (int tentativa = 0; tentativa < playlist.Entries.Length; tentativa++)
        {
            _indiceDaLiveNaPlaylist = (_indiceDaLiveNaPlaylist + direcao + playlist.Entries.Length) % playlist.Entries.Length;
            var entrada = playlist.Entries[_indiceDaLiveNaPlaylist];
            var live = _livesDoCatalogo.FirstOrDefault(candidata => candidata.Id == entrada.LiveId);
            if (live is null || live.IsOnline == false) continue;
            try
            {
                AplicarWallpaperDaPlaylist(live, pausado);
                _acompanharWallpaperNoInicio = true;
                _liveSelecionadaNaPlaylist = live;
                ReiniciarContagemDaPlaylist();
                AtualizarSelecaoDoInicio();
                return;
            }
            catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Trace.TraceWarning("Playlist: {0}", erro.Message);
            }
        }
        PararWallpaper();
        Rodape.MensagemDeStatus = $"Nenhuma live disponível em {playlist.Name}.";
    }

    private void AplicarWallpaperDaPlaylist(CatalogItem live, bool pausado)
    {
        IniciarWallpaper(new SelecaoDeWallpaper(live, Configuracoes.Estabilizar, Configuracoes.ResolucaoPreferida),
            iniciarPausado: pausado);
    }

    private void AtualizarReproducaoDaPlaylist(string? resolucao)
    {
        if (_playlistEmReproducao is not { } playlist || _sessaoDoWallpaper is not { } reprodutor) return;
        if (reprodutor.IsSuspended || reprodutor.IsManuallyPaused)
        {
            _ultimoInstanteEmReproducao = null;
            AtualizarPainelDaPlaylist();
            return;
        }

        string? falha = reprodutor.GetPlaybackFailure();
        if (falha is not null || reprodutor.HasTimedOut || _liveDoWallpaper?.IsOnline == false)
        {
            if (++_falhasDaPlaylist < playlist.Entries.Length)
                AvancarPlaylist();
            else
            {
                PararWallpaper();
                Rodape.MensagemDeStatus = $"Não foi possível reproduzir a playlist {playlist.Name}.";
            }
            return;
        }

        if (resolucao is null || reprodutor.IsBuffering)
        {
            _ultimoInstanteEmReproducao = null;
            AtualizarPainelDaPlaylist();
            return;
        }

        ConfirmarReproducaoDoWallpaper();
        _falhasDaPlaylist = 0;
        if (_tempoRestanteDaPlaylist is null)
        {
            Rodape.MensagemDeStatus = playlist.Name;
            return;
        }
        long agora = Stopwatch.GetTimestamp();
        if (_ultimoInstanteEmReproducao is { } ultimoInstante) _tempoRestanteDaPlaylist -= Stopwatch.GetElapsedTime(ultimoInstante, agora);
        _ultimoInstanteEmReproducao = agora;
        if (_tempoRestanteDaPlaylist <= TimeSpan.Zero)
        {
            AvancarPlaylist();
            return;
        }
        string contagem = AtualizarPainelDaPlaylist();
        Rodape.MensagemDeStatus = ExibindoPlaylistsDoInicio ? $"{playlist.Name} · {contagem}" : playlist.Name;
    }

    private void SincronizarEditorDeDuracao()
    {
        var duracao = _playlistEmReproducao?.Timing;
        Inicio.DefinirDuracao(duracao?.Value, duracao?.InHours == true);
    }

    private void SalvarDuracaoDaPlaylist(DuracaoDaPlaylist? duracao)
    {
        if (_playlistEmReproducao is not { } playlist) return;
        bool salvou = playlist.Id == Guid.Empty
            ? SalvarPlaylistsDoInicio(_playlistsDoInicio, duracao)
            : SalvarPlaylistsDoInicio(_playlistsDoInicio.Select(candidata =>
                candidata.Id == playlist.Id ? candidata with { Timing = duracao } : candidata).ToList());
        if (!salvou)
        {
            Inicio.ExibirMensagemDaDuracao("Não foi possível salvar a duração.");
            return;
        }

        _playlistEmReproducao = playlist with { Timing = duracao };
        ReiniciarContagemDaPlaylist();
        SincronizarEditorDeDuracao();
        AtualizarLinhasDePlaylists();
        Inicio.ExibirMensagemDaDuracao(duracao is null ? "Troca manual ativada." : "Duração salva para toda a playlist.");
    }

    private void ReiniciarContagemDaPlaylist()
    {
        _tempoRestanteDaPlaylist = _playlistEmReproducao?.Timing?.ObterDuracao();
        _ultimoInstanteEmReproducao = null;
        AtualizarPainelDaPlaylist();
    }

    private string AtualizarPainelDaPlaylist()
    {
        if (Inicio is null) return "";
        if (_playlistEmReproducao is not { } playlist)
        {
            Inicio.ExibirReproducaoDaPlaylist(false);
            return "";
        }
        if (!ExibindoPlaylistsDoInicio && Rodape.MensagemDeStatus.StartsWith($"{playlist.Name} · Próxima em ", StringComparison.Ordinal))
            Rodape.MensagemDeStatus = playlist.Name;

        string contagem = "Troca manual";
        if (_tempoRestanteDaPlaylist is { } restante)
        {
            long segundos = Math.Max(0, (long)Math.Ceiling(restante.TotalSeconds));
            string tempo = segundos >= 3600
                ? $"{segundos / 3600}:{segundos / 60 % 60:D2}:{segundos % 60:D2}"
                : $"{segundos / 60}:{segundos % 60:D2}";
            contagem = $"Próxima em {tempo}";
            if (_sessaoDoWallpaper is { IsSuspended: true } or { IsManuallyPaused: true })
                contagem += " · em pausa";
        }

        Inicio.ExibirReproducaoDaPlaylist(ExibindoPlaylistsDoInicio, playlist.Name,
            _liveDoWallpaper is { } live ? $"Live atual: {live.Name}" : "",
            contagem, playlist.Entries.Length > 1);
        return contagem;
    }

    private IntPtr AoReceberAtalhoDaPlaylist(IntPtr janela, int mensagem, IntPtr parametroDoAtalho, IntPtr parametroAdicional, ref bool tratado)
    {
        if (mensagem == 0x0312 && parametroDoAtalho.ToInt32() == IdDoAtalhoDaPlaylist)
        {
            tratado = true;
            Dispatcher.BeginInvoke((Action)AvancarPlaylist);
        }
        return IntPtr.Zero;
    }

    private void LiberarAtalhoDaPlaylist()
    {
        if (_origemDoAtalhoDaPlaylist is not { IsDisposed: false } origem) return;
        UnregisterHotKey(origem.Handle, IdDoAtalhoDaPlaylist);
        origem.RemoveHook(AoReceberAtalhoDaPlaylist);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr janela, int id, uint modificadores, uint tecla);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr janela, int id);
}
