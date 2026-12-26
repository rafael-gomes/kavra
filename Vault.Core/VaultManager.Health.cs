using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Cryptography;
using KeePassLib.Utility;

namespace Vault.Core;

/// <summary>
/// Relatório de saúde dos bancos (senhas vazias, fracas, repetidas e vencidas) e verificação de vazamentos.
/// A estimativa de força vem do KeePassLib; aqui não há criptografia própria. Os hashes servem só para comparar
/// senhas entre si (SHA-256) e para o protocolo de k-anonimato do Have I Been Pwned (SHA-1, só o prefixo sai).
/// </summary>
public sealed partial class VaultManager
{
    /// <summary>Abaixo disto (bits de entropia estimados) a senha é considerada fraca.</summary>
    public const double WeakBelowBits = 60;

    /// <summary>Analisa só o banco indicado, ou todos os bancos abertos quando <paramref name="vaultId"/> é null. Lixeira ignorada.</summary>
    public HealthReport AnalyzeHealth(Guid? vaultId = null)
    {
        var entries = EntriesFor(vaultId).ToList();
        var issues = new List<HealthIssue>();
        var byHash = new Dictionary<string, List<(OpenVault Vault, PwEntry Entry)>>();
        var now = DateTime.UtcNow;

        foreach (var (vault, pe) in entries)
        {
            var reference = ToRef(vault, pe);
            if (pe.Expires && Utc(pe.ExpiryTime) <= now)
                issues.Add(new HealthIssue(reference, HealthIssueKind.Expired));

            var secret = pe.Strings.Get(PwDefs.PasswordField);
            if (secret is null || secret.IsEmpty)
            {
                issues.Add(new HealthIssue(reference, HealthIssueKind.EmptyPassword));
                continue;
            }

            var chars = secret.ReadChars();
            var utf8 = secret.ReadUtf8();
            try
            {
                var bits = QualityEstimation.EstimatePasswordBits(chars);
                if (bits < WeakBelowBits)
                    issues.Add(new HealthIssue(reference, HealthIssueKind.Weak, Bits: bits));
                var hash = Convert.ToHexString(SHA256.HashData(utf8));
                if (!byHash.TryGetValue(hash, out var group)) byHash[hash] = group = [];
                group.Add((vault, pe));
            }
            finally
            {
                Array.Clear(chars);
                MemUtil.ZeroByteArray(utf8);
            }
        }

        foreach (var group in byHash.Values.Where(g => g.Count > 1))
            foreach (var (vault, pe) in group)
                issues.Add(new HealthIssue(ToRef(vault, pe), HealthIssueKind.Reused, ReuseCount: group.Count));

        return new HealthReport(entries.Count, issues);
    }

    /// <summary>
    /// Procura as senhas em vazamentos conhecidos (Have I Been Pwned, k-anonimato): para cada prefixo de 5 caracteres
    /// do SHA-1 faz uma única consulta e compara o sufixo aqui. A senha e o hash completo nunca saem do aparelho.
    /// Erros de rede (<see cref="HttpRequestException"/>) sobem para quem chamou.
    /// </summary>
    public async Task<BreachReport> FindBreachedAsync(IPwnedRangeSource source, Guid? vaultId = null,
        IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var entries = EntriesFor(vaultId).ToList();
        var byPrefix = new Dictionary<string, List<(EntryRef Entry, string Suffix)>>();
        int checkedCount = 0;

        foreach (var (vault, pe) in entries)
        {
            var secret = pe.Strings.Get(PwDefs.PasswordField);
            if (secret is null || secret.IsEmpty) continue;
            var utf8 = secret.ReadUtf8();
            try
            {
                var hash = Convert.ToHexString(SHA1.HashData(utf8));
                var (prefix, suffix) = (hash[..5], hash[5..]);
                if (!byPrefix.TryGetValue(prefix, out var list)) byPrefix[prefix] = list = [];
                list.Add((ToRef(vault, pe), suffix));
                checkedCount++;
            }
            finally { MemUtil.ZeroByteArray(utf8); }
        }

        var findings = new List<BreachFinding>();
        int done = 0;
        foreach (var (prefix, list) in byPrefix)
        {
            ct.ThrowIfCancellationRequested();
            var body = await source.GetRangeAsync(prefix, ct).ConfigureAwait(false);
            foreach (var (entry, suffix) in list)
                if (PwnedPasswordsClient.FindCount(body, suffix) is > 0 and var count)
                    findings.Add(new BreachFinding(entry, count));
            progress?.Report(++done * 100 / byPrefix.Count);
        }
        return new BreachReport(checkedCount, findings);
    }

    private IEnumerable<(OpenVault Vault, PwEntry Entry)> EntriesFor(Guid? vaultId) =>
        vaultId is { } id ? AllEntries().Where(x => x.Vault.Id == id) : AllEntries();
}
