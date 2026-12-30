using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;

namespace NaturalLifeWallpaper;

internal sealed class YoutubeDvrStream : IDisposable
{
    private const int BlockSeconds = 15;
    private const int PrefetchSeconds = 10;
    private readonly string _dashFormat;
    private const string DashFormat = "bv*[ext=webm][protocol=http_dash_segments_generator]";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly record struct Source(Uri Url, string FormatId, double SegmentSeconds);
    private readonly TimeOnly? _horarioLocal;
    private readonly TimeZoneInfo _fusoDaLive;
    private readonly DateTimeOffset? _retomarDoHistorico;
    private long _inicioUnixMs;
    private readonly string _videoUrl;
    private readonly bool _useFirefoxSession;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _stream;

    public string Address { get; }
    public bool HasEnded => _stream.IsCompleted;
    public DateTimeOffset? InicioDoTrecho
    {
        get
        {
            long instante = Interlocked.Read(ref _inicioUnixMs);
            return instante > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(instante) : null;
        }
    }

    public static bool Supports(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host == "www.youtube.com" && uri.AbsolutePath == "/watch";

    public YoutubeDvrStream(string videoUrl, VideoQuality quality, bool useFirefoxSession,
        TimeOnly? horarioLocal = null, TimeZoneInfo? fusoDaLive = null, DateTimeOffset? retomarDoHistorico = null)
    {
        _dashFormat = horarioLocal.HasValue
            ? $"{DashFormat}[height<={ResolucaoDeVideo.Altura(quality) ?? 1080}]"
            : $"{DashFormat}[height={ResolucaoDeVideo.Altura(quality)}]";
        _horarioLocal = horarioLocal;
        _fusoDaLive = fusoDaLive ?? TimeZoneInfo.Local;
        _retomarDoHistorico = retomarDoHistorico;
        _videoUrl = videoUrl;
        _useFirefoxSession = useFirefoxSession;
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/live.webm";
        _stream = ServeAsync(_stop.Token);
    }

    private async Task ServeAsync(CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var blocks = Channel.CreateBounded<byte[][]>(1);
        Task? producer = null;
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            using var connection = client.GetStream();
            using var request = new StreamReader(connection, leaveOpen: true);
            string? line = await request.ReadLineAsync(token).ConfigureAwait(false);
            if (line?.StartsWith("GET /live.webm ", StringComparison.Ordinal) != true) return;
            while (!string.IsNullOrEmpty(await request.ReadLineAsync(token).ConfigureAwait(false))) { }
            producer = ProduceAsync(blocks.Writer, lifetime.Token);
            await connection.WriteAsync(
                "HTTP/1.0 200 OK\r\nContent-Type: video/webm\r\nConnection: close\r\n\r\n"u8.ToArray(), token)
                .ConfigureAwait(false);

            await foreach (var block in blocks.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                foreach (byte[] segment in block)
                    await connection.WriteAsync(segment, token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
                Trace.TraceWarning("YouTube DASH: a conexão local foi interrompida.");
        }
        finally
        {
            lifetime.Cancel();
            if (producer is not null) await producer.ConfigureAwait(false);
            while (blocks.Reader.TryRead(out _)) { }
            _listener.Stop();
        }
    }

    private async Task ProduceAsync(ChannelWriter<byte[][]> writer, CancellationToken token)
    {
        try
        {
            var source = await ResolveAsync(_dashFormat, token).ConfigureAwait(false);
            int blockSize = Math.Max(1, (int)Math.Round(BlockSeconds / source.SegmentSeconds));
            double blockDuration = blockSize * source.SegmentSeconds;
            // Leave room to fetch a full block while YouTube publishes new segments.
            int delaySegments = blockSize + (int)Math.Ceiling(PrefetchSeconds / source.SegmentSeconds);
            var (ultimoSegmento, instanteDoIndice) = await GetHeadAsync(source.Url, token).ConfigureAwait(false);
            int sequence = Math.Max(0, ultimoSegmento - delaySegments);
            DateTimeOffset? inicioDoTrecho = null;
            if (_horarioLocal is { } horario)
            {
                if (instanteDoIndice is not { } agora)
                    throw new IOException("O YouTube não informou o horário do índice.");
                var inicio = _retomarDoHistorico ?? ObterUltimaOcorrencia(horario, _fusoDaLive, agora);
                double distancia = (agora - inicio).TotalSeconds / source.SegmentSeconds;
                if (distancia > ultimoSegmento)
                    throw new IOException("O horário solicitado é anterior à transmissão.");
                sequence = Math.Min(sequence, ultimoSegmento - (int)Math.Max(0, Math.Round(distancia)));
                inicioDoTrecho = agora.AddSeconds((sequence - ultimoSegmento) * source.SegmentSeconds);
            }
            var playback = new Stopwatch();
            int blockIndex = 0;
            while (await writer.WaitToWriteAsync(token).ConfigureAwait(false))
            {
                byte[][] block;
                try
                {
                    block = await FetchBlockAsync(source.Url, sequence, blockSize, token).ConfigureAwait(false);
                }
                catch (Exception error) when (!token.IsCancellationRequested &&
                    error is HttpRequestException or IOException or OperationCanceledException)
                {
                    // YouTube's source URLs expire. Retry from the same segment with a fresh URL.
                    var renewed = await ResolveAsync($"{_dashFormat}[format_id={source.FormatId}]", token).ConfigureAwait(false);
                    if (renewed.SegmentSeconds != source.SegmentSeconds)
                        throw new IOException("A duração dos segmentos mudou.");
                    source = renewed;
                    block = await FetchBlockAsync(source.Url, sequence, blockSize, token).ConfigureAwait(false);
                }
                var wait = TimeSpan.FromSeconds(blockDuration * blockIndex - PrefetchSeconds) - playback.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, token).ConfigureAwait(false);
                if (blockIndex == 0 && inicioDoTrecho is { } inicioConfirmado)
                    Interlocked.Exchange(ref _inicioUnixMs, inicioConfirmado.ToUnixTimeMilliseconds());
                await writer.WriteAsync(block, token).ConfigureAwait(false);
                if (blockIndex == 0) playback.Start();
                blockIndex++;
                sequence += blockSize;
            }
        }
        catch (Exception error) when (error is IOException or Win32Exception or HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!token.IsCancellationRequested)
                Trace.TraceWarning("YouTube DASH: falha ao buscar segmentos ({0}).", error.GetType().Name);
        }
        finally { writer.TryComplete(); }
    }

