using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private const string OfflineCategory = "Lives offline";

    private readonly HttpClient _statusClient = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    private DateTimeOffset _nextStatusCheck;
    private DateTimeOffset _nextFullCheck;

    private string CategoryFor(CatalogItem item) => item.IsOnline == false ? OfflineCategory : item.Category;

    private async Task RefreshStreamStatusAsync()
    {
        _nextStatusCheck = DateTimeOffset.MaxValue;
        int catalogRevision = _catalogRevision;
        var token = _weatherLifetime.Token;
        bool full = DateTimeOffset.UtcNow >= _nextFullCheck;
        bool changed = false;
        try
        {
            foreach (var item in _items.ToArray())
            {
                token.ThrowIfCancellationRequested();
                if (item.IsVideo) continue;
                if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var uri)) continue;
                bool twitch = uri.Host is "www.twitch.tv" or "twitch.tv";
                if (!full && !twitch && item.IsOnline != false) continue;
                bool? online;
                try
                {
                    online = await ProbeStreamAsync(uri, twitch, token);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
                {
                    continue;
                }
                token.ThrowIfCancellationRequested();
                if (catalogRevision != _catalogRevision) return;
                if (online is null) continue;
                bool moved = (item.IsOnline == false) != !online.Value;
                item.SetOnline(online.Value);
                if (!moved) continue;
                item.SetAvailability(online.Value ? "Disponível" : "Fora do ar", !online.Value);
                changed = true;
                if (twitch) { RefreshGallery(); RefreshCatalog(); changed = false; }
            }
            if (changed) { RefreshGallery(); RefreshCatalog(); }
            if (full) _nextFullCheck = DateTimeOffset.UtcNow.AddMinutes(30);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _nextStatusCheck = catalogRevision == _catalogRevision
                ? DateTimeOffset.UtcNow.AddMinutes(5) : DateTimeOffset.MinValue;
        }
    }

    private async Task<bool?> ProbeStreamAsync(Uri uri, bool twitch, CancellationToken token)
    {
        if (twitch)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
            request.Headers.Add("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
            request.Content = JsonContent.Create(new {
                query = "query($login:String!){user(login:$login){stream{id}}}",
                variables = new { login = uri.AbsolutePath.Trim('/') }
            });
            using var result = await _statusClient.SendAsync(request, token).ConfigureAwait(false);
            result.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await result.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            var root = json.RootElement;
            if (!root.TryGetProperty("errors", out _) && root.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("user", out var user)
                && user.ValueKind == JsonValueKind.Object && user.TryGetProperty("stream", out var stream))
                return stream.ValueKind == JsonValueKind.Object;
            return null;
        }

        if (uri.Host is "www.youtube.com" or "youtube.com")
        {
            string html = await _statusClient.GetStringAsync(uri, token).ConfigureAwait(false);
            return ReadYouTubeStatus(html);
        }

        if (!uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) return null;
        using var response = await _statusClient.GetAsync(uri, token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return false;
        response.EnsureSuccessStatusCode();
        string playlist = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return playlist.StartsWith("#EXTM3U", StringComparison.Ordinal)
            ? !playlist.Contains("#EXT-X-ENDLIST", StringComparison.Ordinal) : null;
    }

    private static bool? ReadYouTubeStatus(string html)
    {
        const string marker = "ytInitialPlayerResponse = ";
        int start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return null;
        start += marker.Length;
        int end = html.IndexOf("</script>", start, StringComparison.OrdinalIgnoreCase);
        if (end < start) return null;
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(html[start..end]));
        using var json = JsonDocument.ParseValue(ref reader);
        var root = json.RootElement;
        if (!root.TryGetProperty("playabilityStatus", out var play)
            || !play.TryGetProperty("status", out var status)) return null;
        if (status.GetString() == "LIVE_STREAM_OFFLINE") return false;
        if (status.GetString() != "OK") return null;
        if (root.TryGetProperty("microformat", out var format)
            && format.TryGetProperty("playerMicroformatRenderer", out var renderer)
            && renderer.TryGetProperty("liveBroadcastDetails", out var live))
            return !live.TryGetProperty("endTimestamp", out _)
                && (!live.TryGetProperty("isLiveNow", out var now) || now.ValueKind == JsonValueKind.True);
        return true;
    }
}
