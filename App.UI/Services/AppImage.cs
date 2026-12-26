using System;
using System.IO;

namespace Kavra.Services;

/// <summary>
/// AppImage (Linux): o programa roda de uma pasta temporária, montada a cada abertura, então o caminho do processo não serve
/// para nada que precise durar (manifesto do navegador, pasta da extensão). O arquivo de verdade vem na variável
/// <c>APPIMAGE</c>, que só vale se o processo estiver mesmo dentro de <c>APPDIR</c>: um Kavra comum aberto a partir de outro
/// AppImage (um terminal, por exemplo) herda as variáveis dele.
/// </summary>
public static class AppImage
{
    /// <summary>Caminho do arquivo .AppImage em uso; null fora de um AppImage.</summary>
    public static string? Current { get; } = OperatingSystem.IsLinux()
        ? Resolve(Environment.GetEnvironmentVariable("APPIMAGE"), Environment.GetEnvironmentVariable("APPDIR"), Environment.ProcessPath)
        : null;

    /// <summary>Caminho que continua valendo depois de fechar o app: o .AppImage ou o próprio executável.</summary>
    public static string? ExecutablePath => Current ?? Environment.ProcessPath;

    public static string? Resolve(string? appImage, string? appDir, string? processPath)
    {
        if (string.IsNullOrEmpty(appImage) || string.IsNullOrEmpty(appDir) || string.IsNullOrEmpty(processPath)) return null;
        if (!Path.IsPathRooted(appImage) || !Path.IsPathRooted(appDir)) return null;
        return processPath.StartsWith(appDir.TrimEnd('/') + "/", StringComparison.Ordinal) ? appImage : null;
    }
}
