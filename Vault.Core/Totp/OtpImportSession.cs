namespace Vault.Core.Totp;

/// <summary>O que uma leitura acrescentou à importação.</summary>
/// <param name="Unsupported">Entradas puladas: tipo que o app não gera (Steam...), segredo inválido.</param>
public sealed record OtpAddResult(int Added, int Duplicates, int Unsupported, string? Format = null);

/// <summary>
/// Junta contas de verificação lidas de vários QR codes/textos antes de importar: o QR de migração do Google
/// Authenticator leva poucas contas por vez (lote), então a sessão evita repetidas e diz quais QR ainda faltam.
/// </summary>
public sealed class OtpImportSession
{
    private readonly List<OtpAccount> _accounts = [];
    private readonly HashSet<string> _secrets = [];
    // lote (batch_id) → tamanho e índices já lidos
    private readonly Dictionary<long, (int Size, HashSet<int> Seen)> _batches = [];

    public IReadOnlyList<OtpAccount> Accounts => _accounts;

    /// <summary>Texto como "Faltam os QR 2 e 3 de 3 da exportação.", ou null se não falta nenhum.</summary>
    public string? MissingBatchNote
    {
        get
        {
            foreach (var (_, (size, seen)) in _batches)
            {
                var missing = Enumerable.Range(0, size).Where(i => !seen.Contains(i)).Select(i => i + 1).ToList();
                if (missing.Count == 0) continue;
                var list = missing.Count == 1 ? $"o QR {missing[0]}" : $"os QR {string.Join(", ", missing.Take(missing.Count - 1))} e {missing[^1]}";
                return $"Faltam {list} de {size} da exportação.";
            }
            return null;
        }
    }

    /// <summary>
    /// Lê um texto: QR de migração do Google Authenticator, um ou mais <c>otpauth://</c> (um por linha) ou o JSON
    /// (sem criptografia) exportado pelo Aegis, andOTP ou Bitwarden.
    /// </summary>
    /// <exception cref="FormatException">Nada no texto é uma conta de verificação válida.</exception>
    public OtpAddResult AddText(string text)
    {
        if (OtpMigration.IsMigrationUri(text))
        {
            var batch = OtpMigration.Parse(text);
            if (batch.BatchSize > 1)
            {
                if (!_batches.TryGetValue(batch.BatchId, out var b)) b = _batches[batch.BatchId] = (batch.BatchSize, []);
                b.Seen.Add(batch.BatchIndex);
            }
            return AddAccounts(batch.Accounts);
        }

        if (OtpFileFormats.LooksLikeJson(text))
        {
            var file = OtpFileFormats.Parse(text);
            var r = AddAccounts(file.Accounts);
            return r with { Unsupported = r.Unsupported + file.Unsupported, Format = file.Format };
        }

        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase)).ToList();
        if (lines.Count == 0) throw new FormatException("Não encontrei contas de verificação (otpauth://) neste texto.");
        return AddAccounts(lines.Select(OtpAuthUri.Parse).ToList());
    }

    private OtpAddResult AddAccounts(IEnumerable<OtpAccount> accounts)
    {
        int added = 0, dup = 0;
        foreach (var a in accounts)
        {
            if (!_secrets.Add(a.SecretBase32)) { dup++; continue; }
            _accounts.Add(a);
            added++;
        }
        return new OtpAddResult(added, dup, 0);
    }

    public void Clear()
    {
        _accounts.Clear();
        _secrets.Clear();
        _batches.Clear();
    }
}
