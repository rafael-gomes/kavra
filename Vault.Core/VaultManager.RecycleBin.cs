using KeePassLib;
using KeePassLib.Utility;

namespace Vault.Core;

/// <summary>
/// Item da lixeira: entrada ou pasta excluída (só o que está direto na lixeira; o conteúdo de uma pasta excluída
/// volta junto com ela). <see cref="OriginalPath"/> é a pasta para onde "Restaurar" devolve.
/// </summary>
public sealed record RecycleBinItem(Guid VaultId, string Id, bool IsGroup, string Title, string Detail,
    DateTime DeletedUtc, string OriginalPath, int IconId = 0, string? CustomIconId = null);

/// <summary>
/// Lixeira do banco, compatível com o KeePass/KeePassXC: é um grupo comum marcado em
/// <see cref="PwDatabase.RecycleBinUuid"/>. Restaurar devolve à pasta de origem: <c>PreviousParentGroup</c>
/// (padrão do KeePass, mas só gravado em KDBX 4.1, e o KeePassLib salva em 4.0 quando nada exige 4.1) ou, na falta
/// dele, a cópia em <c>CustomData</c> (<see cref="OriginKey"/>, KDBX 4.0). Sem nenhum dos dois, ou se a pasta
/// sumiu, vai para a raiz.
/// </summary>
public sealed partial class VaultManager
{
    /// <summary>Chave em <c>CustomData</c> com a pasta de onde o item saiu para a lixeira.</summary>
    internal const string OriginKey = "Kavra.PreviousParentGroup";

    private static void RememberOrigin(PwUuid parent, KeePassLib.Collections.StringDictionaryEx customData) =>
        customData.Set(OriginKey, parent.ToHexString());

    private static PwUuid OriginOf(PwUuid previous, KeePassLib.Collections.StringDictionaryEx customData)
    {
        if (!previous.Equals(PwUuid.Zero)) return previous;
        var hex = customData.Get(OriginKey);
        return hex is { Length: 32 } && hex.All(Uri.IsHexDigit) ? new PwUuid(MemUtil.HexStringToByteArray(hex)) : PwUuid.Zero;
    }

    private static PwGroup? FindRecycleBin(PwDatabase db) =>
        db.RecycleBinEnabled && !db.RecycleBinUuid.Equals(PwUuid.Zero)
            ? db.RootGroup.FindGroup(db.RecycleBinUuid, true)
            : null;

    /// <summary>O que está na lixeira do banco, o excluído por último primeiro. Vazia se o banco não usa lixeira.</summary>
    public IReadOnlyList<RecycleBinItem> ListRecycleBin(Guid vaultId)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        if (FindRecycleBin(db) is not { } bin) return [];

