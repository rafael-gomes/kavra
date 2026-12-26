using Vault.Core.AutoType;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

public sealed class AutoTypeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-at-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string? Fields(string name) => name switch
    {
        "USERNAME" => "ana", "PASSWORD" => "s3nh@{x}", "TITLE" => "Site", "URL" => "https://x.com",
        "NOTES" => "l1\nl2", "TOTP" => "123456", "S:Pin" => "9999", _ => null,
    };

    private static IReadOnlyList<AutoTypeStep> Parse(string t) => AutoTypeSequence.Parse(t, Fields);

    [Fact]
    public void Sequencia_padrao_digita_usuario_tab_senha_enter()
    {
        Assert.Equal<AutoTypeStep>(
            [new TypeText("ana"), new PressKey(AutoTypeKey.Tab), new TypeText("s3nh@{x}"), new PressKey(AutoTypeKey.Enter)],
            Parse(AutoTypeSequence.DefaultSequence));
    }

    [Fact]
    public void Valor_com_chaves_e_simbolos_e_digitado_literalmente_sem_reinterpretar()
    {
        // A senha contém "{x}" e "@": não pode virar comando.
        var steps = Parse("{PASSWORD}");
        Assert.Equal<AutoTypeStep>([new TypeText("s3nh@{x}")], steps);
    }

    [Fact]
    public void Quebra_de_linha_no_valor_vira_Enter()
    {
        Assert.Equal<AutoTypeStep>(
            [new TypeText("l1"), new PressKey(AutoTypeKey.Enter), new TypeText("l2")], Parse("{NOTES}"));
    }

    [Fact]
    public void Campo_personalizado_totp_e_repeticao()
    {
        Assert.Equal<AutoTypeStep>(
            [new TypeText("9999"), new PressKey(AutoTypeKey.Tab), new PressKey(AutoTypeKey.Tab), new TypeText("123456")],
            Parse("{S:Pin}{TAB 2}{TOTP}"));
    }

    [Fact]
    public void Pausas_e_atraso_entre_teclas()
    {
        Assert.Equal<AutoTypeStep>(
            [new SetKeyDelay(50), new Pause(500), new TypeText("ana")], Parse("{DELAY=50}{DELAY 500}{USERNAME}"));
    }

    [Fact]
    public void Modificadores_valem_so_para_a_proxima_tecla()
    {
        Assert.Equal<AutoTypeStep>(
            [new PressChar('a', AutoTypeModifiers.Ctrl), new TypeText("b"),
             new PressKey(AutoTypeKey.F5, AutoTypeModifiers.Alt | AutoTypeModifiers.Shift)],
            Parse("^ab%+{F5}"));
    }

    [Fact]
    public void Literais_de_chaves_e_modificadores()
    {
        Assert.Equal<AutoTypeStep>([new TypeText("{}+^%~()")], Parse("{{}{}}{+}{^}{%}{~}{(}{)}"));
    }

    [Fact]
    public void Til_e_Enter_e_clearfield_limpa_o_campo()
    {
        Assert.Equal<AutoTypeStep>([new PressKey(AutoTypeKey.Enter)], Parse("~"));
        Assert.Equal<AutoTypeStep>([new PressChar('a', AutoTypeModifiers.Ctrl), new PressKey(AutoTypeKey.Backspace)],
            Parse("{CLEARFIELD}"));
    }

    [Theory]
    [InlineData("{FOO}")]
    [InlineData("{S:Inexistente}")]
    [InlineData("{USERNAME")]
    [InlineData("^")]
    [InlineData("^{PASSWORD}")]
    [InlineData("{TAB 0}")]
    [InlineData("{TAB 999}")]
    [InlineData("{DELAY abc}")]
    [InlineData("{DELAY 99999}")]
    [InlineData("^(ab)")]
    public void Sequencia_invalida_lanca_antes_de_digitar_qualquer_coisa(string seq)
    {
        Assert.Throws<AutoTypeSequenceException>(() => Parse(seq));
    }

    [Fact]
    public void ToString_do_texto_nao_vaza_o_conteudo()
    {
        Assert.DoesNotContain("s3nh", new TypeText("s3nh@").ToString());
    }

    [Theory]
    [InlineData("*Chrome*", "Entrar - Google Chrome", true)]
    [InlineData("Banco*", "Banco do Brasil", true)]
    [InlineData("Banco*", "Meu Banco", false)]
    [InlineData("//^(Entrar|Login) -", "Login - Site", true)]
    [InlineData("//[", "qualquer", false)] // regex inválida não quebra
    [InlineData("", "x", false)]
    public void Janela_casa_por_curinga_ou_regex(string pattern, string title, bool esperado)
    {
        Assert.Equal(esperado, AutoTypeWindowMatcher.IsMatch(pattern, title));
    }

    private async Task<(VaultManager Vm, EntryRef Entry)> NewAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials("senha-de-teste");
        var vault = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx")), cred, "Teste");
        return (vm, vm.AddEntry(vault.Id, "GitHub", "rafael-teste", "senha-falsa", "https://github.com", ""));
    }

    [Fact]
    public async Task Entrada_nova_usa_a_sequencia_padrao_e_digita_usuario_e_senha()
    {
        var (vm, e) = await NewAsync();
        var steps = vm.BuildAutoType(e, null, DateTimeOffset.UnixEpoch);
        Assert.Equal<AutoTypeStep>(
            [new TypeText("rafael-teste"), new PressKey(AutoTypeKey.Tab), new TypeText("senha-falsa"),
             new PressKey(AutoTypeKey.Enter)], steps);
        Assert.True(vm.GetAutoType(e).Enabled);
    }

    [Fact]
    public async Task Sequencia_propria_e_associacao_por_janela_persistem_e_geram_historico()
    {
        var (vm, e) = await NewAsync();
        vm.SetAutoType(e, new AutoTypeSettings(true, "{PASSWORD}{ENTER}",
            [new AutoTypeWindowRule("*Terminal*", "{USERNAME}{TAB}{PASSWORD}")]));

        Assert.Equal<AutoTypeStep>([new TypeText("senha-falsa"), new PressKey(AutoTypeKey.Enter)],
            vm.BuildAutoType(e, "Outra janela", DateTimeOffset.UnixEpoch));
        Assert.Equal<AutoTypeStep>(
            [new TypeText("rafael-teste"), new PressKey(AutoTypeKey.Tab), new TypeText("senha-falsa")],
            vm.BuildAutoType(e, "meu Terminal", DateTimeOffset.UnixEpoch));
        Assert.Equal(1, vm.GetDetails(e).HistoryCount);

        // Gravar o mesmo valor de novo não cria histórico.
        vm.SetAutoType(e, vm.GetAutoType(e));
        Assert.Equal(1, vm.GetDetails(e).HistoryCount);
    }

    [Fact]
    public async Task Sequencia_ou_regex_invalida_e_recusada_e_nada_muda()
    {
        var (vm, e) = await NewAsync();
        Assert.Throws<AutoTypeSequenceException>(() => vm.SetAutoType(e, new AutoTypeSettings(true, "{NADA}", [])));
        Assert.Throws<ArgumentException>(() => vm.SetAutoType(e, new AutoTypeSettings(true, "", [new AutoTypeWindowRule("//[", "")])));
        Assert.Equal(AutoTypeSettings.Default, vm.GetAutoType(e) with { Associations = [] });
        Assert.Equal(0, vm.GetDetails(e).HistoryCount);
    }

    [Fact]
    public async Task Auto_type_desligado_nao_digita_nem_aparece_na_busca_por_janela()
    {
        var (vm, e) = await NewAsync();
        Assert.Single(vm.FindByWindow("GitHub - Entrar"));
        vm.SetAutoType(e, new AutoTypeSettings(false, "", []));
        Assert.Empty(vm.FindByWindow("GitHub - Entrar"));
        Assert.Throws<AutoTypeSequenceException>(() => vm.BuildAutoType(e, null, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public async Task Busca_por_janela_acha_pelo_titulo_pelo_site_ou_pela_associacao()
    {
        var (vm, e) = await NewAsync();
        Assert.Single(vm.FindByWindow("Sign in to GitHub"));        // título da entrada
        Assert.Single(vm.FindByWindow("Entrar - github.com"));      // host da URL
        Assert.Empty(vm.FindByWindow("Calculadora"));
        vm.SetAutoType(e, new AutoTypeSettings(true, "", [new AutoTypeWindowRule("Calculadora", "")]));
        Assert.Single(vm.FindByWindow("Calculadora"));
        Assert.Empty(vm.FindByWindow(""));
    }

    [Fact]
    public async Task Totp_ausente_da_erro_claro_e_edicao_aplica_auto_type_junto()
    {
        var (vm, e) = await NewAsync();
        vm.UpdateEntry(e, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", "",
            AutoType: new AutoTypeSettings(true, "{TOTP}", [])));
        var ex = Assert.Throws<AutoTypeSequenceException>(() => vm.BuildAutoType(e, null, DateTimeOffset.UnixEpoch));
        Assert.Contains("TOTP", ex.Message);

        vm.UpdateEntry(e, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", "",
            Totp: "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"));
        Assert.Equal<AutoTypeStep>([new TypeText(vm.GetTotp(e, DateTimeOffset.FromUnixTimeSeconds(59)).Code)],
            vm.BuildAutoType(e, null, DateTimeOffset.FromUnixTimeSeconds(59)));
    }
}
