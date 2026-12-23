using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record UpdateReminder(string Version, DateTimeOffset RemindAfter);
    private readonly HttpClient _updateClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private DateTimeOffset _nextUpdateCheck = DateTimeOffset.UtcNow.AddSeconds(8);
    private bool _checkingUpdates;
    private AppUpdates.Release? _availableUpdate;
    private CancellationTokenSource? _updateDownload;
    private bool _updateCanceledByUser;
    private string UpdateReminderPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "update-reminder.json");

    private async Task CheckForUpdatesAsync(bool manual = false)
    {
        if (_checkingUpdates || _updateDownload is not null || !_sessionLoaded) return;
        _checkingUpdates = true;
        var token = _weatherLifetime.Token;
        if (manual) ShowUpdateBanner("Verificando atualizações…", showInstall: false);
        try
        {
            var installed = AppUpdates.InstalledVersion;
            int windowsBuild = Environment.OSVersion.Version.Build;
            var release = Environment.Is64BitOperatingSystem
                ? await AppUpdates.FindAsync(_updateClient, installed, windowsBuild, token) : null;
            if (token.IsCancellationRequested) return;
            _availableUpdate = release;
            if (release is null)
            {
                if (manual) ShowUpdateBanner($"Nenhuma versão mais nova compatível está disponível. Versão atual {installed}.", false);
                else AppUpdateBanner.Visibility = Visibility.Collapsed;
                return;
            }

            if (!manual && IsUpdatePostponed(release))
            {
                AppUpdateBanner.Visibility = Visibility.Collapsed;
                return;
            }
            ShowAvailableUpdate(release);
            if (!manual && !IsVisible)
                _trayIcon.ShowBalloonTip(5000, "Atualização disponível",
                    $"A versão {release.Version} está disponível. Abra o aplicativo para atualizar.",
                    System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            Trace.TraceWarning("Consulta de atualização: {0}", error.Message);
            if (manual && !token.IsCancellationRequested)
                ShowUpdateBanner("Não foi possível consultar as atualizações. Tente novamente mais tarde.", false);
        }
        finally
        {
            _checkingUpdates = false;
            _nextUpdateCheck = DateTimeOffset.UtcNow.AddHours(6);
        }
    }

    private bool IsUpdatePostponed(AppUpdates.Release release)
    {
        try
        {
            return File.Exists(UpdateReminderPath) &&
                JsonSerializer.Deserialize<UpdateReminder>(File.ReadAllText(UpdateReminderPath)) is { } reminder &&
                reminder.Version == release.Version.ToString() && reminder.RemindAfter > DateTimeOffset.UtcNow;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Lembrete de atualização: {0}", error.Message);
            return false;
        }
    }

    private void ShowAvailableUpdate(AppUpdates.Release release) =>
        ShowUpdateBanner($"A versão {release.Version} está disponível.", true);

    private void ShowUpdateBanner(string message, bool showInstall)
    {
        AppUpdateText.Text = message;
        AppUpdateInstall.IsEnabled = true;
        AppUpdateInstall.Visibility = showInstall ? Visibility.Visible : Visibility.Collapsed;
        AppUpdateLater.Content = showInstall ? "Mais tarde" : "Fechar";
        AppUpdateBanner.Visibility = Visibility.Visible;
    }

    private void AppUpdateLater_Click(object sender, RoutedEventArgs e)
    {
        if (_updateDownload is { } download)
        {
            _updateCanceledByUser = true;
            download.Cancel();
            return;
        }
        if (AppUpdateInstall.Visibility == Visibility.Visible && _availableUpdate is { } release)
        {
            var reminder = new UpdateReminder(release.Version.ToString(), DateTimeOffset.UtcNow.AddDays(1));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UpdateReminderPath)!);
                File.WriteAllText(UpdateReminderPath, JsonSerializer.Serialize(reminder));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Não foi possível salvar o lembrete de atualização: {0}", error.Message);
            }
        }
        AppUpdateBanner.Visibility = Visibility.Collapsed;
    }

    private async void AppUpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is not { } release || _updateDownload is not null || _checkingUpdates) return;
        string? installer = null;
        var lifetime = _weatherLifetime.Token;
        using var download = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        try
        {
            string? installedIn = UpdateInstallLauncher.CurrentInstallDirectory();
            if (installedIn is null)
            {
                Process.Start(new ProcessStartInfo(release.ReleasePage.AbsoluteUri) { UseShellExecute = true });
                ShowUpdateBanner("Esta cópia foi aberta fora de uma instalação. Use o instalador da página de versões.", false);
                return;
            }

            _updateDownload = download;
            _updateCanceledByUser = false;
            download.CancelAfter(TimeSpan.FromMinutes(20));
            AppUpdateInstall.IsEnabled = false;
            AppUpdateLater.Content = "Cancelar download";
            AppUpdateText.Text = $"Baixando a versão {release.Version}…";
            string directory = Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "updates");
            var progress = new Progress<int>(percent =>
            {
                if (ReferenceEquals(_updateDownload, download) && !download.IsCancellationRequested)
                    AppUpdateText.Text = $"Baixando a versão {release.Version}… {percent}%";
            });
            installer = await AppUpdates.DownloadAsync(_updateClient, release, directory, progress, download.Token);
            download.Token.ThrowIfCancellationRequested();
            File.WriteAllText(installer + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            AppUpdateText.Text = "Instalando a atualização. O aplicativo será reaberto ao terminar.";
            UpdateInstallLauncher.StartAfterExit(installer, release.Sha256, installedIn);
            installer = null; // The launcher now owns the verified installer.
            _exitRequested = true;
            Close();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException) when (_updateCanceledByUser)
        {
            ShowAvailableUpdate(release);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or HttpRequestException or OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception
            or System.Security.SecurityException or ArgumentException)
        {
            Trace.TraceWarning("Atualização não instalada: {0}", error.Message);
            ShowUpdateBanner("Não foi possível concluir o download ou abrir o instalador. Tente novamente.", true);
        }
        finally
        {
            _updateDownload = null;
            if (installer is not null) AppUpdates.RemoveDownloadedInstaller(installer);
        }
    }
}