        var items = new List<RecycleBinItem>();
        foreach (var g in bin.Groups)
        {
            int n = (int)g.GetEntriesCount(true);
            items.Add(new RecycleBinItem(vaultId, g.Uuid.ToHexString(), true, g.Name,
                n == 1 ? "Pasta com 1 entrada" : $"Pasta com {n} entradas",
                g.LocationChanged, GroupPath(vault, RestoreTarget(db, bin, OriginOf(g.PreviousParentGroup, g.CustomData))),
                (int)g.IconId, CustomIconHex(g.CustomIconUuid)));
        }
        foreach (var pe in bin.Entries)
            items.Add(new RecycleBinItem(vaultId, pe.Uuid.ToHexString(), false,
                pe.Strings.ReadSafe(PwDefs.TitleField), pe.Strings.ReadSafe(PwDefs.UserNameField),
                pe.LocationChanged, GroupPath(vault, RestoreTarget(db, bin, OriginOf(pe.PreviousParentGroup, pe.CustomData))),
                (int)pe.IconId, CustomIconHex(pe.CustomIconUuid)));
        return items.OrderByDescending(i => i.DeletedUtc).ToList();
    }

    /// <summary>Quantos itens estão direto na lixeira do banco.</summary>
    public int RecycleBinCount(Guid vaultId) =>
        FindRecycleBin(Get(vaultId).Database) is { } bin ? (int)(bin.Groups.UCount + bin.Entries.UCount) : 0;

    /// <summary>Devolve o item à pasta de onde saiu (ou à raiz). Devolve o caminho da pasta de destino.</summary>
    public string RestoreFromRecycleBin(Guid vaultId, string id)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        var bin = FindRecycleBin(db) ?? throw new KeyNotFoundException("O banco não tem lixeira.");
        var uuid = ParseBinUuid(id);

        PwGroup target;
        if (bin.Groups.FirstOrDefault(g => g.Uuid.Equals(uuid)) is { } group)
        {
            target = RestoreTarget(db, bin, OriginOf(group.PreviousParentGroup, group.CustomData));
            bin.Groups.Remove(group);
            group.PreviousParentGroup = PwUuid.Zero;
            group.CustomData.Remove(OriginKey);
            target.AddGroup(group, true, true);
            group.Touch(false);
        }
        else if (bin.Entries.FirstOrDefault(e => e.Uuid.Equals(uuid)) is { } pe)
        {
            target = RestoreTarget(db, bin, OriginOf(pe.PreviousParentGroup, pe.CustomData));
            bin.Entries.Remove(pe);
            pe.PreviousParentGroup = PwUuid.Zero;
            pe.CustomData.Remove(OriginKey);
            target.AddEntry(pe, true, true);
            pe.Touch(false);
        }
        else throw new KeyNotFoundException("Esse item não está mais na lixeira.");

        db.Modified = true;
        return GroupPath(vault, target);
    }

    /// <summary>Apaga de vez um item da lixeira (registra a exclusão para o merge propagar aos outros aparelhos).</summary>
    public void DeleteFromRecycleBin(Guid vaultId, string id)
    {
        var db = Get(vaultId).Database;
        var bin = FindRecycleBin(db) ?? throw new KeyNotFoundException("O banco não tem lixeira.");
        var uuid = ParseBinUuid(id);
        if (bin.Groups.FirstOrDefault(g => g.Uuid.Equals(uuid)) is { } group) PurgeGroup(db, bin, group, DateTime.UtcNow);
        else if (bin.Entries.FirstOrDefault(e => e.Uuid.Equals(uuid)) is { } pe) PurgeEntry(db, bin, pe, DateTime.UtcNow);
        else throw new KeyNotFoundException("Esse item não está mais na lixeira.");
        db.Modified = true;
    }

    /// <summary>Esvazia a lixeira do banco (apaga tudo de vez). Devolve quantos itens foram apagados.</summary>
    public int EmptyRecycleBin(Guid vaultId)
    {
        var db = Get(vaultId).Database;
        if (FindRecycleBin(db) is not { } bin) return 0;
        var now = DateTime.UtcNow;
        int n = 0;
        foreach (var g in bin.Groups.CloneShallowToList()) { PurgeGroup(db, bin, g, now); n++; }
        foreach (var pe in bin.Entries.CloneShallowToList()) { PurgeEntry(db, bin, pe, now); n++; }
        if (n > 0) db.Modified = true;
        return n;
    }

    private static void PurgeEntry(PwDatabase db, PwGroup bin, PwEntry pe, DateTime now)
    {
        bin.Entries.Remove(pe);
        db.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, now));
    }

    private static void PurgeGroup(PwDatabase db, PwGroup bin, PwGroup group, DateTime now)
    {
        foreach (var pe in group.GetEntries(true)) db.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, now));
        foreach (var g in group.GetGroups(true)) db.DeletedObjects.Add(new PwDeletedObject(g.Uuid, now));
        db.DeletedObjects.Add(new PwDeletedObject(group.Uuid, now));
        bin.Groups.Remove(group);
    }

    /// <summary>Pasta de origem, se ainda existe fora da lixeira; senão a raiz.</summary>
    private static PwGroup RestoreTarget(PwDatabase db, PwGroup bin, PwUuid previous)
    {
        if (previous.Equals(PwUuid.Zero)) return db.RootGroup;
        var g = db.RootGroup.FindGroup(previous, true);
        return g is null || ReferenceEquals(g, bin) || g.IsContainedIn(bin) ? db.RootGroup : g;
    }

    private static PwUuid ParseBinUuid(string id) =>
        id.Length == 32 && id.All(Uri.IsHexDigit)
            ? new PwUuid(MemUtil.HexStringToByteArray(id))
            : throw new KeyNotFoundException("Esse item não está mais na lixeira.");
}
