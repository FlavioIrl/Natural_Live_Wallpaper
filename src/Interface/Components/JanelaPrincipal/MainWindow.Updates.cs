using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record LembreteDeAtualizacao(
        [property: JsonPropertyName("Version")] string Versao,
        [property: JsonPropertyName("RemindAfter")] DateTimeOffset LembrarDepois);
    private readonly HttpClient _clienteDeAtualizacoes = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private DateTimeOffset _proximaVerificacaoDeAtualizacoes = DateTimeOffset.UtcNow.AddSeconds(8);
    private bool _verificandoAtualizacoes;
    private AppUpdates.Release? _atualizacaoDisponivel;
    private CancellationTokenSource? _cancelamentoDoDownload;
    private bool _downloadCanceladoPeloUsuario;
    private string CaminhoDoLembreteDeAtualizacao => Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "update-reminder.json");

    private async void AoClicarEmVerificarAtualizacoes(object origem, RoutedEventArgs evento) =>
        await VerificarAtualizacoesAsync(manual: true);

    private async Task VerificarAtualizacoesAsync(bool manual = false)
    {
        if (_verificandoAtualizacoes || _cancelamentoDoDownload is not null || !_sessaoCarregada) return;
        _verificandoAtualizacoes = true;
        Configuracoes.DefinirVerificacaoDisponivel(false);
        var cancelamento = _cancelamentoDoClima.Token;
        if (manual) ExibirAvisoDeAtualizacao("Verificando atualizações…", exibirInstalacao: false);
        try
        {
            var versaoInstalada = AppUpdates.InstalledVersion;
            int buildDoWindows = Environment.OSVersion.Version.Build;
            var versaoPublicada = Environment.Is64BitOperatingSystem
                ? await AppUpdates.FindAsync(_clienteDeAtualizacoes, versaoInstalada, buildDoWindows, cancelamento) : null;
            if (cancelamento.IsCancellationRequested) return;
            _atualizacaoDisponivel = versaoPublicada;
            if (versaoPublicada is null)
            {
                if (manual) ExibirAvisoDeAtualizacao($"Nenhuma versão mais nova compatível está disponível. Versão atual {versaoInstalada}.", false);
                else Rodape.OcultarAtualizacao();
                return;
            }

            if (!manual && AtualizacaoFoiAdiada(versaoPublicada))
            {
                Rodape.OcultarAtualizacao();
                return;
            }
            ExibirAtualizacaoDisponivel(versaoPublicada);
            if (!manual && !IsVisible)
                _iconeDaBandeja.ShowBalloonTip(5000, "Atualização disponível",
                    $"A versão {versaoPublicada.Version} está disponível. Abra o aplicativo para atualizar.",
                    System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested) { }
        catch (Exception erro) when (erro is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            Trace.TraceWarning("Consulta de atualização: {0}", erro.Message);
            if (manual && !cancelamento.IsCancellationRequested)
                ExibirAvisoDeAtualizacao("Não foi possível consultar as atualizações. Tente novamente mais tarde.", false);
        }
        finally
        {
            _verificandoAtualizacoes = false;
            Configuracoes.DefinirVerificacaoDisponivel(true);
            _proximaVerificacaoDeAtualizacoes = DateTimeOffset.UtcNow.AddHours(6);
        }
    }

    private bool AtualizacaoFoiAdiada(AppUpdates.Release versaoPublicada)
    {
        try
        {
            return File.Exists(CaminhoDoLembreteDeAtualizacao) &&
                JsonSerializer.Deserialize<LembreteDeAtualizacao>(File.ReadAllText(CaminhoDoLembreteDeAtualizacao)) is { } lembrete &&
                lembrete.Versao == versaoPublicada.Version.ToString() && lembrete.LembrarDepois > DateTimeOffset.UtcNow;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Lembrete de atualização: {0}", erro.Message);
            return false;
        }
    }

    private void ExibirAtualizacaoDisponivel(AppUpdates.Release versaoPublicada) =>
        ExibirAvisoDeAtualizacao($"A versão {versaoPublicada.Version} está disponível.", true);

    private void ExibirAvisoDeAtualizacao(string mensagem, bool exibirInstalacao) => Rodape.ExibirAtualizacao(mensagem, exibirInstalacao);

    private void AoClicarEmMaisTarde(object origem, RoutedEventArgs evento)
    {
        if (_cancelamentoDoDownload is { } cancelamentoDoDownload)
        {
            _downloadCanceladoPeloUsuario = true;
            cancelamentoDoDownload.Cancel();
            return;
        }
        if (Rodape.OfereceAtualizacao && _atualizacaoDisponivel is { } versaoPublicada)
        {
            var lembrete = new LembreteDeAtualizacao(versaoPublicada.Version.ToString(), DateTimeOffset.UtcNow.AddDays(1));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CaminhoDoLembreteDeAtualizacao)!);
                File.WriteAllText(CaminhoDoLembreteDeAtualizacao, JsonSerializer.Serialize(lembrete));
            }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Não foi possível salvar o lembrete de atualização: {0}", erro.Message);
            }
        }
        Rodape.OcultarAtualizacao();
    }

    private async void AoClicarEmAtualizarAgora(object origem, RoutedEventArgs evento)
    {
        if (_atualizacaoDisponivel is not { } versaoPublicada || _cancelamentoDoDownload is not null || _verificandoAtualizacoes) return;
        string? instalador = null;
        var cancelamentoDoAplicativo = _cancelamentoDoClima.Token;
        using var cancelamentoDoDownload = CancellationTokenSource.CreateLinkedTokenSource(cancelamentoDoAplicativo);
        try
        {
            string? pastaInstalada = UpdateInstallLauncher.CurrentInstallDirectory();
            if (pastaInstalada is null)
            {
                Process.Start(new ProcessStartInfo(versaoPublicada.ReleasePage.AbsoluteUri) { UseShellExecute = true });
                ExibirAvisoDeAtualizacao("Esta cópia foi aberta fora de uma instalação. Use o instalador da página de versões.", false);
                return;
            }

            _cancelamentoDoDownload = cancelamentoDoDownload;
            _downloadCanceladoPeloUsuario = false;
            Configuracoes.DefinirVerificacaoDisponivel(false);
            cancelamentoDoDownload.CancelAfter(TimeSpan.FromMinutes(20));
            Rodape.ExibirInicioDoDownload($"Baixando a versão {versaoPublicada.Version}…");
            string pastaDoDownload = Path.Combine(Path.GetDirectoryName(_caminhoDosFavoritos)!, "updates");
            var progresso = new Progress<int>(porcentagem =>
            {
                if (ReferenceEquals(_cancelamentoDoDownload, cancelamentoDoDownload) && !cancelamentoDoDownload.IsCancellationRequested)
                    Rodape.ExibirProgressoDaAtualizacao($"Baixando a versão {versaoPublicada.Version}… {porcentagem}%");
            });
            instalador = await AppUpdates.DownloadAsync(_clienteDeAtualizacoes, versaoPublicada, pastaDoDownload, progresso, cancelamentoDoDownload.Token);
            cancelamentoDoDownload.Token.ThrowIfCancellationRequested();
            File.WriteAllText(instalador + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            Rodape.ExibirProgressoDaAtualizacao("Instalando a atualização. O aplicativo será reaberto ao terminar.");
            UpdateInstallLauncher.StartAfterExit(instalador, versaoPublicada.Sha256, pastaInstalada);
            instalador = null; // A partir daqui, o inicializador cuida do instalador verificado.
            _saidaSolicitada = true;
            Close();
        }
        catch (OperationCanceledException) when (cancelamentoDoAplicativo.IsCancellationRequested) { }
        catch (OperationCanceledException) when (_downloadCanceladoPeloUsuario)
        {
            ExibirAtualizacaoDisponivel(versaoPublicada);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidDataException
            or HttpRequestException or OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception
            or System.Security.SecurityException or ArgumentException)
        {
            Trace.TraceWarning("Atualização não instalada: {0}", erro.Message);
            ExibirAvisoDeAtualizacao("Não foi possível concluir o download ou abrir o instalador. Tente novamente.", true);
        }
        finally
        {
            _cancelamentoDoDownload = null;
            Configuracoes.DefinirVerificacaoDisponivel(true);
            if (instalador is not null) AppUpdates.RemoveDownloadedInstaller(instalador);
        }
    }
}
