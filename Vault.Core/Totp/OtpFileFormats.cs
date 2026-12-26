using System.Text.Json;
using KeePassLib.Utility;

namespace Vault.Core.Totp;

/// <summary>Contas lidas de um arquivo de exportação e quantas entradas foram puladas (Steam, tipo desconhecido, segredo inválido).</summary>
public sealed record OtpFileResult(string Format, IReadOnlyList<OtpAccount> Accounts, int Unsupported);

/// <summary>
/// Lê exportações JSON <b>sem criptografia</b> de outros apps de 2FA: Aegis, andOTP e Bitwarden. Só interpreta o
/// texto; as exportações cifradas desses apps são recusadas com orientação (o Kavra não implementa criptografia).
/// </summary>
public static class OtpFileFormats
{
    /// <summary>O texto parece JSON (objeto ou lista), e não um endereço otpauth://.</summary>
    public static bool LooksLikeJson(string text)
    {
        var t = text.AsSpan().TrimStart();
        return t.Length > 0 && t[0] is '{' or '[';
    }

    /// <exception cref="FormatException">JSON inválido, de formato desconhecido ou criptografado.</exception>
    public static OtpFileResult Parse(string text)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException) { throw new FormatException("O arquivo não é um JSON válido."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("db", out _) && root.TryGetProperty("header", out _)) return ParseAegis(root);
                if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array) return ParseBitwarden(root, items);
            }
            else if (root.ValueKind == JsonValueKind.Array) return ParseAndOtp(root);
        }
        throw new FormatException("Formato não reconhecido. Aceito exportações sem criptografia do Aegis, do andOTP e do Bitwarden (JSON).");
    }

    // ---- Aegis ------------------------------------------------------------------------------------

    private static OtpFileResult ParseAegis(JsonElement root)
    {
        var db = root.GetProperty("db");
        if (db.ValueKind == JsonValueKind.String ||
            (root.GetProperty("header").TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Array))
            throw new FormatException("Esta exportação do Aegis é criptografada e o Kavra não a abre. No Aegis, exporte de novo escolhendo " +
                                      "“Texto simples (JSON)”, importe aqui e apague o arquivo em seguida.");
        if (db.ValueKind != JsonValueKind.Object || !db.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new FormatException("Exportação do Aegis sem a lista de contas.");

        var list = new List<OtpAccount>();
        int skipped = 0;
        foreach (var e in entries.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) { skipped++; continue; }
            var acc = Build(Str(e, "type"), Str(e, "name"), Str(e, "issuer"), Str(info, "secret"), Str(info, "algo"),
                            Int(info, "digits"), Int(info, "period"), Int(info, "counter"));
            if (acc is null) skipped++; else list.Add(acc);
        }
        return new OtpFileResult("Aegis", list, skipped);
    }

    // ---- andOTP -----------------------------------------------------------------------------------

    private static OtpFileResult ParseAndOtp(JsonElement root)
    {
        var list = new List<OtpAccount>();
        int skipped = 0;
        foreach (var e in root.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) { skipped++; continue; }
            var acc = Build(Str(e, "type"), Str(e, "label"), Str(e, "issuer"), Str(e, "secret"), Str(e, "algorithm"),
                            Int(e, "digits"), Int(e, "period"), Int(e, "counter"));
            if (acc is null) skipped++; else list.Add(acc);
        }
        if (list.Count == 0 && skipped == 0) throw new FormatException("O arquivo do andOTP não tem contas.");
        return new OtpFileResult("andOTP", list, skipped);
    }

    // ---- Bitwarden --------------------------------------------------------------------------------

    private static OtpFileResult ParseBitwarden(JsonElement root, JsonElement items)
    {
        if (root.TryGetProperty("encrypted", out var enc) && enc.ValueKind == JsonValueKind.True)
            throw new FormatException("Esta exportação do Bitwarden é criptografada e o Kavra não a abre. Exporte de novo em “.json” " +
                                      "(sem criptografia), importe aqui e apague o arquivo em seguida.");
        var list = new List<OtpAccount>();
        int skipped = 0;
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("login", out var login) || login.ValueKind != JsonValueKind.Object) continue;
            var totp = Str(login, "totp").Trim();
            if (totp.Length == 0) continue; // item sem 2FA: não é problema, só não interessa aqui
            var name = Str(item, "name");
            var user = Str(login, "username");
            try
            {
                if (totp.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
                {
                    var a = OtpAuthUri.Parse(totp);
                    var issuer = a.Issuer.Length > 0 ? a.Issuer : name;
                    list.Add(a with { Issuer = issuer, Name = a.Name.Length > 0 ? a.Name : user });
                }
                else
                {
                    var acc = Build("totp", user, name, totp, "SHA1", 6, 30, 0); // segredo base32 puro; "steam://" cai em null
                    if (acc is null) skipped++; else list.Add(acc);
                }
            }
            catch (FormatException) { skipped++; }
        }
        if (list.Count == 0 && skipped == 0) throw new FormatException("Não encontrei contas de verificação (campo TOTP) nesta exportação do Bitwarden.");
        return new OtpFileResult("Bitwarden", list, skipped);
    }

    // ---- Comum ------------------------------------------------------------------------------------

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    /// <summary>Monta a conta, ou null se o tipo não é TOTP/HOTP (Steam, YAOTP...) ou o segredo não é base32 válido.</summary>
    private static OtpAccount? Build(string type, string name, string issuer, string secret, string algo, int digits, int period, int counter)
    {
        var isTotp = type.Equals("totp", StringComparison.OrdinalIgnoreCase);
        if (!isTotp && !type.Equals("hotp", StringComparison.OrdinalIgnoreCase)) return null;
        var clean = new string(secret.Where(c => c is not (' ' or '-' or '=')).Select(char.ToUpperInvariant).ToArray());
        var bytes = MemUtil.ParseBase32(clean);
        if (bytes is not { Length: > 0 }) return null;
        Array.Clear(bytes);
        var algorithm = string.IsNullOrWhiteSpace(algo) ? "SHA1" : algo.ToUpperInvariant().Replace("-", "");
        return new OtpAccount(name, issuer, clean, algorithm, digits is >= 4 and <= 10 ? digits : 6, isTotp,
            period is >= 1 and <= 600 ? period : 30, Math.Max(0, counter));
    }
}
