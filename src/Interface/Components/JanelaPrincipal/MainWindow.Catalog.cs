using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private static readonly TimeSpan IntervaloDeAtualizacaoDoCatalogo = TimeSpan.FromMinutes(5);
    private readonly HttpClient _clienteDoCatalogo = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private DateTimeOffset _proximaAtualizacaoDoCatalogo;
    private EntityTagHeaderValue? _etagDoCatalogo;
    private int _revisaoDoCatalogo;
    private string CaminhoDoCacheDoCatalogo => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "catalog-cache.json");

    private void CarregarCatalogo()
    {
        CatalogItem[]? lives = null;
        if (File.Exists(CaminhoDoCacheDoCatalogo))
        {
            try { lives = FonteDoCatalogo.LerArquivoLocal(CaminhoDoCacheDoCatalogo); }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                Trace.TraceWarning("Catálogo em cache inválido: {0}", erro.Message);
            }
        }

        try
        {
            AplicarCatalogo(lives ?? FonteDoCatalogo.LerArquivoLocal(Path.Combine(AppContext.BaseDirectory, "catalog.json")));
            Rodape.MensagemDeStatus = $"{_livesDoCatalogo.Count} live(s) no catálogo";
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Rodape.MensagemDeStatus = "Não foi possível carregar o catálogo local.";
            Trace.TraceWarning("Catálogo local: {0}", erro.Message);
        }

        var cenario = CoverImage.Load("Assets/aurora-catalogo.jpg");
        if (cenario is not null)
            Catalogo.DefinirCenario(cenario);

        var floresta = CoverImage.Load("Assets/floresta-neblina.jpg");
        if (floresta is not null)
            BarraLateral.DefinirCenario(floresta);
    }

    private async Task AtualizarCatalogoOnlineAsync()
    {
        _proximaAtualizacaoDoCatalogo = DateTimeOffset.MaxValue;
        var cancelamento = _cancelamentoDoClima.Token;
        try
        {
            var resultado = await FonteDoCatalogo.BuscarOnlineAsync(_clienteDoCatalogo, _etagDoCatalogo, cancelamento);
            if (!cancelamento.IsCancellationRequested) AgendarAtualizacaoDeCapas();
            if (resultado is not { } atualizacao || cancelamento.IsCancellationRequested) return;
            AplicarCatalogo(atualizacao.Items);
            _etagDoCatalogo = atualizacao.ETag;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CaminhoDoCacheDoCatalogo)!);
                string arquivoTemporario = CaminhoDoCacheDoCatalogo + ".tmp";
                await File.WriteAllBytesAsync(arquivoTemporario, atualizacao.Content, cancelamento);
                cancelamento.ThrowIfCancellationRequested();
                File.Move(arquivoTemporario, CaminhoDoCacheDoCatalogo, overwrite: true);
            }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
            {
                _etagDoCatalogo = null;
                Trace.TraceWarning("Não foi possível guardar o catálogo em cache: {0}", erro.Message);
            }
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested) { }
        catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidDataException)
        {
            Trace.TraceWarning("Não foi possível consultar o catálogo online: {0}", erro.Message);
        }
        finally { _proximaAtualizacaoDoCatalogo = DateTimeOffset.UtcNow + IntervaloDeAtualizacaoDoCatalogo; }
    }

    private void AplicarCatalogo(CatalogItem[] livesRecebidas)
    {
        var livesAnteriores = _livesDoCatalogo.ToDictionary(live => live.Id, StringComparer.Ordinal);
        var livesAtuais = livesRecebidas.Select(live =>
        {
            return livesAnteriores.TryGetValue(live.Id, out var anterior) &&
                JsonSerializer.Serialize(anterior) == JsonSerializer.Serialize(live) ? anterior : live;
        }).ToArray();
        if (_revisaoDoCatalogo != 0 && _livesDoCatalogo.SequenceEqual(livesAtuais)) return;

        _livesDoCatalogo.Clear();
        _livesDoCatalogo.AddRange(livesAtuais);
        Configuracoes.DefinirLivesComHistorico(livesAtuais.Where(PodeConsultarHistorico)
            .OrderBy(live => live.Name, StringComparer.Create(PortuguesDoBrasil, ignoreCase: true)).ToArray());
        _livesSemCapa.IntersectWith(livesAtuais);
        foreach (var anterior in _proximaTentativaDeCapa.Keys.Where(live => !livesAtuais.Contains(live)).ToArray())
            _proximaTentativaDeCapa.Remove(anterior);
        _revisaoDoCatalogo++;
        _proximaVerificacaoCompleta = _proximaAtualizacaoDoClima = DateTimeOffset.MinValue;
        if (_proximaVerificacaoDasLives != DateTimeOffset.MaxValue) _proximaVerificacaoDasLives = DateTimeOffset.MinValue;
        var livesPorId = livesAtuais.ToDictionary(live => live.Id, StringComparer.Ordinal);
        if (_liveSelecionadaNaPlaylist is { } selecionada)
            _liveSelecionadaNaPlaylist = livesPorId.GetValueOrDefault(selecionada.Id);
        if (_ultimoWallpaperConfirmado is { } confirmado)
            _ultimoWallpaperConfirmado = livesPorId.TryGetValue(confirmado.Live.Id, out var live)
                ? confirmado with { Live = live } : null;

        var secoesDeCategoria = livesAtuais.GroupBy(live => live.Category, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(grupo => grupo.Count())
            .ThenBy(grupo => grupo.Key, StringComparer.Create(PortuguesDoBrasil, ignoreCase: true))
            .Select(grupo => new SecaoDaGaleria(grupo.Key))
            .Append(new SecaoDaGaleria(CategoriaOffline)).ToArray();
        SecaoDaGaleria[] playlistsDeClima = livesAtuais.Length == 0 ? [] :
        [
            new(ObterNomeDaPlaylistDeClima(PlaylistDeClima.Snow), PlaylistDeClima.Snow),
            new(ObterNomeDaPlaylistDeClima(PlaylistDeClima.RainOrClouds), PlaylistDeClima.RainOrClouds)
        ];
        _secoesDoCatalogo = playlistsDeClima.Concat(secoesDeCategoria).ToArray();
        _atualizandoCategorias = true;
        try
        {
            Catalogo.DefinirCategorias(secoesDeCategoria.Select(secao => secao.Name)
                .Prepend(Categoria4K).Prepend("Todas as categorias").ToArray());
            AtualizarCategoriasDoInicio();
        }
        finally { _atualizandoCategorias = false; }
        AtualizarResultadosDoCatalogo();
        AtualizarLivesDoInicio();
    }
}
