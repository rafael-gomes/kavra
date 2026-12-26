using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Kavra.Services;

/// <summary>
/// Configurações não secretas. O App key do Dropbox normalmente vem embutido na compilação
/// (secrets.props); settings.json ou a variável KAVRA_DROPBOX_APP_KEY só servem para sobrescrever.
/// </summary>
public sealed record AppSettings(string? DropboxAppKey)
{
    public static string DefaultPath => Path.Combine(Vault.Core.AppPaths.DataDirectory, "settings.json");

    /// <summary>Valor gravado na compilação (AssemblyMetadata "DropboxAppKey"), ou null.</summary>
    public static string? EmbeddedDropboxAppKey =>
        typeof(AppSettings).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "DropboxAppKey")?.Value;

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        AppSettings settings = new(DropboxAppKey: null);
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        // MEUKEEPASS_...: nome antigo do app, ainda aceito.
        var env = Environment.GetEnvironmentVariable("KAVRA_DROPBOX_APP_KEY")
                  ?? Environment.GetEnvironmentVariable("MEUKEEPASS_DROPBOX_APP_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return settings with { DropboxAppKey = env.Trim() };
        if (!string.IsNullOrWhiteSpace(settings.DropboxAppKey)) return settings;
        return settings with { DropboxAppKey = EmbeddedDropboxAppKey };
    }
}
