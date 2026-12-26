using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private string? _urlDaConsultaDeResolucao;
    private CancellationTokenSource? _consultaDeResolucao;
    private IReadOnlyList<VarianteHls>? _variantesHlsDaSelecao;

    private Task AtualizarResolucoesDaLiveAsync(CatalogItem? live) =>
        AtualizarResolucoesDoEnderecoAsync(live?.Url);

    private async Task AtualizarResolucoesDoEnderecoAsync(string? url, bool forcar = false)
    {
        if (!_sessaoCarregada || (!forcar && _urlDaConsultaDeResolucao == url))
            return;

        _urlDaConsultaDeResolucao = url;
        _consultaDeResolucao?.Cancel();
        _variantesHlsDaSelecao = null;

        if (url is null || (ObterEnderecoHls(url) is null && !ResolucoesDePlataforma.Suporta(url)))
        {
            Configuracoes.ExibirResolucoesDisponiveis(Enum.GetValues<VideoQuality>());
            return;
        }

        Configuracoes.ExibirResolucoesDisponiveis([]);

        using var consulta = CancellationTokenSource.CreateLinkedTokenSource(
            _cancelamentoDoClima.Token);
        _consultaDeResolucao = consulta;

        try
        {
            var (qualidades, variantes) = await ConsultarResolucoesDaFonteAsync(url, consulta.Token);
            if (consulta.IsCancellationRequested)
                return;
            _variantesHlsDaSelecao = variantes;
            Configuracoes.ExibirResolucoesDisponiveis(qualidades);
        }
        finally
        {
            if (ReferenceEquals(_consultaDeResolucao, consulta))
                _consultaDeResolucao = null;
        }
    }

    private async Task<(IReadOnlyCollection<VideoQuality> Qualidades, IReadOnlyList<VarianteHls>? Variantes)>
        ConsultarResolucoesDaFonteAsync(string url, CancellationToken cancelamento)
    {
        try
        {
            if (ObterEnderecoHls(url) is { } endereco)
            {
                var variantes = await ResolucoesHls.ConsultarAsync(_clienteDoCatalogo, endereco, cancelamento);
                return (variantes.Where(variante => ResolucaoDeVideo.AlturaValida(variante.Altura))
                    .Select(variante => ResolucaoDeVideo.DaAltura(variante.Altura)).Distinct().ToArray(), variantes);
            }

            if (ResolucoesDePlataforma.Suporta(url))
                return (await ResolucoesDePlataforma.ConsultarAsync(
                    url, Configuracoes.UsarSessaoDoFirefox, cancelamento), null);

            return (Enum.GetValues<VideoQuality>(), null);
        }
        catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException
            or IOException or Win32Exception or JsonException)
        {
            return ([], null);
        }
    }

    private Func<CancellationToken, Task<Uri?>>? ObterConsultaDaVarianteHls(
        string url, VideoQuality qualidade)
    {
        if (ResolucaoDeVideo.Altura(qualidade) is not int altura || ObterEnderecoHls(url) is not { } endereco)
            return null;

        return async cancelamento =>
        {
            try
            {
                var variantesDaSelecao = _urlDaConsultaDeResolucao == url ? _variantesHlsDaSelecao : null;
                var variantes = variantesDaSelecao ??
                    await ResolucoesHls.ConsultarAsync(_clienteDoCatalogo, endereco, cancelamento);
                return variantes.FirstOrDefault(variante => variante.Altura == altura)?.Endereco;
            }
            catch (Exception erro) when (!cancelamento.IsCancellationRequested &&
                erro is HttpRequestException or OperationCanceledException)
            {
                return null;
            }
        };
    }

    private static Uri? ObterEnderecoHls(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var endereco) &&
        endereco.Scheme == Uri.UriSchemeHttps &&
        endereco.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
            ? endereco : null;

}
