using KeePassLib;
using KeePassLib.Collections;

namespace Vault.Core;

/// <summary>
/// Copiar uma entrada para outro grupo, do mesmo banco ou de outro banco aberto. A cópia é um clone feito pelo
/// próprio KeePassLib (<see cref="PwEntry.CloneDeep"/>): senha, campos protegidos, anexos, TOTP, tags e ícone vão
/// juntos; o histórico não. Nenhuma criptografia aqui: os campos protegidos continuam como <c>ProtectedString</c>.
/// </summary>
public sealed partial class VaultManager
{
    /// <summary>
    /// Cria uma cópia da entrada no grupo indicado de <paramref name="targetVaultId"/> (pode ser o mesmo banco).
    /// A cópia ganha um UUID novo: com o mesmo UUID, mesclar os dois bancos um dia trataria as duas como a mesma
    /// entrada. O ícone personalizado, que mora no banco e não na entrada, é copiado para o banco de destino.
    /// Só altera a memória; quem chama grava o banco de destino.
    /// </summary>
    public EntryRef CopyEntry(EntryRef entry, Guid targetVaultId, string groupId)
    {
        var (source, pe) = Resolve(entry);
        var target = Get(targetVaultId);
        var db = target.Database;
        var group = FindGroupOrThrow(db, groupId);
        var bin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;
        if (bin is not null && (ReferenceEquals(group, bin) || group.IsContainedIn(bin)))
            throw new InvalidOperationException("Não dá para copiar para a lixeira.");

        var copy = pe.CloneDeep();
        copy.SetUuid(new PwUuid(true), false);
        copy.History = new PwObjectList<PwEntry>();

        if (!pe.CustomIconUuid.Equals(PwUuid.Zero) && !ReferenceEquals(source, target)
            && !db.CustomIcons.Any(i => i.Uuid.Equals(pe.CustomIconUuid)))
        {
            var icon = source.Database.CustomIcons.FirstOrDefault(i => i.Uuid.Equals(pe.CustomIconUuid));
            if (icon?.ImageDataPng is { } png)
                db.CustomIcons.Add(new PwCustomIcon(icon.Uuid, (byte[])png.Clone()) { Name = icon.Name });
            else
                copy.CustomIconUuid = PwUuid.Zero; // ícone sumido na origem: fica o ícone padrão
        }

        group.AddEntry(copy, true, true);
        db.Modified = true;
        return ToRef(target, copy);
    }
}
