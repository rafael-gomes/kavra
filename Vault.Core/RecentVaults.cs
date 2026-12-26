using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// Um banco aberto antes: onde ele está e qual keyfile usa (e em qual provedor). Sem senha e sem token.
/// <paramref name="DisplayPath"/> é o texto mostrado (nome legível quando o caminho é uma URI).
/// </summary>
public sealed record RecentVault(string ProviderId, string Path, string DisplayName, string? KeyFilePath,
    DateTimeOffset LastOpened, string? KeyFileProviderId = null, string? DisplayPath = null)
{
    /// <summary>Provedor do keyfile; registros antigos (sem o campo) eram sempre locais.</summary>
    public string? EffectiveKeyFileProviderId => KeyFilePath is null ? null : KeyFileProviderId ?? "local";

    public string ShownPath => DisplayPath ?? Path;
}

/// <summary>Lista de bancos recentes, gravada em JSON (padrão: ~/.config/Kavra/recent-vaults.json).</summary>
public sealed class RecentVaultsStore(string filePath)
{
    public const int MaxItems = 10;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath => System.IO.Path.Combine(AppPaths.DataDirectory, "recent-vaults.json");

    public IReadOnlyList<RecentVault> Load()
    {
        try
        {
            if (!File.Exists(filePath)) return [];
            return JsonSerializer.Deserialize<List<RecentVault>>(File.ReadAllText(filePath), Json) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return []; // arquivo corrompido não pode impedir o app de abrir
        }
    }

    /// <summary>Registra (ou move para o topo) o banco recém-aberto.</summary>
    public IReadOnlyList<RecentVault> Remember(RecentVault vault)
    {
        var list = Load()
            .Where(v => !(v.ProviderId == vault.ProviderId && v.Path == vault.Path))
            .Prepend(vault)
            .Take(MaxItems)
            .ToList();
        Save(list);
        return list;
    }

    /// <summary>Troca só o nome de exibição (o arquivo não muda) sem mexer na ordem da lista.</summary>
    public IReadOnlyList<RecentVault> Rename(string providerId, string path, string displayName)
    {
        var list = Load()
            .Select(v => v.ProviderId == providerId && v.Path == path ? v with { DisplayName = displayName } : v)
            .ToList();
        Save(list);
        return list;
    }

    public IReadOnlyList<RecentVault> Forget(RecentVault vault)
    {
        var list = Load().Where(v => !(v.ProviderId == vault.ProviderId && v.Path == vault.Path)).ToList();
        Save(list);
        return list;
    }

    private void Save(List<RecentVault> list)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filePath)!);
        var tmp = filePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
        File.Move(tmp, filePath, overwrite: true);
    }
}
