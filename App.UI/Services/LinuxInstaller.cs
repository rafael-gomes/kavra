using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Kavra.Services;

/// <summary>Escolhas do assistente de instalação.</summary>
public sealed record InstallOptions(bool DesktopShortcut = false, bool StartAtLogin = false);

/// <summary>
/// Instalação por usuário no Linux, sem root: copia o próprio executável para <c>~/.local/opt/kavra</c>, cria o comando
/// <c>kavra</c> em <c>~/.local/bin</c>, a entrada no menu de aplicativos e o ícone (e, se pedido, o atalho na área de trabalho
/// e o início com a sessão). Remove as instalações antigas do mesmo programa (MeuKeepass, Kofre). Os bancos (.kdbx) e a pasta de
/// dados (<c>~/.config/Kavra</c>) nunca são tocados.
/// Tudo parte de <paramref name="home"/> e <paramref name="dataHome"/>, então os testes usam pastas temporárias.
/// </summary>
public sealed class LinuxInstaller(string home, string dataHome, string configHome)
{
    public const string AppName = "Kavra";
    private static readonly string[] LegacyNames = ["meukeepass", "kofre"];

    public static LinuxInstaller ForCurrentUser()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d ? d : Path.Combine(home, ".local", "share");
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(home, ".config");
        return new LinuxInstaller(home, data, config);
    }

    public string InstallDir => Path.Combine(home, ".local", "opt", "kavra");
    public string InstalledExe => Path.Combine(InstallDir, AppName);
    public string BinLink => Path.Combine(home, ".local", "bin", "kavra");
    public string DesktopEntry => Path.Combine(dataHome, "applications", "kavra.desktop");
    public string IconFile => Path.Combine(dataHome, "icons", "hicolor", "256x256", "apps", "kavra.png");
    public string AutostartEntry => Path.Combine(configHome, "autostart", "kavra.desktop");
    public string DesktopShortcutFile => Path.Combine(DesktopDirectory, "Kavra.desktop");

    /// <summary>Pasta "Área de trabalho" (XDG user-dirs; "Desktop" se não houver configuração).</summary>
    public string DesktopDirectory
    {
        get
        {
            try
            {
                var file = Path.Combine(configHome, "user-dirs.dirs");
                if (File.Exists(file))
                    foreach (var line in File.ReadLines(file))
                        if (line.StartsWith("XDG_DESKTOP_DIR=", StringComparison.Ordinal))
                            return line["XDG_DESKTOP_DIR=".Length..].Trim('"').Replace("$HOME", home);
            }
            catch (IOException) { }
            return Path.Combine(home, "Desktop");
        }
    }

    public bool IsInstalled => File.Exists(InstalledExe);

    /// <summary>Há restos das instalações com os nomes antigos (MeuKeepass, Kofre)?</summary>
    public bool HasLegacyInstall => LegacyNames.Any(n => Directory.Exists(LegacyDir(n)) || File.Exists(LegacyDesktop(n)));

    private string LegacyDir(string n) => Path.Combine(home, ".local", "opt", n);
    private string LegacyDesktop(string n) => Path.Combine(dataHome, "applications", n + ".desktop");

    /// <summary>
    /// Instala (ou atualiza) a partir de <paramref name="sourceExe"/>. <paramref name="icon"/> são os bytes do PNG do ícone.
    /// Se o programa instalado estiver aberto, é encerrado antes de ser trocado.
    /// </summary>
    public void Install(string sourceExe, byte[] icon, InstallOptions options)
    {
        if (!File.Exists(sourceExe)) throw new FileNotFoundException("Executável de origem não encontrado.", sourceExe);

        StopRunning();
        RemoveLegacy();

        Directory.CreateDirectory(InstallDir);
        // Rodando o próprio programa instalado (ex.: "kavra --instalar"): nada a copiar.
        var tmp = InstalledExe + ".new";
        if (!string.Equals(Path.GetFullPath(sourceExe), InstalledExe, StringComparison.Ordinal))
            File.Copy(sourceExe, tmp, overwrite: true);
        else
            File.Copy(InstalledExe, tmp, overwrite: true);
        File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                  | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                                  | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.Move(tmp, InstalledExe, overwrite: true);

        InstallExtension(sourceExe);

        Directory.CreateDirectory(Path.GetDirectoryName(IconFile)!);
        File.WriteAllBytes(IconFile, icon);

        Directory.CreateDirectory(Path.GetDirectoryName(BinLink)!);
        if (File.Exists(BinLink) || Directory.Exists(BinLink)) File.Delete(BinLink);
        File.CreateSymbolicLink(BinLink, InstalledExe);

        WriteDesktopFile(DesktopEntry, executable: false);
        if (options.DesktopShortcut) WriteDesktopFile(DesktopShortcutFile, executable: true);
        else DeleteIfExists(DesktopShortcutFile);
        if (options.StartAtLogin) WriteDesktopFile(AutostartEntry, executable: false);
        else DeleteIfExists(AutostartEntry);

        RefreshDesktopDatabases();
    }

    public string InstalledExtensionDir => Path.Combine(InstallDir, ExtensionFolderName);

    public const string ExtensionFolderName = "extensao-navegador";

    /// <summary>Copia a extensão de navegador que vem ao lado do executável de origem (se houver), trocando a versão antiga.</summary>
    private void InstallExtension(string sourceExe)
    {
        var source = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sourceExe))!, ExtensionFolderName);
        if (!Directory.Exists(source) || string.Equals(Path.GetFullPath(source), InstalledExtensionDir, StringComparison.Ordinal)) return;
        var tmp = InstalledExtensionDir + ".new";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        CopyDirectory(source, tmp);
        if (Directory.Exists(InstalledExtensionDir)) Directory.Delete(InstalledExtensionDir, recursive: true);
        Directory.Move(tmp, InstalledExtensionDir);
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), overwrite: true);
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Remove o programa, os atalhos e o ícone. Bancos e configurações ficam.</summary>
    public void Uninstall()
    {
        StopRunning();
        RemoveLegacy();
        foreach (var f in new[] { BinLink, DesktopEntry, IconFile, AutostartEntry, DesktopShortcutFile })
            DeleteIfExists(f);
        RefreshDesktopDatabases();
        // Por último: se quem remove é o próprio Kavra instalado (kavra --desinstalar), apagar o executável antes
        // de terminar o trabalho derrubaria o processo (o .NET carrega assemblies do arquivo sob demanda).
        if (Directory.Exists(InstallDir)) Directory.Delete(InstallDir, recursive: true);
    }

    private void RemoveLegacy()
    {
        foreach (var n in LegacyNames)
        {
            if (Directory.Exists(LegacyDir(n))) Directory.Delete(LegacyDir(n), recursive: true);
            DeleteIfExists(Path.Combine(home, ".local", "bin", n));
            DeleteIfExists(LegacyDesktop(n));
            DeleteIfExists(Path.Combine(dataHome, "icons", "hicolor", "256x256", "apps", n + ".png"));
            DeleteIfExists(Path.Combine(configHome, "autostart", n + ".desktop"));
        }
    }

    private void WriteDesktopFile(string path, bool executable)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Exec entre aspas: o caminho pode ter espaços (a especificação pede \" e \\ escapados).
        var exec = "\"" + InstalledExe.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var text = new StringBuilder()
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Name=Kavra\n")
            .Append("Comment=Gerenciador de senhas compatível com KeePass (KDBX)\n")
            .Append($"Exec={exec}\n")
            .Append("Icon=kavra\n")
            .Append("Terminal=false\n")
            .Append("Categories=Utility;Security;\n")
            .Append("StartupWMClass=Kavra\n")
            .ToString();
        File.WriteAllText(path, text);
        if (executable)
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                       | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Encerra o Kavra instalado se estiver aberto (senão o arquivo está em uso).</summary>
    private void StopRunning()
    {
        foreach (var p in Process.GetProcessesByName(AppName))
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.Ordinal)
                    && p.Id != Environment.ProcessId)
                    p.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally { p.Dispose(); }
        }
    }

    private void RefreshDesktopDatabases()
    {
        // Melhor esforço: faz o menu e os ícones aparecerem na hora; sem os programas, o ambiente atualiza sozinho.
        Run("update-desktop-database", Path.Combine(dataHome, "applications"));
        Run("gtk-update-icon-cache", "-q", "-t", Path.Combine(dataHome, "icons", "hicolor"));
    }

    private static void Run(string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            p?.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
