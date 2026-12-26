using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private const string CategoriaOffline = "Lives offline";

    private readonly HttpClient _clienteDeEstadoDasLives = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    private DateTimeOffset _proximaVerificacaoDasLives;
    private DateTimeOffset _proximaVerificacaoCompleta;

    private string ObterCategoriaDaLive(CatalogItem live) => live.IsOnline == false ? CategoriaOffline : live.Category;

    private async Task AtualizarEstadoDasLivesAsync()
    {
        _proximaVerificacaoDasLives = DateTimeOffset.MaxValue;
        int revisaoDoCatalogo = _revisaoDoCatalogo;
        var cancelamento = _cancelamentoDoClima.Token;
        bool verificarTodas = DateTimeOffset.UtcNow >= _proximaVerificacaoCompleta;
        bool houveMudanca = false;
        try
        {
            foreach (var live in _livesDoCatalogo.ToArray())
            {
                cancelamento.ThrowIfCancellationRequested();
                if (live.IsVideo) continue;
                if (!Uri.TryCreate(live.Url, UriKind.Absolute, out var endereco)) continue;
                bool ehTwitch = endereco.Host is "www.twitch.tv" or "twitch.tv";
                if (!verificarTodas && !ehTwitch && live.IsOnline != false) continue;
                bool? estaOnline;
                try
                {
                    estaOnline = await ConsultarEstadoDaLiveAsync(endereco, ehTwitch, cancelamento);
                }
                catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException or JsonException)
                {
                    continue;
                }
                cancelamento.ThrowIfCancellationRequested();
                if (revisaoDoCatalogo != _revisaoDoCatalogo) return;
                if (estaOnline is null) continue;
                bool mudouDeCategoria = (live.IsOnline == false) != !estaOnline.Value;
                live.SetOnline(estaOnline.Value);
                if (!mudouDeCategoria) continue;
                live.SetAvailability(estaOnline.Value ? "Disponível" : "Fora do ar", !estaOnline.Value);
                houveMudanca = true;
                if (ehTwitch) { AtualizarResultadosDoCatalogo(); AtualizarLivesDoInicio(); houveMudanca = false; }
            }
            if (houveMudanca) { AtualizarResultadosDoCatalogo(); AtualizarLivesDoInicio(); }
            if (verificarTodas) _proximaVerificacaoCompleta = DateTimeOffset.UtcNow.AddMinutes(30);
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested) { }
        finally
        {
            _proximaVerificacaoDasLives = revisaoDoCatalogo == _revisaoDoCatalogo
                ? DateTimeOffset.UtcNow.AddMinutes(5) : DateTimeOffset.MinValue;
        }
    }

    private async Task<bool?> ConsultarEstadoDaLiveAsync(Uri endereco, bool ehTwitch, CancellationToken cancelamento)
    {
        if (ehTwitch)
        {
            using var requisicao = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
            requisicao.Headers.Add("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
            requisicao.Content = JsonContent.Create(new {
                query = "query($login:String!){user(login:$login){stream{id}}}",
                variables = new { login = endereco.AbsolutePath.Trim('/') }
            });
            using var respostaDaTwitch = await _clienteDeEstadoDasLives.SendAsync(requisicao, cancelamento).ConfigureAwait(false);
            respostaDaTwitch.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await respostaDaTwitch.Content.ReadAsStringAsync(cancelamento).ConfigureAwait(false));
            var raiz = json.RootElement;
            if (!raiz.TryGetProperty("errors", out _) && raiz.TryGetProperty("data", out var dados)
                && dados.ValueKind == JsonValueKind.Object && dados.TryGetProperty("user", out var usuario)
                && usuario.ValueKind == JsonValueKind.Object && usuario.TryGetProperty("stream", out var transmissao))
                return transmissao.ValueKind == JsonValueKind.Object;
            return null;
        }

        if (endereco.Host is "www.youtube.com" or "youtube.com")
        {
            string html = await _clienteDeEstadoDasLives.GetStringAsync(endereco, cancelamento).ConfigureAwait(false);
            return LerEstadoDoYouTube(html);
        }

        if (!endereco.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) return null;
        using var resposta = await _clienteDeEstadoDasLives.GetAsync(endereco, cancelamento).ConfigureAwait(false);
        if (resposta.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return false;
        resposta.EnsureSuccessStatusCode();
        string listaHls = await resposta.Content.ReadAsStringAsync(cancelamento).ConfigureAwait(false);
        return listaHls.StartsWith("#EXTM3U", StringComparison.Ordinal)
            ? !listaHls.Contains("#EXT-X-ENDLIST", StringComparison.Ordinal) : null;
    }

    private static bool? LerEstadoDoYouTube(string html)
    {
        const string marcador = "ytInitialPlayerResponse = ";
        int inicio = html.IndexOf(marcador, StringComparison.Ordinal);
        if (inicio < 0) return null;
        inicio += marcador.Length;
        int fim = html.IndexOf("</script>", inicio, StringComparison.OrdinalIgnoreCase);
        if (fim < inicio) return null;
        var leitor = new Utf8JsonReader(Encoding.UTF8.GetBytes(html[inicio..fim]));
        using var json = JsonDocument.ParseValue(ref leitor);
        var raiz = json.RootElement;
        if (!raiz.TryGetProperty("playabilityStatus", out var reproducao)
            || !reproducao.TryGetProperty("status", out var estado)) return null;
        if (estado.GetString() == "LIVE_STREAM_OFFLINE") return false;
        if (estado.GetString() != "OK") return null;
        if (raiz.TryGetProperty("microformat", out var formato)
            && formato.TryGetProperty("playerMicroformatRenderer", out var renderizador)
            && renderizador.TryGetProperty("liveBroadcastDetails", out var live))
            return !live.TryGetProperty("endTimestamp", out _)
                && (!live.TryGetProperty("isLiveNow", out var estaAoVivo) || estaAoVivo.ValueKind == JsonValueKind.True);
        return true;
    }
}
