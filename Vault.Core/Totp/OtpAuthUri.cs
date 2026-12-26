using KeePassLib.Utility;

namespace Vault.Core.Totp;

/// <summary>Lê endereços <c>otpauth://totp/Emissor:conta?secret=…</c> (formato dos QR codes de 2FA).</summary>
public static class OtpAuthUri
{
    /// <exception cref="FormatException">O texto não é um otpauth:// válido.</exception>
    public static OtpAccount Parse(string text)
    {
        var t = text.Trim();
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri) || !uri.Scheme.Equals("otpauth", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Não é um endereço otpauth:// válido.");
        bool isTotp = uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase);
        if (!isTotp && !uri.Host.Equals("hotp", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Tipo de otpauth:// desconhecido.");

        var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var secret = new string((q["secret"] ?? "").Where(c => c is not (' ' or '-' or '=')).Select(char.ToUpperInvariant).ToArray());
        var bytes = MemUtil.ParseBase32(secret);
        if (bytes is not { Length: > 0 }) throw new FormatException("O endereço otpauth:// não tem uma chave válida.");
        Array.Clear(bytes);

        var label = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        var issuer = q["issuer"] ?? "";
        var name = label;
        var colon = label.IndexOf(':');
        if (colon >= 0)
        {
            if (issuer.Length == 0) issuer = label[..colon].Trim();
            name = label[(colon + 1)..].Trim();
        }

        var algorithm = string.IsNullOrWhiteSpace(q["algorithm"]) ? "SHA1" : q["algorithm"]!.ToUpperInvariant().Replace("-", "");
        var digits = int.TryParse(q["digits"], out var d) && d is >= 4 and <= 10 ? d : 6;
        var period = int.TryParse(q["period"], out var p) && p is >= 1 and <= 600 ? p : 30;
        var counter = long.TryParse(q["counter"], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var c) ? c : 0;
        return new OtpAccount(name, issuer, secret, algorithm, digits, isTotp, period, counter);
    }
}
