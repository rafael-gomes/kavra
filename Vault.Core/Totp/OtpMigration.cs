using System.Text;

namespace Vault.Core.Totp;

/// <summary>Uma conta de verificação em duas etapas lida de um QR code.</summary>
public sealed record OtpAccount(string Name, string Issuer, string SecretBase32, string Algorithm, int Digits, bool IsTotp, int Period = 30, long Counter = 0)
{
    /// <summary>Nome da conta sem o prefixo "Emissor:" (o Google Authenticator costuma repetir o emissor no nome).</summary>
    public string AccountName =>
        Issuer.Length > 0 && Name.StartsWith(Issuer + ":", StringComparison.OrdinalIgnoreCase) ? Name[(Issuer.Length + 1)..].Trim() : Name;

    /// <summary>Nome para mostrar: "Emissor (conta)".</summary>
    public string DisplayName =>
        Issuer.Length == 0 ? Name : Name.Length == 0 ? Issuer : $"{Issuer} ({Name})";

    /// <summary>Endereço <c>otpauth://totp/…</c> (ou <c>hotp</c>, com contador) equivalente: o formato que o app grava na entrada.</summary>
    public string ToUri()
    {
        var label = Uri.EscapeDataString(Issuer.Length > 0 && Name.Length > 0 ? $"{Issuer}:{Name}" : DisplayName);
        var sb = new StringBuilder(IsTotp
            ? $"otpauth://totp/{label}?secret={SecretBase32}&period={Period}&digits={Digits}"
            : $"otpauth://hotp/{label}?secret={SecretBase32}&counter={Counter}&digits={Digits}");
        if (Algorithm != "SHA1") sb.Append("&algorithm=").Append(Algorithm);
        if (Issuer.Length > 0) sb.Append("&issuer=").Append(Uri.EscapeDataString(Issuer));
        return sb.ToString();
    }
}

/// <summary>Resultado da leitura de um QR de migração: contas e posição no lote (cada QR leva poucas contas).</summary>
public sealed record OtpMigrationBatch(IReadOnlyList<OtpAccount> Accounts, int BatchSize, int BatchIndex, long BatchId = 0);

/// <summary>
/// Lê o QR de "exportar contas" do Google Authenticator (<c>otpauth-migration://offline?data=…</c>).
/// O conteúdo é um protobuf em base64, sem criptografia; aqui só se decodifica o formato.
/// </summary>
public static class OtpMigration
{
    public const string Scheme = "otpauth-migration://";

    public static bool IsMigrationUri(string? text) =>
        text is not null && text.TrimStart().StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    /// <exception cref="FormatException">O texto não é um QR de migração válido.</exception>
    public static OtpMigrationBatch Parse(string uriText)
    {
        if (!IsMigrationUri(uriText) || !Uri.TryCreate(uriText.Trim(), UriKind.Absolute, out var uri))
            throw new FormatException("Não é um QR de migração do Google Authenticator.");
        var data = System.Web.HttpUtility.ParseQueryString(uri.Query)["data"];
        if (string.IsNullOrWhiteSpace(data)) throw new FormatException("O QR de migração não tem dados.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(data.Replace(' ', '+').Replace('-', '+').Replace('_', '/').PadRight((data.Length + 3) / 4 * 4, '=')); }
        catch (FormatException) { throw new FormatException("Dados do QR de migração corrompidos."); }

        var accounts = new List<OtpAccount>();
        int batchSize = 1, batchIndex = 0;
        long batchId = 0;
        var r = new ProtoReader(bytes);
        while (r.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, 2): accounts.Add(ParseAccount(r.ReadBytes())); break;
                case (3, 0): batchSize = (int)r.ReadVarint(); break;
                case (4, 0): batchIndex = (int)r.ReadVarint(); break;
                case (5, 0): batchId = r.ReadVarint(); break;
                default: r.Skip(wire); break;
            }
        }
        if (accounts.Count == 0) throw new FormatException("O QR de migração não tem contas.");
        return new OtpMigrationBatch(accounts, Math.Max(1, batchSize), Math.Max(0, batchIndex), batchId);
    }

    private static OtpAccount ParseAccount(byte[] bytes)
    {
        byte[] secret = [];
        string name = "", issuer = "";
        long algorithm = 0, digits = 0, type = 0, counter = 0;
        var r = new ProtoReader(bytes);
        while (r.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, 2): secret = r.ReadBytes(); break;
                case (2, 2): name = Encoding.UTF8.GetString(r.ReadBytes()); break;
                case (3, 2): issuer = Encoding.UTF8.GetString(r.ReadBytes()); break;
                case (4, 0): algorithm = r.ReadVarint(); break;
                case (5, 0): digits = r.ReadVarint(); break;
                case (6, 0): type = r.ReadVarint(); break;
                case (7, 0): counter = r.ReadVarint(); break;
                default: r.Skip(wire); break;
            }
        }
        if (secret.Length == 0) throw new FormatException("Conta sem segredo no QR de migração.");
        var alg = algorithm switch { 2 => "SHA256", 3 => "SHA512", 4 => "MD5", _ => "SHA1" };
        var dig = digits == 2 ? 8 : 6;
        var base32 = Base32.Encode(secret);
        Array.Clear(secret);
        // type: 0 = não informado (o app trata como TOTP), 1 = HOTP, 2 = TOTP.
        return new OtpAccount(name, issuer, base32, alg, dig, IsTotp: type != 1, Counter: Math.Max(0, counter));
    }

    /// <summary>Leitor mínimo de protobuf (varint e campos com tamanho).</summary>
    private ref struct ProtoReader(byte[] buf)
    {
        private readonly byte[] _buf = buf;
        private int _pos;

        public bool Next(out int field, out int wire)
        {
            field = wire = 0;
            if (_pos >= _buf.Length) return false;
            var tag = ReadVarint();
            field = (int)(tag >> 3);
            wire = (int)(tag & 7);
            return true;
        }

        public long ReadVarint()
        {
            long result = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                if (_pos >= _buf.Length) throw new FormatException("Dados do QR de migração truncados.");
                var b = _buf[_pos++];
                result |= (long)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return result;
            }
            throw new FormatException("Dados do QR de migração inválidos.");
        }

        public byte[] ReadBytes()
        {
            var len = ReadVarint();
            if (len < 0 || len > _buf.Length - _pos) throw new FormatException("Dados do QR de migração truncados.");
            var slice = _buf.AsSpan(_pos, (int)len).ToArray();
            _pos += (int)len;
            return slice;
        }

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0: ReadVarint(); break;
                case 1: Advance(8); break;
                case 2: ReadBytes(); break;
                case 5: Advance(4); break;
                default: throw new FormatException("Dados do QR de migração inválidos.");
            }
        }

        private void Advance(int n)
        {
            if (n > _buf.Length - _pos) throw new FormatException("Dados do QR de migração truncados.");
            _pos += n;
        }
    }
}

/// <summary>Base32 (RFC 4648, sem preenchimento) para o segredo TOTP. Não é criptografia.</summary>
internal static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}
