using Vault.Core.Totp;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Importação em lote de contas de verificação (otpauth://, QR de migração do Google Authenticator).</summary>
public sealed class OtpImportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-otp-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    internal static byte[] Varint(long v)
    {
        var l = new List<byte>();
        while (v >= 0x80) { l.Add((byte)(v | 0x80)); v >>= 7; }
        l.Add((byte)v);
        return [.. l];
    }
    internal static byte[] Bytes(int n, byte[] b) => [.. Varint(n << 3 | 2), .. Varint(b.Length), .. b];
    internal static byte[] Str(int n, string s) => Bytes(n, System.Text.Encoding.UTF8.GetBytes(s));
    internal static byte[] Int(int n, long v) => [.. Varint(n << 3), .. Varint(v)];

    /// <summary>QR de migração de teste (segredos falsos) com posição no lote.</summary>
    internal static string Migration(int batchSize, int batchIndex, long batchId, params (string Name, string Issuer, byte Seed)[] contas)
    {
        var payload = contas.SelectMany(c => Bytes(1,
            [.. Bytes(1, [c.Seed, 2, 3, 4, 5, 6, 7, 8, 9, 10]), .. Str(2, c.Name), .. Str(3, c.Issuer),
             .. Int(4, 1), .. Int(5, 1), .. Int(6, 2)])).ToList();
        payload.AddRange(Int(3, batchSize)); payload.AddRange(Int(4, batchIndex)); payload.AddRange(Int(5, batchId));
        return "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String([.. payload]));
    }

    [Fact]
    public void OtpAuthUri_le_emissor_conta_e_parametros()
    {
        var a = OtpAuthUri.Parse("otpauth://totp/Exemplo%3Aana%40x.com?secret=jbsw y3dp-ehpk3pxp&digits=8&period=60&algorithm=SHA-256");
        Assert.Equal("Exemplo", a.Issuer);
        Assert.Equal("ana@x.com", a.Name);
        Assert.Equal("JBSWY3DPEHPK3PXP", a.SecretBase32);
        Assert.Equal((8, 60, "SHA256", true), (a.Digits, a.Period, a.Algorithm, a.IsTotp));
    }

    [Theory]
    [InlineData("https://exemplo.com")]
    [InlineData("otpauth://totp/x")]
    [InlineData("otpauth://totp/x?secret=!!!")]
    [InlineData("otpauth://foo/x?secret=JBSWY3DPEHPK3PXP")]
    public void OtpAuthUri_recusa_texto_invalido(string texto) =>
        Assert.Throws<FormatException>(() => OtpAuthUri.Parse(texto));

    [Fact]
    public void Sessao_junta_lotes_evita_repetidas_e_diz_o_que_falta()
    {
        var s = new OtpImportSession();
        var r1 = s.AddText(Migration(3, 0, 777, ("GitHub:ana", "GitHub", 1), ("bia", "Banco", 2)));
        Assert.Equal(2, r1.Added);
        Assert.Equal("Faltam os QR 2 e 3 de 3 da exportação.", s.MissingBatchNote);

        var rep = s.AddText(Migration(3, 0, 777, ("GitHub:ana", "GitHub", 1))); // mesmo QR lido de novo
        Assert.Equal((0, 1), (rep.Added, rep.Duplicates));

        s.AddText(Migration(3, 2, 777, ("c", "Nuvem", 3)));
        Assert.Equal("Faltam o QR 2 de 3 da exportação.", s.MissingBatchNote);
        s.AddText(Migration(3, 1, 777, ("d", "Chat", 4)));
        Assert.Null(s.MissingBatchNote);
        Assert.Equal(4, s.Accounts.Count);
    }

    [Fact]
    public void Sessao_aceita_varios_otpauth_em_linhas_inclusive_HOTP()
    {
        var s = new OtpImportSession();
        var r = s.AddText("""
            otpauth://totp/A:um?secret=JBSWY3DPEHPK3PXP&issuer=A
            lixo qualquer
            otpauth://hotp/B:dois?secret=GEZDGNBVGY3TQOJQ&counter=1
            otpauth://totp/C:tres?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ
            """);
        Assert.Equal((3, 0, 0), (r.Added, r.Duplicates, r.Unsupported));
        var hotp = s.Accounts.Single(a => !a.IsTotp);
        Assert.Equal(("dois", 1), (hotp.AccountName, hotp.Counter));
        Assert.Throws<FormatException>(() => s.AddText("nada aqui"));
    }

    [Fact]
    public async Task Importa_cria_entradas_no_grupo_e_pula_segredo_que_o_banco_ja_tem()
    {
        using var vm = new VaultManager();
        using var cred = new VaultCredentials("senha-de-teste");
        var vault = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx")), cred, "Teste");
        var group = vm.CreateGroup(vault.Id, "2FA", null);

        var s = new OtpImportSession();
        s.AddText(Migration(1, 0, 0, ("GitHub:ana", "GitHub", 1), ("bia", "", 2)));

        var r = vm.ImportOtpAccounts(vault.Id, group, s.Accounts);
        Assert.Equal((2, 0), (r.Created, r.SkippedExisting));

        var gh = vm.Search("GitHub").Single();
        Assert.Equal("ana", gh.UserName);          // sem o prefixo "GitHub:" repetido
        Assert.EndsWith("2FA", gh.GroupPath);
        Assert.NotNull(vm.GetTotp(gh, DateTimeOffset.UnixEpoch).Code);
        Assert.Equal("bia", vm.Search("bia").Single().Title); // sem emissor: título = conta

        var again = vm.ImportOtpAccounts(vault.Id, group, s.Accounts);
        Assert.Equal((0, 2), (again.Created, again.SkippedExisting));
        Assert.Equal(2, vm.GetExistingTotpSecrets(vault.Id).Count);
    }
}
