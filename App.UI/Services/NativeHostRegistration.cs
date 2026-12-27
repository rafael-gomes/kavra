using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Vault.Core.Browser;

namespace Kavra.Services;

/// <summary>
/// Registra o host nativo da extensão (Native Messaging) para o usuário atual, sem precisar de administrador.
/// O manifesto aponta para um pequeno script que reabre o próprio executável do Kavra com <c>--native-host</c>
/// (o manifesto não aceita argumentos). Linux e macOS: manifestos nas pastas de cada navegador que existir; Windows: chaves em
/// HKCU. Remover desfaz tudo o que foi criado, menos a cópia da extensão (o navegador ainda pode estar usando a pasta).
/// <paramref name="extensionSource"/>: só no AppImage, a pasta da extensão dentro dele, que some ao fechar o app; é copiada
/// para a pasta de dados para o navegador poder carregá-la. <paramref name="extensionDir"/>: a pasta da extensão que veio com o
/// programa, copiada para dentro da pasta de cada navegador em Flatpak (ver <see cref="Sandboxed"/>).
/// </summary>
public sealed class NativeHostRegistration(string homeDir, string dataDir, string exePath, bool windows, bool mac = false,
    string? extensionSource = null, string? extensionDir = null)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static NativeHostRegistration ForCurrentUser()
    {
        var bundled = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, LinuxInstaller.ExtensionFolderName);
        return new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Vault.Core.AppPaths.DataDirectory,
            AppImage.ExecutablePath ?? "Kavra", OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(),
            AppImage.Current is null ? null : bundled, bundled);
    }

    /// <summary>Onde fica a cópia da extensão quando o Kavra roda de um AppImage.</summary>
    public static string ExtensionCopy(string dataDir) => Path.Combine(dataDir, LinuxInstaller.ExtensionFolderName);

    public BrowserHostRegistrar AsRegistrar() => new(Register, Unregister, Sandboxed);

    private string ScriptPath => Path.Combine(dataDir, windows ? "native-host.cmd" : "native-host.sh");
    private string ChromeManifest => Path.Combine(dataDir, "native-host-chrome.json");
    private string FirefoxManifest => Path.Combine(dataDir, "native-host-firefox.json");

    // Pasta do manifesto (Linux e macOS): só onde o navegador existe (a pasta-mãe da configuração).
    private IEnumerable<(string Root, string Dir, bool Firefox)> UnixTargets()
    {
        if (mac)
        {
            string M(string rel) => Path.Combine(homeDir, "Library", "Application Support", rel);
            yield return (M("Google/Chrome"), M("Google/Chrome/NativeMessagingHosts"), false);
            yield return (M("Chromium"), M("Chromium/NativeMessagingHosts"), false);
            yield return (M("BraveSoftware/Brave-Browser"), M("BraveSoftware/Brave-Browser/NativeMessagingHosts"), false);
            yield return (M("Microsoft Edge"), M("Microsoft Edge/NativeMessagingHosts"), false);
            yield return (M("Vivaldi"), M("Vivaldi/NativeMessagingHosts"), false);
            yield return (M("Firefox"), M("Mozilla/NativeMessagingHosts"), true);
            yield break;
        }
        string C(string rel) => Path.Combine(homeDir, ".config", rel);
        yield return (C("google-chrome"), C("google-chrome/NativeMessagingHosts"), false);
        yield return (C("chromium"), C("chromium/NativeMessagingHosts"), false);
        yield return (C("BraveSoftware/Brave-Browser"), C("BraveSoftware/Brave-Browser/NativeMessagingHosts"), false);
        yield return (C("microsoft-edge"), C("microsoft-edge/NativeMessagingHosts"), false);
        yield return (C("vivaldi"), C("vivaldi/NativeMessagingHosts"), false);
        // O Firefox recente guarda o perfil em ~/.config/mozilla, mas continua lendo os manifestos em ~/.mozilla (forçado no
        // nsXREDirProvider). Criar só esta pasta não o faz voltar ao perfil antigo: ele procura ~/.mozilla/firefox.
        var mozilla = Path.Combine(homeDir, ".mozilla");
        yield return (Directory.Exists(mozilla) ? mozilla : C("mozilla"), Path.Combine(mozilla, "native-messaging-hosts"), true);
    }

    // Navegadores da família do Chrome em Flatpak: ID e pasta de configuração, relativa a ~/.var/app/ID/config.
    private static readonly (string Name, string Id, string Config)[] Flatpaks =
    [
        ("Chrome", "com.google.Chrome", "google-chrome"), ("Chromium", "org.chromium.Chromium", "chromium"),
        ("Brave", "com.brave.Browser", "BraveSoftware/Brave-Browser"), ("Edge", "com.microsoft.Edge", "microsoft-edge"),
        ("Vivaldi", "com.vivaldi.Vivaldi", "vivaldi"),
    ];

    private string FlatpakRoot(string id) => Path.Combine(homeDir, ".var", "app", id);
    private string FlatpakData(string id) => Path.Combine(FlatpakRoot(id), "data", "Kavra");
    private const string RelayName = "native-host.py";

    /// <summary>
    /// Navegadores em Flatpak já preparados. O isolamento fica como está: nenhuma permissão é acrescentada, porque o navegador
    /// já enxerga a própria pasta, e é nela que ficam o socket, a ponte e a cópia da extensão.
    /// </summary>
    public IReadOnlyList<SandboxedBrowser> Sandboxed() => windows || mac ? [] :
    [
        .. Flatpaks.Where(f => File.Exists(Path.Combine(FlatpakData(f.Id), RelayName)))
            .Select(f => new SandboxedBrowser(f.Name, ExtensionCopy(FlatpakData(f.Id)), Path.Combine(FlatpakData(f.Id), "browser.sock"))),
    ];

    private void RegisterFlatpaks()
    {
        foreach (var (_, id, config) in Flatpaks)
        {
            var root = FlatpakRoot(id);
            var profile = Path.Combine(root, "config", config);
            if (!Directory.Exists(profile)) continue;
            var data = FlatpakData(id);
            var hosts = Path.Combine(profile, "NativeMessagingHosts");
            try
            {
                var relay = Path.Combine(data, RelayName);
                WriteInSandbox(root, relay, Encoding.UTF8.GetBytes(FlatpakRelay.Script), executable: true);
                WriteInSandbox(root, Path.Combine(hosts, BrowserExtensionInfo.HostName + ".json"), Encoding.UTF8.GetBytes(ManifestJson(false, relay)));
                if (extensionDir is null || !Directory.Exists(extensionDir)) continue;
                foreach (var file in Directory.GetFiles(extensionDir, "*", SearchOption.AllDirectories))
                    WriteInSandbox(root, Path.Combine(ExtensionCopy(data), Path.GetRelativePath(extensionDir, file)), File.ReadAllBytes(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Um navegador com a pasta em estado estranho não impede os outros.
            }
        }
    }

    /// <summary>
    /// Grava dentro da pasta de um navegador isolado. Ele também escreve ali, então um link plantado poderia levar o Kavra a
    /// gravar fora: nenhuma pasta do caminho pode ser link, e o arquivo é criado à parte e trocado (a troca não segue links).
    /// </summary>
    private static void WriteInSandbox(string root, string path, byte[] content, bool executable = false)
    {
        var dir = Path.GetDirectoryName(path)!;
        EnsureRealDirectory(root, dir);
        var tmp = Path.Combine(dir, "." + Path.GetRandomFileName());
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) f.Write(content);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | (executable ? UnixFileMode.UserExecute : 0));
            File.Move(tmp, path, overwrite: true);
        }
        finally { Delete(tmp); }
    }

    private static void EnsureRealDirectory(string root, string dir)
    {
        var current = root;
        foreach (var part in Path.GetRelativePath(root, dir).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current).LinkTarget is not null) throw new IOException("Pasta do navegador é um link.");
            Directory.CreateDirectory(current);
        }
    }

    private static readonly (string Key, bool Firefox)[] WindowsKeys =
    [
        (@"Software\Google\Chrome", false), (@"Software\Chromium", false), (@"Software\Microsoft\Edge", false),
        (@"Software\BraveSoftware\Brave-Browser", false), (@"Software\Vivaldi", false), (@"Software\Mozilla", true),
    ];

    private string ManifestJson(bool firefox, string? script = null)
    {
        var m = new Dictionary<string, object?>
        {
            ["name"] = BrowserExtensionInfo.HostName,
            ["description"] = "Kavra: ponte entre a extensão do navegador e o aplicativo",
            ["path"] = script ?? ScriptPath,
            ["type"] = "stdio",
        };
        if (firefox) m["allowed_extensions"] = new[] { BrowserExtensionInfo.FirefoxExtensionId };
        else m["allowed_origins"] = new[] { $"chrome-extension://{BrowserExtensionInfo.ChromeExtensionId}/" };
        return JsonSerializer.Serialize(m, Json);
    }

    public void Register()
    {
        Directory.CreateDirectory(dataDir);
        CopyExtension();
        if (windows)
        {
            File.WriteAllText(ScriptPath, $"@echo off\r\n\"{exePath}\" --native-host %*\r\n");
        }
        else
        {
            File.WriteAllText(ScriptPath, $"#!/bin/sh\nexec '{exePath.Replace("'", "'\\''")}' --native-host \"$@\"\n");
            File.SetUnixFileMode(ScriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        File.WriteAllText(ChromeManifest, ManifestJson(false));
        File.WriteAllText(FirefoxManifest, ManifestJson(true));

        if (windows) { WriteRegistry(add: true); return; }
        foreach (var (root, dir, firefox) in UnixTargets())
        {
            if (!Directory.Exists(root)) continue;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, BrowserExtensionInfo.HostName + ".json"), ManifestJson(firefox));
        }
        if (!mac) RegisterFlatpaks();
    }

    private void CopyExtension()
    {
        if (extensionSource is null || !Directory.Exists(extensionSource)) return;
        var target = ExtensionCopy(dataDir);
        foreach (var file in Directory.GetFiles(extensionSource, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(target, Path.GetRelativePath(extensionSource, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            // Conteúdo, e não File.Copy: dentro do AppImage os arquivos são só leitura, e a cópia herdaria isso.
            File.WriteAllBytes(dest, File.ReadAllBytes(file));
        }
    }

    public void Unregister()
    {
        if (windows) WriteRegistry(add: false);
        else
            foreach (var (_, dir, _) in UnixTargets())
                Delete(Path.Combine(dir, BrowserExtensionInfo.HostName + ".json"));
        if (!windows && !mac)
            foreach (var (_, id, config) in Flatpaks)
            {
                Delete(Path.Combine(FlatpakRoot(id), "config", config, "NativeMessagingHosts", BrowserExtensionInfo.HostName + ".json"));
                Delete(Path.Combine(FlatpakData(id), RelayName));
            }
        Delete(ScriptPath);
        Delete(ChromeManifest);
        Delete(FirefoxManifest);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); } catch (IOException) { }
    }

    private void WriteRegistry(bool add)
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var (key, firefox) in WindowsKeys)
        {
            var sub = $@"{key}\NativeMessagingHosts\{BrowserExtensionInfo.HostName}";
            if (add)
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(sub);
                k.SetValue("", firefox ? FirefoxManifest : ChromeManifest);
            }
            else Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(sub, throwOnMissingSubKey: false);
        }
    }
}
