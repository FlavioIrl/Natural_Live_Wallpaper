using System.IO;
using Microsoft.Win32;

namespace NaturalLifeWallpaper;

internal static class InicializacaoComWindows
{
    private const string ChaveDeInicializacao = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NomeDaEntrada = "Natural Life Wallpaper";

    internal static bool EstaAtivada()
    {
        using var chave = Registry.CurrentUser.OpenSubKey(ChaveDeInicializacao);
        return chave?.GetValue(NomeDaEntrada) is string { Length: > 0 };
    }

    internal static void DefinirEstado(bool ativada)
    {
        if (!ativada)
        {
            using var chave = Registry.CurrentUser.OpenSubKey(ChaveDeInicializacao, writable: true);
            chave?.DeleteValue(NomeDaEntrada, throwOnMissingValue: false);
            return;
        }

        string executavel = Path.Combine(AppContext.BaseDirectory, "NaturalLifeWallpaper.exe");
        if (!File.Exists(executavel))
            throw new FileNotFoundException("O executável do aplicativo não foi encontrado.", executavel);
        string comando = $"\"{executavel}\"";
        if (comando.Length > 260)
            throw new IOException("O caminho do aplicativo é longo demais para a inicialização do Windows.");

        using var chaveDeExecucao = Registry.CurrentUser.CreateSubKey(ChaveDeInicializacao);
        chaveDeExecucao.SetValue(NomeDaEntrada, comando, RegistryValueKind.String);
    }
}
