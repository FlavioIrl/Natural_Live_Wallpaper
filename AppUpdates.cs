using System.Buffers;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace NaturalLifeWallpaper;

internal static class AppUpdates
{
    private const string Repository = "FlavioIrl/Natural_Live_Wallpaper";
    private const long MaxInstallerSize = 1024L * 1024 * 1024;
    private static readonly Uri ReleasesApi = new($"https://api.github.com/repos/{Repository}/releases?per_page=30");
    internal sealed record Release(Version Version, Uri InstallerUrl, Uri ReleasePage, string Sha256, long Size);

    internal static Version InstalledVersion =>
        typeof(Program).Assembly.GetName().Version is { } version
            ? new Version(version.Major, version.Minor, Math.Max(0, version.Build))
            : new Version(0, 0, 0);

    internal static async Task<Release?> FindAsync(HttpClient client, Version installed, int windowsBuild,
        CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.UserAgent.ParseAdd($"NaturalLifeWallpaper/{installed}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        return SelectRelease(json.RootElement, installed, windowsBuild);
    }

    internal static Release? SelectRelease(JsonElement releases, Version installed, int windowsBuild)
    {
        if (releases.ValueKind != JsonValueKind.Array || windowsBuild < 19045) return null;
        string target = windowsBuild >= 22000 ? "win11" : "win10";
        Release? best = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object ||
                !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                ReadString(release, "tag_name") is not { Length: > 1 } tag || tag[0] != 'v' ||
                !Version.TryParse(tag[1..], out var version) || version.Build < 0 || version.Revision != -1 ||
                tag != $"v{version}" || version <= installed || (best is not null && version <= best.Version) ||
                !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                continue;

            string fileName = $"NaturalLifeWallpaper-{version}-{target}-x64.exe";
            string releasePath = $"https://github.com/{Repository}/releases";
            string expectedUrl = $"{releasePath}/download/{tag}/{fileName}";
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object ||
                    ReadString(asset, "name") != fileName || ReadString(asset, "state") != "uploaded" ||
                    ReadString(asset, "browser_download_url") != expectedUrl ||
                    ReadString(asset, "digest") is not { Length: 71 } digest ||
                    !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                    !digest[7..].All(char.IsAsciiHexDigit) ||
                    !asset.TryGetProperty("size", out var sizeJson) || sizeJson.ValueKind != JsonValueKind.Number ||
                    !sizeJson.TryGetInt64(out long size) || size is <= 0 or > MaxInstallerSize)
                    continue;

                best = new Release(version, new Uri(expectedUrl), new Uri($"{releasePath}/tag/{tag}"), digest[7..], size);
                break;
            }
        }
        return best;
    }

    private static string? ReadString(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static async Task<string> DownloadAsync(HttpClient client, Release release, string directory,
        IProgress<int> progress, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        var pending = Path.Combine(directory, "installer-" + Guid.NewGuid().ToString("N") + ".exe");
        bool verified = false;
        try
        {
            using var response = await OpenInstallerAsync(client, release.InstallerUrl, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var destination = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long received = 0;
                int lastProgress = -1;
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, 65536), token).ConfigureAwait(false)) != 0)
                {
                    received += read;
                    if (received > release.Size) throw new InvalidDataException("O instalador excede o tamanho publicado.");
                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    int percent = (int)(received * 100 / release.Size);
                    if (percent != lastProgress) progress.Report(lastProgress = percent);
                }
                if (received != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O instalador não corresponde ao arquivo publicado no GitHub.");
                await destination.FlushAsync(token).ConfigureAwait(false);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            verified = true;
            return pending;
        }
        finally
        {
            if (!verified) RemoveDownloadedInstaller(pending);
        }
    }

    private static async Task<HttpResponseMessage> OpenInstallerAsync(HttpClient client, Uri url, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 3; redirects++)
        {
            if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                url.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("O instalador foi redirecionado para um endereço inesperado.");

            var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
            {
                if (response.Headers.Location is not { } location)
                    throw new InvalidDataException("O GitHub não informou o endereço do instalador.");
                url = location.IsAbsoluteUri ? location : new Uri(url, location);
            }
        }
        throw new InvalidDataException("O download do instalador teve redirecionamentos demais.");
    }

    internal static void RemoveDownloadedInstaller(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
