using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Vault.Core.Browser;

namespace Kavra.Services;

/// <summary>
/// Registra o host nativo da extensão (Native Messaging) para o usuário atual, sem precisar de administrador.
/// O manifesto aponta para um pequeno script que reabre o próprio executável do Kavra com <c>--native-host</c>
/// (o manifesto não aceita argumentos). Linux e macOS: manifestos nas pastas de cada navegador que existir; Windows: chaves em
/// HKCU. Remover desfaz tudo o que foi criado, menos a cópia da extensão (o navegador ainda pode estar usando a pasta).
/// <paramref name="extensionSource"/>: só no AppImage, a pasta da extensão dentro dele, que some ao fechar o app; é copiada
/// para a pasta de dados para o navegador poder carregá-la.
/// </summary>
public sealed class NativeHostRegistration(string homeDir, string dataDir, string exePath, bool windows, bool mac = false,
    string? extensionSource = null)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static NativeHostRegistration ForCurrentUser() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Vault.Core.AppPaths.DataDirectory,
        AppImage.ExecutablePath ?? "Kavra", OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(),
        AppImage.Current is null ? null : Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, LinuxInstaller.ExtensionFolderName));

    /// <summary>Onde fica a cópia da extensão quando o Kavra roda de um AppImage.</summary>
    public static string ExtensionCopy(string dataDir) => Path.Combine(dataDir, LinuxInstaller.ExtensionFolderName);

    public BrowserHostRegistrar AsRegistrar() => new(Register, Unregister);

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
        yield return (Path.Combine(homeDir, ".mozilla"), Path.Combine(homeDir, ".mozilla/native-messaging-hosts"), true);
    }

    private static readonly (string Key, bool Firefox)[] WindowsKeys =
    [
        (@"Software\Google\Chrome", false), (@"Software\Chromium", false), (@"Software\Microsoft\Edge", false),
        (@"Software\BraveSoftware\Brave-Browser", false), (@"Software\Vivaldi", false), (@"Software\Mozilla", true),
    ];

    private string ManifestJson(bool firefox)
    {
        var m = new Dictionary<string, object?>
        {
            ["name"] = BrowserExtensionInfo.HostName,
            ["description"] = "Kavra: ponte entre a extensão do navegador e o aplicativo",
            ["path"] = ScriptPath,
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