    private async Task<Source> ResolveAsync(string format, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var info = new ProcessStartInfo("yt-dlp.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        };
        if (_useFirefoxSession)
        {
            info.ArgumentList.Add("--cookies-from-browser");
            info.ArgumentList.Add("firefox");
        }
        foreach (string arg in new[] { "--ignore-config", "--no-playlist", "--no-warnings", "--js-runtimes", "node",
                     "--live-from-start", "--format-sort-force", "-S", "height,fps", "-f", format,
                     "--print", "%(.{url,target_duration,is_live,format_id})j", "--", _videoUrl })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o yt-dlp.");
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new IOException("Não há faixa DASH compatível.");
            using var data = JsonDocument.Parse(output);
            var infoJson = data.RootElement;
            if (infoJson.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True &&
                infoJson.TryGetProperty("url", out var link) && link.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(link.GetString(), UriKind.Absolute, out var source) &&
                source.Scheme == Uri.UriSchemeHttps && source.Host.EndsWith(".googlevideo.com", StringComparison.OrdinalIgnoreCase) &&
                infoJson.TryGetProperty("target_duration", out var duration) && duration.ValueKind == JsonValueKind.Number &&
                duration.TryGetDouble(out double seconds) && seconds is >= 1 and <= 30 &&
                infoJson.TryGetProperty("format_id", out var id) && id.ValueKind == JsonValueKind.String &&
                id.GetString() is { Length: > 0 } formatId && formatId.All(char.IsAsciiDigit))
                return new Source(source, formatId, seconds);
            throw new IOException("A transmissão não oferece segmentos compatíveis.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
        }
    }

    private static DateTimeOffset ObterUltimaOcorrencia(TimeOnly horario, TimeZoneInfo fuso, DateTimeOffset agora)
    {
        var dataLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(agora, fuso).DateTime);
        for (int dias = 0; dias < 3; dias++)
        {
            var dataEHora = dataLocal.AddDays(-dias).ToDateTime(horario);
            if (fuso.IsInvalidTime(dataEHora))
                continue;

            TimeSpan[] offsets = fuso.IsAmbiguousTime(dataEHora) ? fuso.GetAmbiguousTimeOffsets(dataEHora)
                : [fuso.GetUtcOffset(dataEHora)];
            foreach (TimeSpan offset in offsets.Order())
            {
                var inicio = new DateTimeOffset(dataEHora, offset);
                if (inicio <= agora) return inicio;
            }
        }
        throw new IOException("Não foi possível determinar a data e hora do trecho.");
    }

    private static async Task<(int Segmento, DateTimeOffset? Instante)> GetHeadAsync(Uri source, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, source);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        DateTimeOffset? instante = response.Headers.Date;
        if (response.Headers.TryGetValues("X-Walltime-Ms", out var instantes) &&
            long.TryParse(instantes.FirstOrDefault(), CultureInfo.InvariantCulture, out long milissegundos) &&
            milissegundos is > 0 and <= 253402300799999L)
            instante = DateTimeOffset.FromUnixTimeMilliseconds(milissegundos);
        if (response.Headers.TryGetValues("X-Head-Seqnum", out var values) &&
            int.TryParse(values.FirstOrDefault(), CultureInfo.InvariantCulture, out int sequence))
            return (sequence, instante);
        throw new IOException("O YouTube não informou o segmento ao vivo.");
    }

    private static async Task<byte[][]> FetchBlockAsync(Uri source, int sequence, int count, CancellationToken token)
    {
        var block = new byte[count][];
        await Parallel.ForEachAsync(Enumerable.Range(0, count),
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = token },
            async (index, cancellation) =>
            {
                var segment = new UriBuilder(source) { Query = source.Query.TrimStart('?') +
                    "&sq=" + (sequence + index).ToString(CultureInfo.InvariantCulture) };
                var bytes = await ReadSegmentAsync(segment.Uri, cancellation).ConfigureAwait(false);
                if (bytes.Length < 4 || bytes[0] != 0x1a || bytes[1] != 0x45 || bytes[2] != 0xdf || bytes[3] != 0xa3)
                    throw new IOException("O segmento recebido não é WebM.");
                block[index] = bytes;
            }).ConfigureAwait(false);
        return block;
    }

    private static async Task<byte[]> ReadSegmentAsync(Uri url, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Http.Timeout);
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is not long length)
            return await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
        if (length < 4 || length > Array.MaxLength)
            throw new IOException("Tamanho inválido para o segmento WebM.");

        var bytes = GC.AllocateUninitializedArray<byte>((int)length);
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        await stream.ReadExactlyAsync(bytes, deadline.Token).ConfigureAwait(false);
        return bytes;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _ = _stream.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
