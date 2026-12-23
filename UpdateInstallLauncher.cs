using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace NaturalLifeWallpaper;

internal static class UpdateInstallLauncher
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NaturalLifeWallpaper_is1";

    internal static string? CurrentInstallDirectory()
    {
        string current = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
            using var key = root.OpenSubKey(UninstallKey);
            foreach (string value in new[] { "InstallLocation", "Inno Setup: App Path" })
            {
                if (key?.GetValue(value) is string folder && Path.IsPathFullyQualified(folder) &&
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).Equals(current, StringComparison.OrdinalIgnoreCase))
                    return current;
            }
        }
        return null;
    }

    internal static void StartAfterExit(string installer, string sha256, string installDirectory)
    {
        using var helper = Process.Start(CreateLaunchInfo(installer, sha256, installDirectory))
            ?? throw new InvalidOperationException("Não foi possível preparar o instalador.");
    }

    internal static ProcessStartInfo CreateLaunchInfo(string installer, string sha256, string installDirectory)
    {
        // The launcher must live outside the installation that Inno Setup will replace.
        const string script = """
            $ErrorActionPreference = 'Stop'
            $folder = $env:NLW_INSTALL_DIR
            $setup = $env:NLW_INSTALLER
            $app = Join-Path $folder 'NaturalLifeWallpaper.exe'
            $log = Join-Path (Split-Path -Parent $setup) 'update-install.log'
            $canRestart = $false
            try {
                $running = Get-Process -Id ([int]$env:NLW_PROCESS_ID) -ErrorAction SilentlyContinue
                if ($null -ne $running -and -not $running.WaitForExit(30000)) {
                    throw 'O aplicativo ainda está em execução.'
                }
                $canRestart = $true
                $sha = [Security.Cryptography.SHA256]::Create()
                $contents = [IO.File]::OpenRead($setup)
                try {
                    $digest = [BitConverter]::ToString($sha.ComputeHash($contents)).Replace('-', '')
                } finally {
                    $contents.Dispose()
                    $sha.Dispose()
                }
                if ($digest -ne $env:NLW_INSTALLER_HASH) {
                    throw 'A verificação final do instalador falhou.'
                }
                $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /SP- /NORESTART /RESTARTEXITCODE=3010 /NORESTARTAPPLICATIONS /DIR="' + $folder + '"'
                $result = Start-Process -FilePath $setup -ArgumentList $arguments -Wait -PassThru
                if ($result.ExitCode -eq 3010) {
                    $canRestart = $false
                    Add-Type -AssemblyName PresentationFramework
                    [System.Windows.MessageBox]::Show(
                        'Reinicie o Windows para concluir a atualização e depois abra o aplicativo.',
                        'Natural Life Wallpaper') | Out-Null
                } elseif ($result.ExitCode -ne 0) {
                    throw "O instalador terminou com o código $($result.ExitCode)."
                }
            } catch {
                try {
                    [IO.File]::WriteAllText($log, $_.Exception.Message)
                } catch { }
                Add-Type -AssemblyName PresentationFramework
                [System.Windows.MessageBox]::Show(
                    'Não foi possível concluir a atualização. Tente novamente mais tarde.',
                    'Natural Life Wallpaper') | Out-Null
            } finally {
                Remove-Item -LiteralPath $setup -ErrorAction SilentlyContinue
                if ($canRestart -and (Test-Path -LiteralPath $app -PathType Leaf)) {
                    Start-Process -FilePath $app -WorkingDirectory $folder
                }
            }
            """;
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
                     Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            info.ArgumentList.Add(argument);
        info.Environment["NLW_PROCESS_ID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        info.Environment["NLW_INSTALLER"] = installer;
        info.Environment["NLW_INSTALLER_HASH"] = sha256;
        info.Environment["NLW_INSTALL_DIR"] = installDirectory;
        return info;
    }
}
