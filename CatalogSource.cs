using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NaturalLifeWallpaper;

internal static class CatalogSource
{
    private static readonly Uri GitHubRoot = new(
        "https://raw.githubusercontent.com/FlavioIrl/Natural_Live_Wallpaper/main/");
    private const int MaxCatalogBytes = 1024 * 1024;

    public static CatalogItem[] ReadLocal(string path)
    {
        if (new FileInfo(path).Length > MaxCatalogBytes)
            throw new InvalidDataException("O catálogo excede o tamanho permitido.");
        return Parse(File.ReadAllBytes(path));
    }

    public static async Task<(byte[] Content, CatalogItem[] Items, EntityTagHeaderValue? ETag)?> FetchAsync(
        HttpClient client, EntityTagHeaderValue? etag, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(GitHubRoot, "catalog.json"));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (etag is not null) request.Headers.IfNoneMatch.Add(etag);
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified) return null;
        response.EnsureSuccessStatusCode();
        byte[] content = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        return (content, Parse(content), response.Headers.ETag);
    }

    public static Uri? CoverUri(string? path) => IsCoverPath(path) ? new Uri(GitHubRoot, path!) : null;

    private static CatalogItem[] Parse(byte[] content)
    {
        if (content.Length > MaxCatalogBytes)
            throw new InvalidDataException("O catálogo excede o tamanho permitido.");
        int offset = content.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var items = JsonSerializer.Deserialize<CatalogItem[]>(content.AsSpan(offset));
        if (items is not { Length: > 0 })
            throw new InvalidDataException("O catálogo precisa conter pelo menos uma entrada.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                throw new InvalidDataException("O catálogo tem uma entrada sem ID ou um ID duplicado.");
            if (!item.Enabled) continue;
            if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Category) ||
                !Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 ||
                (!string.IsNullOrWhiteSpace(item.Cover) && !IsCoverPath(item.Cover)))
                throw new InvalidDataException($"A entrada {item.Id} tem dados inválidos.");
        }
        return items.Where(item => item.Enabled).ToArray();
    }

    private static bool IsCoverPath(string? path)
    {
        if (path is null || !path.StartsWith("Assets/", StringComparison.Ordinal)) return false;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) return false;
        return path.Split('/').All(part => part.Length > 0 && part is not ("." or "..") &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'));
    }
}
