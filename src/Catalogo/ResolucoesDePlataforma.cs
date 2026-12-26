using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace NaturalLifeWallpaper;

internal static class ResolucoesDePlataforma
{
    internal static bool Suporta(string url) => YoutubeDvrStream.Supports(url) || EhTwitch(url);

    private static bool EhTwitch(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var endereco) &&
        endereco.Scheme == Uri.UriSchemeHttps &&
        endereco.Host is "twitch.tv" or "www.twitch.tv";

    internal static async Task<IReadOnlyCollection<VideoQuality>> ConsultarAsync(
        string url, bool usarSessaoDoFirefox, CancellationToken cancelamento)
    {
        var padrao = ConsultarFormatosAsync(url, usarSessaoDoFirefox, segmentosDoYouTube: false, cancelamento);
        if (!YoutubeDvrStream.Supports(url))
            return await padrao.ConfigureAwait(false);

        var segmentos = ConsultarFormatosAsync(url, usarSessaoDoFirefox, segmentosDoYouTube: true, cancelamento);
        var resultados = await Task.WhenAll(padrao, segmentos).ConfigureAwait(false);
        return resultados.SelectMany(qualidades => qualidades).ToHashSet();
    }

    private static async Task<IReadOnlyCollection<VideoQuality>> ConsultarFormatosAsync(
        string url, bool usarSessaoDoFirefox, bool segmentosDoYouTube, CancellationToken cancelamento)
    {
        try
        {
            return await ExecutarConsultaAsync(url, usarSessaoDoFirefox, segmentosDoYouTube, cancelamento)
                .ConfigureAwait(false);
        }
        catch (Exception erro) when (!cancelamento.IsCancellationRequested &&
            erro is IOException or Win32Exception or JsonException or OperationCanceledException)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyCollection<VideoQuality>> ExecutarConsultaAsync(
        string url, bool usarSessaoDoFirefox, bool segmentosDoYouTube, CancellationToken cancelamento)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(cancelamento);
        prazo.CancelAfter(TimeSpan.FromSeconds(15));
        var configuracao = new ProcessStartInfo("yt-dlp.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (usarSessaoDoFirefox && YoutubeDvrStream.Supports(url))
        {
            configuracao.ArgumentList.Add("--cookies-from-browser");
            configuracao.ArgumentList.Add("firefox");
        }
        if (segmentosDoYouTube) configuracao.ArgumentList.Add("--live-from-start");
        foreach (var argumento in new[] { "--ignore-config", "--no-playlist", "--no-warnings",
                     "--skip-download", "--js-runtimes", "node", "--print",
                     "%(formats.:.{height,vcodec,protocol,ext,target_duration})j", "--", url })
            configuracao.ArgumentList.Add(argumento);

        prazo.Token.ThrowIfCancellationRequested();
        using var processo = Process.Start(configuracao) ?? throw new IOException("Não foi possível consultar os formatos da live.");
        try
        {
            var saida = processo.StandardOutput.ReadToEndAsync(prazo.Token);
            var erros = processo.StandardError.ReadToEndAsync(prazo.Token);
            await Task.WhenAll(saida, erros, processo.WaitForExitAsync(prazo.Token)).ConfigureAwait(false);
            return processo.ExitCode == 0
                ? LerResolucoes(await saida.ConfigureAwait(false), segmentosDoYouTube) : [];
        }
        finally
        {
            if (!processo.HasExited)
            {
                try { processo.Kill(entireProcessTree: true); }
                catch (Exception erro) when (erro is InvalidOperationException or Win32Exception) { }
            }
        }
    }

    private static IReadOnlyCollection<VideoQuality> LerResolucoes(string formatos, bool segmentosDoYouTube)
    {
        using var json = JsonDocument.Parse(formatos);
        var resolucoes = new HashSet<VideoQuality>();
        if (json.RootElement.ValueKind != JsonValueKind.Array) return resolucoes;
        foreach (var formato in json.RootElement.EnumerateArray())
        {
            if (formato.ValueKind == JsonValueKind.Object &&
                formato.TryGetProperty("height", out var altura) && altura.ValueKind == JsonValueKind.Number &&
                altura.TryGetInt32(out var pixels) && ResolucaoDeVideo.AlturaValida(pixels) &&
                (!formato.TryGetProperty("vcodec", out var codec) ||
                    codec.ValueKind != JsonValueKind.String || codec.GetString() != "none") &&
                (!segmentosDoYouTube || (pixels is 1440 or 2160 && TemSegmentosCompativeis(formato))))
                resolucoes.Add(ResolucaoDeVideo.DaAltura(pixels));
        }
        return resolucoes;
    }

    private static bool TemSegmentosCompativeis(JsonElement formato) =>
        formato.TryGetProperty("protocol", out var protocolo) && protocolo.ValueKind == JsonValueKind.String &&
        protocolo.ValueEquals("http_dash_segments_generator") &&
        formato.TryGetProperty("ext", out var extensao) && extensao.ValueKind == JsonValueKind.String &&
        extensao.ValueEquals("webm") &&
        formato.TryGetProperty("target_duration", out var duracao) && duracao.ValueKind == JsonValueKind.Number &&
        duracao.TryGetDouble(out var segundos) && segundos is >= 1 and <= 30;
}
