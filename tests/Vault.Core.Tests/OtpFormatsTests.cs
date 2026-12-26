using Vault.Core.Totp;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>HOTP (código por contador) e importação de exportações JSON do Aegis, andOTP e Bitwarden.</summary>
public sealed class OtpFormatsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-otpfmt-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Segredo ASCII "12345678901234567890" em base32: o dos vetores de teste do RFC 4226.</summary>
    private const string RfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    private async Task<(VaultManager Vm, Guid Id)> NovoBancoAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials("senha-de-teste");
        var v = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, $"{Guid.NewGuid():N}.kdbx")), cred, "Teste");
        return (vm, v.Id);
    }

    // ---- HOTP ---------------------------------------------------------------------------------------

    [Fact]
    public async Task HOTP_gera_os_codigos_do_RFC4226_e_avanca_o_contador_gravado()
    {
        var (vm, id) = await NovoBancoAsync();
        using var _ = vm;
        var s = new OtpImportSession();
        s.AddText($"otpauth://hotp/Banco:ana?secret={RfcSecret}&counter=0&issuer=Banco");
        Assert.Equal(1, vm.ImportOtpAccounts(id, null, s.Accounts).Created);

        var e = vm.Search("Banco").Single();
        Assert.True(vm.GetDetails(e).IsHotp);
        string[] esperado = ["755224", "287082", "359152", "969429", "338314", "254676"]; // contadores 0..5 (RFC 4226, apêndice D)
        for (int i = 0; i < esperado.Length; i++)
        {
            var h = vm.NextHotp(e);
            Assert.Equal((esperado[i], (long)i), (h.Code, h.Counter));
        }
        Assert.Contains("counter=6", vm.GetTotpSetup(e));
    }

    [Fact]
    public async Task HOTP_sem_parametro_counter_comeca_no_zero_e_TOTP_nao_aceita_NextHotp()
    {
        var (vm, id) = await NovoBancoAsync();
        using var _ = vm;
        var h = vm.CreateEntry(id, new EntryEdit("Sem contador", "", "", "", "", Totp: $"otpauth://hotp/x?secret={RfcSecret}"));
        Assert.Equal("755224", vm.NextHotp(h).Code);
        Assert.Contains("counter=1", vm.GetTotpSetup(h));

        var t = vm.CreateEntry(id, new EntryEdit("Por tempo", "", "", "", "", Totp: $"otpauth://totp/x?secret={RfcSecret}"));
        Assert.False(vm.GetDetails(t).IsHotp);
        Assert.Throws<InvalidOperationException>(() => vm.NextHotp(t));
        Assert.Throws<NotSupportedException>(() => vm.GetTotp(h, DateTimeOffset.UnixEpoch)); // HOTP não passa pelo caminho do relógio
    }

    [Fact]
    public async Task HOTP_gravado_no_arquivo_continua_do_contador_certo_ao_reabrir()
    {
        var path = Path.Combine(_dir, "persist.kdbx");
        var loc = new VaultLocation(new LocalFileStorageProvider(), path);
        Guid id;
        using (var vm = new VaultManager())
        {
            using var cred = new VaultCredentials("senha-de-teste");
            id = (await vm.CreateAsync(loc, cred, "Teste")).Id;
            var e = vm.CreateEntry(id, new EntryEdit("Token", "", "", "", "", Totp: $"otpauth://hotp/x?secret={RfcSecret}&counter=2"));
            Assert.Equal("359152", vm.NextHotp(e).Code);
            await vm.SaveAsync(id);
        }
        using var vm2 = new VaultManager();
        using var cred2 = new VaultCredentials("senha-de-teste");
        await vm2.OpenAsync(loc, cred2);
        var again = vm2.Search("Token").Single();
        Assert.Equal("969429", vm2.NextHotp(again).Code); // contador 3
    }

    [Fact]
    public async Task HOTP_com_algoritmo_diferente_de_SHA1_nao_gasta_contador()
    {
        var (vm, id) = await NovoBancoAsync();
        using var _ = vm;
        var e = vm.CreateEntry(id, new EntryEdit("SHA256", "", "", "", "", Totp: $"otpauth://hotp/x?secret={RfcSecret}&algorithm=SHA256&counter=4"));
        Assert.Throws<NotSupportedException>(() => vm.NextHotp(e));
        Assert.Contains("counter=4", vm.GetTotpSetup(e));
    }

    [Fact]
    public void Migracao_do_Google_com_HOTP_traz_o_contador()
    {
        // type = 1 (HOTP), campo 7 = contador
        var conta = OtpImportTests.Bytes(1, [.. OtpImportTests.Bytes(1, [1, 2, 3, 4, 5]), .. OtpImportTests.Str(2, "tok"), .. OtpImportTests.Str(3, "Cofre"),
            .. OtpImportTests.Int(4, 1), .. OtpImportTests.Int(5, 1), .. OtpImportTests.Int(6, 1), .. OtpImportTests.Int(7, 42)]);
        var uri = "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String(conta));
        var a = OtpMigration.Parse(uri).Accounts.Single();
        Assert.False(a.IsTotp);
        Assert.Equal(42, a.Counter);
        Assert.StartsWith("otpauth://hotp/", a.ToUri());
        Assert.Contains("counter=42", a.ToUri());
        Assert.Equal(42, OtpAuthUri.Parse(a.ToUri()).Counter); // ida e volta
    }

    // ---- Aegis --------------------------------------------------------------------------------------

    private const string AegisSimples = """
        {"version":1,"header":{"slots":null,"params":null},"db":{"version":2,"entries":[
          {"type":"totp","uuid":"1","name":"ana@x.com","issuer":"GitHub","info":{"secret":"JBSWY3DPEHPK3PXP","algo":"SHA1","digits":6,"period":30}},
          {"type":"hotp","name":"bia","issuer":"Banco","info":{"secret":"GEZDGNBVGY3TQOJQ","algo":"SHA1","digits":8,"counter":7}},
          {"type":"steam","name":"jogo","issuer":"Steam","info":{"secret":"JBSWY3DPEHPK3PXP","algo":"SHA1","digits":5,"period":30}},
          {"type":"totp","name":"quebrada","issuer":"X","info":{"secret":"!!!","algo":"SHA1","digits":6,"period":30}}
        ]}}
        """;

    [Fact]
    public void Aegis_em_texto_simples_le_TOTP_e_HOTP_e_pula_Steam_e_segredo_invalido()
    {
        var r = new OtpImportSession().AddText(AegisSimples);
        Assert.Equal(("Aegis", 2, 2), (r.Format, r.Added, r.Unsupported));

        var s = new OtpImportSession();
        s.AddText(AegisSimples);
        var gh = s.Accounts.Single(a => a.Issuer == "GitHub");
        Assert.Equal(("ana@x.com", "JBSWY3DPEHPK3PXP", true), (gh.Name, gh.SecretBase32, gh.IsTotp));
        var banco = s.Accounts.Single(a => a.Issuer == "Banco");
        Assert.Equal((false, 8, 7L), (banco.IsTotp, banco.Digits, banco.Counter));
    }

    [Fact]
    public void Aegis_criptografado_e_recusado_com_orientacao()
    {
        var ex = Assert.Throws<FormatException>(() => new OtpImportSession().AddText(
            """{"version":1,"header":{"slots":[{"type":1}],"params":{"nonce":"a","tag":"b"}},"db":"QUJD"}"""));
        Assert.Contains("criptografada", ex.Message);
        Assert.Contains("Texto simples", ex.Message);
    }

    // ---- andOTP -------------------------------------------------------------------------------------

    [Fact]
    public void AndOTP_em_texto_simples_le_a_lista_de_contas()
    {
        var s = new OtpImportSession();
        var r = s.AddText("""
            [{"secret":"JBSWY3DPEHPK3PXP","issuer":"Nuvem","label":"Nuvem:caio","digits":6,"type":"TOTP","algorithm":"SHA1","thumbnail":"Default","last_used":0,"period":30,"tags":[]},
             {"secret":"GEZDGNBVGY3TQOJQ","issuer":"","label":"token","digits":6,"type":"HOTP","algorithm":"SHA1","counter":3,"tags":[]},
             {"secret":"JBSWY3DPEHPK3PXP","issuer":"Jogo","label":"s","digits":5,"type":"STEAM","algorithm":"SHA1","period":30}]
            """);
        Assert.Equal(("andOTP", 2, 1), (r.Format, r.Added, r.Unsupported));
        Assert.Equal("caio", s.Accounts[0].AccountName); // tira o "Nuvem:" repetido
        Assert.Equal((false, 3L), (s.Accounts[1].IsTotp, s.Accounts[1].Counter));
    }

    // ---- Bitwarden ----------------------------------------------------------------------------------

    private const string BitwardenSimples = """
        {"encrypted":false,"folders":[],"items":[
          {"type":1,"name":"Loja","login":{"username":"ana","password":"segredo","totp":"otpauth://totp/Loja:ana?secret=JBSWY3DPEHPK3PXP&issuer=Loja"}},
          {"type":1,"name":"Rede","login":{"username":"bia","password":"x","totp":"gezd gnbv gy3t qojq"}},
          {"type":1,"name":"Jogo","login":{"username":"c","totp":"steam://JBSWY3DPEHPK3PXP"}},
          {"type":1,"name":"Sem 2FA","login":{"username":"d","password":"y","totp":null}},
          {"type":2,"name":"Nota segura","secureNote":{"type":0}}
        ]}
        """;

    [Fact]
    public void Bitwarden_le_so_itens_com_TOTP_e_nunca_traz_a_senha()
    {
        var s = new OtpImportSession();
        var r = s.AddText(BitwardenSimples);
        Assert.Equal(("Bitwarden", 2, 1), (r.Format, r.Added, r.Unsupported));
        Assert.Equal(("Loja", "ana"), (s.Accounts[0].Issuer, s.Accounts[0].AccountName));
        Assert.Equal(("Rede", "bia", "GEZDGNBVGY3TQOJQ"), (s.Accounts[1].Issuer, s.Accounts[1].Name, s.Accounts[1].SecretBase32));
        Assert.DoesNotContain(s.Accounts, a => a.ToUri().Contains("segredo"));
    }

    [Fact]
    public void Bitwarden_criptografado_ou_sem_TOTP_e_recusado()
    {
        var ex = Assert.Throws<FormatException>(() => new OtpImportSession().AddText("""{"encrypted":true,"items":[]}"""));
        Assert.Contains("criptografada", ex.Message);
        Assert.Throws<FormatException>(() => new OtpImportSession().AddText("""{"encrypted":false,"items":[{"type":1,"name":"a","login":{"username":"u"}}]}"""));
    }

    // ---- Comum --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("{ não é json")]
    [InlineData("""{"qualquer":"coisa"}""")]
    [InlineData("[]")]
    public void JSON_invalido_ou_desconhecido_vira_FormatException(string texto) =>
        Assert.Throws<FormatException>(() => new OtpImportSession().AddText(texto));

    [Fact]
    public async Task Importar_do_arquivo_cria_entradas_e_nao_repete_o_que_o_banco_ja_tem()
    {
        var (vm, id) = await NovoBancoAsync();
        using var _ = vm;
        var s = new OtpImportSession();
        s.AddText(AegisSimples);
        Assert.Equal((2, 0), (vm.ImportOtpAccounts(id, null, s.Accounts).Created, 0));
        var gh = vm.Search("GitHub").Single();
        Assert.False(vm.GetDetails(gh).IsHotp);
        Assert.True(vm.GetDetails(vm.Search("Banco").Single()).IsHotp);

        var again = vm.ImportOtpAccounts(id, null, s.Accounts);
        Assert.Equal((0, 2), (again.Created, again.SkippedExisting)); // HOTP também conta como já existente
    }
}
