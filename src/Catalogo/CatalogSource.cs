using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NaturalLifeWallpaper;

internal static class FonteDoCatalogo
{
    private static readonly Uri EnderecoBaseDoGitHub = new(
        "https://raw.githubusercontent.com/FlavioIrl/Natural_Live_Wallpaper/main/");
    private const int LimiteDeBytesDoCatalogo = 1024 * 1024;

    public static CatalogItem[] LerArquivoLocal(string caminho)
    {
        if (new FileInfo(caminho).Length > LimiteDeBytesDoCatalogo)
            throw new InvalidDataException("O catálogo excede o tamanho permitido.");
        return LerConteudo(File.ReadAllBytes(caminho));
    }

    public static async Task<(byte[] Content, CatalogItem[] Items, EntityTagHeaderValue? ETag)?> BuscarOnlineAsync(
        HttpClient cliente, EntityTagHeaderValue? etag, CancellationToken cancelamento)
    {
        using var requisicao = new HttpRequestMessage(HttpMethod.Get, new Uri(EnderecoBaseDoGitHub, "catalog.json"));
        requisicao.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (etag is not null) requisicao.Headers.IfNoneMatch.Add(etag);
        using var resposta = await cliente.SendAsync(requisicao, cancelamento).ConfigureAwait(false);
        if (resposta.StatusCode == HttpStatusCode.NotModified) return null;
        resposta.EnsureSuccessStatusCode();
        byte[] conteudo = await resposta.Content.ReadAsByteArrayAsync(cancelamento).ConfigureAwait(false);
        return (conteudo, LerConteudo(conteudo), resposta.Headers.ETag);
    }

    public static Uri? ObterEnderecoDaCapa(string? caminho) => EhCaminhoDeCapa(caminho) ? new Uri(EnderecoBaseDoGitHub, caminho!) : null;

    private static CatalogItem[] LerConteudo(byte[] conteudo)
    {
        if (conteudo.Length > LimiteDeBytesDoCatalogo)
            throw new InvalidDataException("O catálogo excede o tamanho permitido.");
        int inicio = conteudo.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var lives = JsonSerializer.Deserialize<CatalogItem[]>(conteudo.AsSpan(inicio));
        if (lives is not { Length: > 0 })
            throw new InvalidDataException("O catálogo precisa conter pelo menos uma entrada.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var live in lives)
        {
            if (live is null || string.IsNullOrWhiteSpace(live.Id) || !ids.Add(live.Id))
                throw new InvalidDataException("O catálogo tem uma entrada sem ID ou um ID duplicado.");
            if (!live.Enabled) continue;
            if (string.IsNullOrWhiteSpace(live.Name) || string.IsNullOrWhiteSpace(live.Category) ||
                !Uri.TryCreate(live.Url, UriKind.Absolute, out var endereco) ||
                endereco.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(endereco.Host) || endereco.UserInfo.Length > 0 ||
                (!string.IsNullOrWhiteSpace(live.Cover) && !EhCaminhoDeCapa(live.Cover)))
                throw new InvalidDataException($"A entrada {live.Id} tem dados inválidos.");
        }
        return lives.Where(live => live.Enabled).ToArray();
    }

    private static bool EhCaminhoDeCapa(string? caminho)
    {
        if (caminho is null || !caminho.StartsWith("Assets/", StringComparison.Ordinal)) return false;
        if (Path.GetExtension(caminho).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) return false;
        return caminho.Split('/').All(parte => parte.Length > 0 && parte is not ("." or "..") &&
            parte.All(caractere => char.IsAsciiLetterOrDigit(caractere) || caractere is '.' or '-' or '_'));
    }
}
