using System.Text;
using QRCoder;
using Vault.Core.Totp;

namespace Vault.Core.Tests;

public sealed class QrTotpTests
{
    /// <summary>Gera os pixels (BGRA) de um QR code com zona de silêncio, cada módulo com <paramref name="scale"/> pontos.</summary>
    internal static (byte[] Pixels, int Size) RenderQr(string text, int scale = 6, bool invert = false)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;
        int size = m.Count * scale; // a matriz já traz a zona de silêncio
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool dark = m[y / scale][x / scale];
                if (invert) dark = !dark;
                var v = (byte)(dark ? 0 : 255);
                int i = (y * size + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = v;
                px[i + 3] = 255;
            }
        return (px, size);
    }

    [Fact]
    public void Decodifica_otpauth_de_um_QR_gerado()
    {
        const string uri = "otpauth://totp/Exemplo:ana@x.com?secret=JBSWY3DPEHPK3PXP&issuer=Exemplo";
        var (px, size) = RenderQr(uri);
        Assert.Equal(uri, QrReader.Decode(px, size, size));
    }

    [Fact]
    public void Decodifica_QR_com_cores_invertidas()
    {
        const string uri = "otpauth://totp/x?secret=JBSWY3DPEHPK3PXP";
        var (px, size) = RenderQr(uri, invert: true);
        Assert.Equal(uri, QrReader.Decode(px, size, size));
    }

    [Fact]
    public void Decodifica_quadro_de_camera_so_com_luminancia_e_stride_maior_que_a_largura()
    {
        const string uri = "otpauth://totp/x?secret=JBSWY3DPEHPK3PXP";
        var (px, size) = RenderQr(uri);
        int stride = size + 24; // sobra no fim de cada linha, como nos buffers de câmera
        var y = new byte[stride * size];
        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++) y[r * stride + c] = px[(r * size + c) * 4];
        Assert.Equal(uri, QrReader.DecodeLuminance(y, size, size, stride));
        Assert.Null(QrReader.DecodeLuminance(new byte[10], size, size, stride)); // buffer curto
    }

    [Fact]
    public void Imagem_sem_QR_devolve_null()
    {
        var px = new byte[200 * 200 * 4];
        Array.Fill(px, (byte)200);
        Assert.Null(QrReader.Decode(px, 200, 200));
        Assert.Null(QrReader.Decode([], 0, 0));
    }

    [Theory]
    [InlineData("otpauth://totp/x?secret=ABC", QrContentKind.OtpAuth)]
    [InlineData("otpauth-migration://offline?data=AAAA", QrContentKind.Migration)]
    [InlineData("https://exemplo.com", QrContentKind.Unknown)]
    [InlineData("", QrContentKind.Unknown)]
    public void Classifica_o_conteudo(string text, QrContentKind expected) =>
        Assert.Equal(expected, QrReader.Classify(text));

    // ---- Migração do Google Authenticator ------------------------------------------------------------

    private static byte[] Varint(long v)
    {
        var l = new List<byte>();
        while (v >= 0x80) { l.Add((byte)(v | 0x80)); v >>= 7; }
        l.Add((byte)v);
        return [.. l];
    }

    private static byte[] Field(int n, byte[] bytes) => [.. Varint(n << 3 | 2), .. Varint(bytes.Length), .. bytes];
    private static byte[] Field(int n, string s) => Field(n, Encoding.UTF8.GetBytes(s));
    private static byte[] Field(int n, long v) => [.. Varint(n << 3), .. Varint(v)];

    private static byte[] Account(byte[] secret, string name, string issuer, long alg = 1, long digits = 1, long type = 2) =>
        [.. Field(1, secret), .. Field(2, name), .. Field(3, issuer), .. Field(4, alg), .. Field(5, digits), .. Field(6, type)];

    private static string MigrationUri(byte[] payload, bool urlEncoded = true)
    {
        var b64 = Convert.ToBase64String(payload);
        return "otpauth-migration://offline?data=" + (urlEncoded ? Uri.EscapeDataString(b64) : b64);
    }

    [Fact]
    public void Migracao_com_duas_contas_e_dados_do_lote()
    {
        var hello = "Hello!Þ­¾ï"u8.ToArray(); // bytes quaisquer
        byte[] payload =
        [
            .. Field(1, Account(hello, "ana@x.com", "Exemplo")),
            .. Field(1, Account([1, 2, 3, 4, 5], "bia", "", alg: 2, digits: 2)),
            .. Field(2, 1), .. Field(3, 2), .. Field(4, 1),
        ];
        var batch = OtpMigration.Parse(MigrationUri(payload));

        Assert.Equal(2, batch.BatchSize);
        Assert.Equal(1, batch.BatchIndex);
        Assert.Equal(2, batch.Accounts.Count);

        var a = batch.Accounts[0];
        Assert.Equal("Exemplo (ana@x.com)", a.DisplayName);
        Assert.Equal("SHA1", a.Algorithm);
        Assert.Equal(6, a.Digits);
        Assert.True(a.IsTotp);
        Assert.Equal(Convert.ToHexString(hello), Convert.ToHexString(Decode32(a.SecretBase32)));

        var b = batch.Accounts[1];
        Assert.Equal("bia", b.DisplayName);
        Assert.Equal("SHA256", b.Algorithm);
        Assert.Equal(8, b.Digits);
    }

    [Fact]
    public void Migracao_aceita_base64_sem_escape_com_mais_e_barra()
    {
        // O "+" sem escape chega como espaço na consulta; o leitor precisa tolerar.
        var secret = new byte[] { 0xFB, 0xEF, 0xBE, 0xFF, 0xFF };
        var uri = MigrationUri(Field(1, Account(secret, "x", "y")), urlEncoded: false);
        Assert.Equal(Convert.ToHexString(secret),
            Convert.ToHexString(Decode32(OtpMigration.Parse(uri).Accounts[0].SecretBase32)));
    }

    [Fact]
    public void Uri_gerada_pela_conta_e_aceita_pelo_formulario()
    {
        var acc = new OtpAccount("ana@x.com", "Ex emplo", "JBSWY3DPEHPK3PXP", "SHA256", 8, true);
        var uri = acc.ToUri();
        Assert.StartsWith("otpauth://totp/", uri);
        Assert.Contains("secret=JBSWY3DPEHPK3PXP", uri);
        Assert.Contains("algorithm=SHA256", uri);
        Assert.Contains("digits=8", uri);
        Assert.Contains("issuer=Ex%20emplo", uri);
    }

    [Theory]
    [InlineData("otpauth-migration://offline")]
    [InlineData("otpauth-migration://offline?data=@@@")]
    [InlineData("https://x")]
    public void Migracao_invalida_lanca_FormatException(string text) =>
        Assert.Throws<FormatException>(() => OtpMigration.Parse(text));

    [Fact]
    public void Migracao_truncada_lanca_FormatException()
    {
        var payload = Field(1, Account([1, 2, 3], "a", "b"));
        Assert.Throws<FormatException>(() => OtpMigration.Parse(MigrationUri(payload[..^3])));
    }

    [Fact]
    public void Migracao_HOTP_e_marcada_como_nao_TOTP()
    {
        var batch = OtpMigration.Parse(MigrationUri(Field(1, Account([1, 2, 3], "a", "b", type: 1))));
        Assert.False(batch.Accounts[0].IsTotp);
    }

    [Fact]
    public void QR_de_migracao_ponta_a_ponta()
    {
        var uri = MigrationUri(Field(1, Account([9, 8, 7, 6, 5, 4, 3, 2, 1, 0], "ana", "Banco")));
        var (px, size) = RenderQr(uri, scale: 4);
        var text = QrReader.Decode(px, size, size);
        Assert.Equal(QrContentKind.Migration, QrReader.Classify(text));
        Assert.Single(OtpMigration.Parse(text!).Accounts);
    }

    private static byte[] Decode32(string s)
    {
        const string alpha = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in s)
        {
            buffer = buffer << 5 | alpha.IndexOf(c);
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        return [.. bytes];
    }
}
