using KeePassLib;
using Vault.Core.Totp;

namespace Vault.Core;

/// <summary>Resultado de <see cref="VaultManager.ImportOtpAccounts"/>.</summary>
public sealed record OtpImportResult(int Created, int SkippedExisting);

public sealed partial class VaultManager
{
    /// <summary>
    /// Entradas com código de verificação (TOTP ou HOTP) de todos os bancos abertos, fora da lixeira, por título.
    /// Para a aba "Códigos". Só a referência: o código é calculado à parte (<see cref="GetTotp"/>, <see cref="NextHotp"/>).
    /// </summary>
    public IReadOnlyList<OtpEntry> ListOtpEntries() =>
        AllEntries()
            .Select(x => (x.Vault, x.Entry, Source: GetTotpSource(x.Entry)))
            .Where(x => x.Source is not null)
            .Select(x => new OtpEntry(ToRef(x.Vault, x.Entry), IsHotpSource(x.Source)))
            .OrderBy(x => x.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// Segredos TOTP/HOTP (base32 normalizado) que o banco já tem, para a tela de importação marcar as contas repetidas.
    /// </summary>
    public HashSet<string> GetExistingTotpSecrets(Guid vaultId)
    {
        var set = new HashSet<string>();
        foreach (var pe in Get(vaultId).Database.RootGroup.GetEntries(true))
        {
            try
            {
                var p = ReadTotp(GetTotpSource(pe), allowHotp: true);
                if (p is null) continue;
                set.Add(Base32.Encode(p.Secret));
                Array.Clear(p.Secret);
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException) { /* TOTP malformado de outra origem: ignora */ }
        }
        return set;
    }

    /// <summary>
    /// Cria uma entrada por conta (título = emissor, usuário = conta, sem senha) no grupo indicado.
    /// Contas cujo segredo o banco já tem são puladas. Não grava o banco: use <see cref="SaveAsync"/>.
    /// </summary>
    public OtpImportResult ImportOtpAccounts(Guid vaultId, string? groupId, IEnumerable<OtpAccount> accounts)
    {
        var existing = GetExistingTotpSecrets(vaultId);
        int created = 0, skipped = 0;
        foreach (var a in accounts)
        {
            if (!existing.Add(a.SecretBase32)) { skipped++; continue; }
            var title = a.Issuer.Length > 0 ? a.Issuer : a.AccountName;
            var user = a.Issuer.Length > 0 ? a.AccountName : "";
            CreateEntry(vaultId, new EntryEdit(title, user, "", "", "", GroupId: groupId, Totp: a.ToUri()));
            created++;
        }
        return new OtpImportResult(created, skipped);
    }
}
