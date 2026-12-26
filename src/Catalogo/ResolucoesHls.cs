using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace NaturalLifeWallpaper;

internal sealed record VarianteHls(int Altura, Uri Endereco);

internal static class ResolucoesHls
{
    internal static async Task<IReadOnlyList<VarianteHls>> ConsultarAsync(
        HttpClient cliente, Uri endereco, CancellationToken cancelamento)
    {
        using var resposta = await cliente.GetAsync(endereco, cancelamento);
        resposta.EnsureSuccessStatusCode();

        string manifesto = await resposta.Content.ReadAsStringAsync(cancelamento);
        Uri enderecoBase = resposta.RequestMessage?.RequestUri ?? endereco;

        return LerVariantes(manifesto, enderecoBase);
    }

    internal static IReadOnlyList<VarianteHls> LerVariantes(
        string manifesto, Uri enderecoBase)
    {
        var variantes = new List<VarianteHls>();
        using var leitor = new StringReader(manifesto);

        while (leitor.ReadLine() is { } linha)
        {
            if (!linha.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
                continue;

            var resolucao = Regex.Match(linha, @"[:,]RESOLUTION=\d+x(\d+)(?=,|$)");
            string? caminho = leitor.ReadLine()?.Trim();

            if (!resolucao.Success ||
                !int.TryParse(resolucao.Groups[1].Value, out int altura) ||
                altura <= 0 ||
                string.IsNullOrWhiteSpace(caminho) ||
                caminho.StartsWith('#') ||
                !Uri.TryCreate(enderecoBase, caminho, out var enderecoVariante) ||
                enderecoVariante.Scheme != Uri.UriSchemeHttps)
            {
                continue;
            }

            variantes.Add(new VarianteHls(altura, enderecoVariante));
        }

        return variantes;
    }
}