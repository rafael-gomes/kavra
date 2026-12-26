using System.Text.Json;

namespace Vault.Core;

/// <summary>Uma entrada usada recentemente: onde está o banco e o id da entrada. Sem título, usuário ou senha.</summary>
public sealed record RecentEntry(string ProviderId, string Path, string EntryId, DateTimeOffset Used);

/// <summary>
/// "Usadas recentemente" da aba Senhas, guardado só neste aparelho (~/.config/Kavra/recent-entries.json), NUNCA no KDBX:
/// gravar o horário de acesso no banco o alteraria a cada cópia. Sem arquivo (testes), fica só na memória.
/// </summary>
public sealed class RecentEntriesStore(string? filePath)
{
    public const int MaxItems = 20;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private List<RecentEntry> _memory = [];

    public static string DefaultPath => System.IO.Path.Combine(AppPaths.DataDirectory, "recent-entries.json");

    public IReadOnlyList<RecentEntry> Load()
    {
        if (filePath is null) return _memory.ToList();
        try
        {
            if (!File.Exists(filePath)) return [];
            return JsonSerializer.Deserialize<List<RecentEntry>>(File.ReadAllText(filePath), Json) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return []; // arquivo corrompido não pode impedir o app de abrir
        }
    }

    /// <summary>Registra o uso (copiar, abrir) e põe a entrada no topo.</summary>
    public IReadOnlyList<RecentEntry> Touch(string providerId, string path, string entryId, DateTimeOffset when) =>
        Save(Load().Where(e => !(e.ProviderId == providerId && e.Path == path && e.EntryId == entryId))
            .Prepend(new RecentEntry(providerId, path, entryId, when))
            .Take(MaxItems).ToList());

    /// <summary>Esquece as entradas de um banco (quando o banco sai dos recentes).</summary>
    public IReadOnlyList<RecentEntry> ForgetVault(string providerId, string path) =>
        Save(Load().Where(e => !(e.ProviderId == providerId && e.Path == path)).ToList());

    /// <summary>Esquece uma entrada (excluída).</summary>
    public IReadOnlyList<RecentEntry> Forget(string providerId, string path, string entryId) =>
        Save(Load().Where(e => !(e.ProviderId == providerId && e.Path == path && e.EntryId == entryId)).ToList());

    private IReadOnlyList<RecentEntry> Save(List<RecentEntry> list)
    {
        if (filePath is null)
        {
            _memory = list;
            return list;
        }
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filePath)!);
            var tmp = filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
            File.Move(tmp, filePath, overwrite: true);
        }
        catch (IOException) { /* lista de conveniência: falhar ao gravar não atrapalha o uso */ }
        return list;
    }
}
