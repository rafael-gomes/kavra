using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Detalhe completo da entrada: campos personalizados, tags, validade, TOTP, anexos, histórico, grupos.</summary>
public sealed class EntryDetailsTests : IDisposable
{
    private const string Password = "senha-de-teste";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-det-").FullName;
    private readonly LocalFileStorageProvider _local = new();
    private VaultLocation Loc => new(_local, Path.Combine(_dir, "banco.kdbx"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(VaultManager Vm, OpenVault Vault, EntryRef Entry)> NewVaultAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        var vault = await vm.CreateAsync(Loc, cred, "Teste");
        var entry = vm.AddEntry(vault.Id, "GitHub", "rafael-teste", "senha-falsa", "https://github.com", "nota");
        return (vm, vault, entry);
    }

    private static EntryEdit Basic(string title = "GitHub") => new(title, "rafael-teste", null, "https://github.com", "nota");

    private async Task<(VaultManager Vm, EntryRef Entry)> ReopenAsync(string title)
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        await vm.OpenAsync(Loc, cred);
        return (vm, vm.Search(title).Single());
    }

    [Theory]
    // Vetores do RFC 6238 (SHA-1, segredo ASCII "12345678901234567890", 8 dígitos).
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    public async Task Totp_confere_com_os_vetores_do_RFC_6238(long unix, string esperado)
    {
        var (vm, vault, e) = await NewVaultAsync();
        using var _ = vm;
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // base32 de "12345678901234567890"
        vm.UpdateEntry(e, Basic() with { Totp = $"otpauth://totp/GitHub?secret={secret}&digits=8&period=30" });

        var code = vm.GetTotp(e, DateTimeOffset.FromUnixTimeSeconds(unix));
        Assert.Equal(esperado, code.Code);
        Assert.Equal(30, code.Period);
        Assert.Equal(30 - (int)(unix % 30), code.SecondsRemaining);
    }

    [Fact]
    public async Task Pastas_saem_em_ordem_alfabetica_em_cada_nivel()
    {
        var (vm, vault, _) = await NewVaultAsync();
        using var _ = vm;
        var z = vm.CreateGroup(vault.Id, "Zeta");
        vm.CreateGroup(vault.Id, "alfa");
        vm.CreateGroup(vault.Id, "Ébano");
        vm.CreateGroup(vault.Id, "Beta");
        vm.CreateGroup(vault.Id, "z2", z);
        vm.CreateGroup(vault.Id, "a1", z);

        var names = vm.GetGroups(vault.Id).Skip(1).Select(g => g.Name).ToList();
        Assert.Equal(["alfa", "Beta", "Ébano", "Zeta", "a1", "z2"], names); // irmãos por nome; filhos logo após o pai
    }

    [Fact]
    public async Task Lista_as_entradas_com_codigo_de_todos_os_bancos_fora_da_lixeira()
    {
        var (vm, vault, e) = await NewVaultAsync();
        using var _ = vm;
        vm.UpdateEntry(e, Basic() with { Totp = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" });
        var banco = vm.AddEntry(vault.Id, "Banco", "u", "s", "", "");
        vm.UpdateEntry(banco, new EntryEdit("Banco", "u", null, "", "", Totp: "otpauth://hotp/Banco?secret=GEZDGNBVGY3TQOJQ&counter=3"));
        var lixo = vm.AddEntry(vault.Id, "Antiga", "u", "s", "", "");
        vm.UpdateEntry(lixo, new EntryEdit("Antiga", "u", null, "", "", Totp: "GEZDGNBVGY3TQOJQ"));
        vm.DeleteEntry(lixo);
        vm.AddEntry(vault.Id, "Sem código", "u", "s", "", "");

        var list = vm.ListOtpEntries();
        Assert.Equal(["Banco", "GitHub"], list.Select(x => x.Entry.Title));
        Assert.True(list[0].IsHotp);
        Assert.False(list[1].IsHotp);
    }

    [Fact]
    public async Task Totp_aceita_segredo_puro_com_espacos_e_minusculas_e_persiste()
    {
        var (vm, vault, e) = await NewVaultAsync();
        vm.UpdateEntry(e, Basic() with { Totp = "gezd gnbv gy3t qojq gezd gnbv gy3t qojq" });
        var at = DateTimeOffset.FromUnixTimeSeconds(59);
        var c6 = vm.GetTotp(e, at);
        Assert.Equal("287082", c6.Code); // 6 dígitos = últimos 6 do vetor de 8
        Assert.StartsWith("otpauth://totp/", vm.GetTotpSetup(e));
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, e2) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Equal("287082", vm2.GetTotp(e2, at).Code);
        Assert.True(vm2.GetDetails(e2).HasTotp);

        vm2.UpdateEntry(e2, Basic() with { Totp = "" }); // remove
        Assert.False(vm2.GetDetails(e2).HasTotp);
        Assert.Throws<InvalidOperationException>(() => vm2.GetTotp(e2, at));
    }

    [Fact]
    public async Task Totp_rejeita_chave_invalida_e_algoritmo_nao_suportado()
    {
        var (vm, _, e) = await NewVaultAsync();
        using var _ = vm;
        Assert.Throws<FormatException>(() => vm.UpdateEntry(e, Basic() with { Totp = "!!! não é base32 !!!" }));
        Assert.Throws<NotSupportedException>(() =>
        {
            vm.UpdateEntry(e, Basic() with { Totp = "otpauth://totp/x?secret=GEZDGNBVGY3TQOJQ&algorithm=SHA256" });
            vm.GetTotp(e, DateTimeOffset.UnixEpoch);
        });
    }

    [Fact]
    public async Task Campos_personalizados_protegidos_e_nao_protegidos_persistem()
    {
        var (vm, vault, e) = await NewVaultAsync();
        vm.UpdateEntry(e, Basic() with
        {
            CustomFields = [new("PIN", "1234", true), new("Servidor", "srv.example.com", false)],
        });
        var d = vm.GetDetails(e);
        Assert.Equal(["PIN", "Servidor"], d.CustomFields.Select(f => f.Name));
        Assert.Null(d.CustomFields[0].Value); // protegido: não vem no detalhe
        Assert.True(d.CustomFields[0].IsProtected);
        Assert.Equal("srv.example.com", d.CustomFields[1].Value);
        Assert.Equal("1234", vm.ReadField(e, "PIN"));
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, e2) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Equal("1234", vm2.ReadField(e2, "PIN"));
        Assert.True(vm2.GetDetails(e2).CustomFields[0].IsProtected);

        // A lista substitui: o que não está nela é removido; reservados e nomes repetidos são recusados.
        vm2.UpdateEntry(e2, Basic() with { CustomFields = [new("Servidor", "outro", false)] });
        Assert.Equal(["Servidor"], vm2.GetDetails(e2).CustomFields.Select(f => f.Name));
        Assert.Throws<ArgumentException>(() => vm2.UpdateEntry(e2, Basic() with { CustomFields = [new("Password", "x", false)] }));
        Assert.Throws<ArgumentException>(() => vm2.UpdateEntry(e2, Basic() with { CustomFields = [new("A", "1", false), new("A", "2", false)] }));
        Assert.Throws<ArgumentException>(() => vm2.UpdateEntry(e2, Basic() with { CustomFields = [new("  ", "1", false)] }));
    }

    [Fact]
    public async Task Tags_e_validade_persistem_e_aparecem_na_busca()
    {
        var (vm, vault, e) = await NewVaultAsync();
        var vence = new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        vm.UpdateEntry(e, Basic() with { Tags = ["trabalho", " dev ", "trabalho", ""], Expires = true, ExpiryUtc = vence });
        var d = vm.GetDetails(e);
        Assert.Equal(["dev", "trabalho"], d.Tags);
        Assert.True(d.Expires);
        Assert.Equal(vence, d.ExpiryUtc);
        Assert.Single(vm.Search("trabalho")); // a busca já olhava as tags
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, e2) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Equal(vence, vm2.GetDetails(e2).ExpiryUtc);
        vm2.UpdateEntry(e2, Basic() with { Expires = false });
        Assert.False(vm2.GetDetails(e2).Expires);
        Assert.Null(vm2.GetDetails(e2).ExpiryUtc);
    }

    [Fact]
    public async Task Anexos_ida_e_volta_substituir_e_remover()
    {
        var (vm, vault, e) = await NewVaultAsync();
        byte[] a = [1, 2, 3, 4, 5], b = [9, 9];
        vm.UpdateEntry(e, Basic() with { Attachments = [new("chave.txt", a), new("nota.bin", b)] });
        Assert.Equal([("chave.txt", 5L), ("nota.bin", 2L)], vm.GetAttachments(e).Select(x => (x.Name, x.Size)));
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, e2) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Equal(a, vm2.ReadAttachment(e2, "chave.txt"));

        // Data null mantém; ausente na lista remove; Data novo substitui.
        vm2.UpdateEntry(e2, Basic() with { Attachments = [new("chave.txt", null)] });
        Assert.Equal(["chave.txt"], vm2.GetAttachments(e2).Select(x => x.Name));
        Assert.Equal(a, vm2.ReadAttachment(e2, "chave.txt"));
        vm2.UpdateEntry(e2, Basic() with { Attachments = [new("chave.txt", [7])] });
        Assert.Equal([7], vm2.ReadAttachment(e2, "chave.txt"));
        Assert.Throws<KeyNotFoundException>(() => vm2.UpdateEntry(e2, Basic() with { Attachments = [new("fantasma", null)] }));
        Assert.Throws<KeyNotFoundException>(() => vm2.ReadAttachment(e2, "nao-existe"));
    }

    [Fact]
    public async Task Historico_lista_versoes_le_senha_antiga_e_restaura()
    {
        var (vm, _, e) = await NewVaultAsync();
        using var _ = vm;
        Assert.Empty(vm.GetHistory(e));

        vm.UpdateEntry(e, Basic("GitHub 2") with { Password = "senha-2" });
        vm.UpdateEntry(e, Basic("GitHub 3") with { Password = "senha-3" });
        var hist = vm.GetHistory(e);
        Assert.Equal(2, hist.Count);
        Assert.Equal(2, vm.GetDetails(e).HistoryCount);

        var primeira = hist.Single(h => h.Title == "GitHub");
        Assert.Equal("senha-falsa", vm.ReadHistoryField(e, primeira.Index));

        vm.RestoreHistory(e, primeira.Index);
        Assert.Equal("senha-falsa", vm.ReadField(e));
        Assert.Equal("GitHub", vm.Search("GitHub").Single(x => x.EntryId == e.EntryId).Title);
        Assert.Equal(3, vm.GetHistory(e).Count); // a versão "GitHub 3" também foi guardada
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.RestoreHistory(e, 99));
    }

    [Fact]
    public async Task Grupos_criar_listar_mover_entrada_e_nova_entrada_em_grupo()
    {
        var (vm, vault, e) = await NewVaultAsync();
        var redes = vm.CreateGroup(vault.Id, "Redes");
        var dev = vm.CreateGroup(vault.Id, "Dev", redes);

        var groups = vm.GetGroups(vault.Id);
        Assert.Equal(["Teste", "Teste / Redes", "Teste / Redes / Dev"], groups.Select(g => g.Path));
        Assert.Equal([0, 1, 2], groups.Select(g => g.Depth));
        Assert.Equal("Teste", vm.GetDetails(e).GroupPath);

        vm.UpdateEntry(e, Basic() with { GroupId = dev });
        Assert.Equal("Teste / Redes / Dev", vm.GetDetails(e).GroupPath);
        Assert.Single(vm.Search("GitHub")); // mover não duplica nem esconde

        var nova = vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", "", GroupId: redes, Tags: ["chat"]));
        Assert.Equal("Teste / Redes", vm.GetDetails(nova).GroupPath);
        Assert.Equal(["chat"], vm.GetDetails(nova).Tags);
        Assert.Empty(vm.GetHistory(nova)); // criar não gera histórico

        // Lixeira não aparece como destino.
        vm.DeleteEntry(nova);
        Assert.DoesNotContain(vm.GetGroups(vault.Id), g => g.Name.Contains("Lixeira"));
        Assert.Throws<ArgumentException>(() => vm.CreateGroup(vault.Id, "  "));
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, e2) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Equal("banco / Redes / Dev", vm2.GetDetails(e2).GroupPath); // reaberto: o nome vem do arquivo
    }

    [Fact]
    public async Task Editar_sem_mudar_nada_nao_cria_historico_mesmo_com_todos_os_campos()
    {
        var (vm, vault, e) = await NewVaultAsync();
        using var _ = vm;
        var tudo = Basic() with
        {
            ExtraUrls = [], CustomFields = [new("PIN", "1", true)], Tags = ["a"], Expires = false,
            GroupId = vm.GetDetails(e).GroupId, Totp = "", Attachments = [],
        };
        vm.UpdateEntry(e, tudo);
        Assert.Equal(1, vm.GetHistory(e).Count); // mudou (PIN/tag): uma versão guardada
        await vm.SaveAsync(vault.Id);

        vm.UpdateEntry(e, tudo); // igual ao estado atual
        Assert.Equal(1, vm.GetHistory(e).Count);
        Assert.False(vault.HasUnsavedChanges);
    }

    [Fact]
    public async Task Edicao_invalida_nao_altera_nada()
    {
        var (vm, vault, e) = await NewVaultAsync();
        using var _ = vm;
        await vm.SaveAsync(vault.Id);

        // Título novo + campo inválido: a exceção vem antes de qualquer alteração.
        Assert.Throws<ArgumentException>(() =>
            vm.UpdateEntry(e, Basic("Título que não pode vazar") with { CustomFields = [new("Password", "x", false)] }));
        Assert.Throws<FormatException>(() => vm.UpdateEntry(e, Basic("Outro") with { Totp = "!!!" }));
        Assert.Throws<KeyNotFoundException>(() => vm.UpdateEntry(e, Basic("Outro") with { GroupId = "00" }));
        Assert.Equal("GitHub", vm.Search("GitHub").Single().Title);
        Assert.False(vault.HasUnsavedChanges);
        Assert.Empty(vm.GetHistory(e));
        Assert.Throws<FormatException>(() =>
            vm.CreateEntry(vault.Id, new EntryEdit("Nova", "u", "p", "", "", Totp: "!!!")));
        Assert.Empty(vm.Search("Nova"));
    }

    [Fact]
    public async Task Arvore_conta_entradas_busca_no_grupo_e_nos_subgrupos()
    {
        var (vm, vault, e) = await NewVaultAsync(); // GitHub na raiz
        var redes = vm.CreateGroup(vault.Id, "Redes");
        var dev = vm.CreateGroup(vault.Id, "Dev", redes);
        vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", "", GroupId: redes));
        vm.CreateEntry(vault.Id, new EntryEdit("Gitea", "eu", "pw", "", "", GroupId: dev));
        var lixo = vm.CreateEntry(vault.Id, new EntryEdit("Velha", "eu", "pw", "", ""));
        vm.DeleteEntry(lixo); // vai para a lixeira: não conta

        var counts = vm.GetGroups(vault.Id).ToDictionary(g => g.Path, g => g.EntryCount);
        Assert.Equal(3, counts["Teste"]);              // GitHub + Slack + Gitea (sem a lixeira)
        Assert.Equal(2, counts["Teste / Redes"]);      // inclui o subgrupo
        Assert.Equal(1, counts["Teste / Redes / Dev"]);

        Assert.Equal(["Gitea", "Slack"], vm.SearchIn("", vault.Id, redes).Select(x => x.Title).Order());
        Assert.Equal(["Gitea"], vm.SearchIn("", vault.Id, dev).Select(x => x.Title));
        Assert.Equal(["Gitea"], vm.SearchIn("gite", vault.Id, redes).Select(x => x.Title)); // busca dentro do grupo
        Assert.Equal(3, vm.SearchIn("", vault.Id, null).Count);
        Assert.Throws<KeyNotFoundException>(() => vm.SearchIn("", vault.Id, "00"));
        vm.Dispose();
    }

    [Fact]
    public async Task Renomear_e_excluir_grupo_com_lixeira_e_definitivo()
    {
        var (vm, vault, e) = await NewVaultAsync();
        var raiz = vm.GetGroups(vault.Id)[0].Id;
        var redes = vm.CreateGroup(vault.Id, "Redes");
        var slack = vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", "", GroupId: redes));

        vm.RenameGroup(vault.Id, redes, "  Comunicação ");
        Assert.Equal("Teste / Comunicação", vm.GetDetails(slack).GroupPath);
        Assert.Throws<ArgumentException>(() => vm.RenameGroup(vault.Id, redes, " "));
        Assert.Throws<InvalidOperationException>(() => vm.RenameGroup(vault.Id, raiz, "Outro"));
        Assert.Throws<InvalidOperationException>(() => vm.DeleteGroup(vault.Id, raiz));

        // Vai para a lixeira com as entradas: some da árvore e da busca.
        vm.DeleteGroup(vault.Id, redes);
        Assert.DoesNotContain(vm.GetGroups(vault.Id), g => g.Name == "Comunicação");
        Assert.Empty(vm.Search("Slack"));
        Assert.Equal(1, vm.GetGroups(vault.Id)[0].EntryCount); // só o GitHub
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        var (vm2, _) = await ReopenAsync("GitHub");
        using var _ = vm2;
        Assert.Empty(vm2.Search("Slack"));
        Assert.Single(vm2.Search("GitHub"));
    }

    [Fact]
    public async Task Excluir_grupo_que_ja_esta_na_lixeira_apaga_de_vez_com_as_entradas()
    {
        var (vm, vault, _) = await NewVaultAsync();
        using var _ = vm;
        var g = vm.CreateGroup(vault.Id, "Temporário");
        var x = vm.CreateEntry(vault.Id, new EntryEdit("Some", "u", "p", "", "", GroupId: g));
        vm.DeleteGroup(vault.Id, g);                    // 1ª: vai para a lixeira, recuperável
        Assert.Equal("Teste / Lixeira / Temporário", vm.GetDetails(x).GroupPath);
        vm.DeleteGroup(vault.Id, g);                    // 2ª: já está na lixeira, apaga de vez
        Assert.Throws<KeyNotFoundException>(() => vm.GetDetails(x));
        Assert.Throws<KeyNotFoundException>(() => vm.DeleteGroup(vault.Id, g));
    }

    [Fact]
    public async Task Buscar_em_pasta_so_direto_ou_com_subgrupos_e_caminho_na_entrada()
    {
        var (vm, vault, _) = await NewVaultAsync(); // GitHub na raiz
        var redes = vm.CreateGroup(vault.Id, "Redes");
        var dev = vm.CreateGroup(vault.Id, "Dev", redes);
        var slack = vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", "", GroupId: redes));
        vm.CreateEntry(vault.Id, new EntryEdit("Gitea", "eu", "pw", "", "", GroupId: dev));

        Assert.Equal("Teste / Redes", slack.GroupPath); // o caminho vem na própria referência
        Assert.Equal("Teste", vm.Search("GitHub").Single().GroupPath);

        Assert.Equal(["Slack"], vm.SearchIn("", vault.Id, redes, includeSubgroups: false).Select(x => x.Title));
        Assert.Equal(["Gitea", "Slack"], vm.SearchIn("", vault.Id, redes, includeSubgroups: true).Select(x => x.Title).Order());
        var raiz = vm.GetGroups(vault.Id)[0].Id;
        Assert.Equal(["GitHub"], vm.SearchIn("", vault.Id, raiz, includeSubgroups: false).Select(x => x.Title));
        Assert.Equal(3, vm.SearchIn("", vault.Id, raiz).Count); // padrão: com subgrupos
        vm.Dispose();
    }

    [Fact]
    public async Task Mover_grupo_para_dentro_de_outro_com_as_regras_de_seguranca()
    {
        var (vm, vault, e) = await NewVaultAsync();
        var raiz = vm.GetGroups(vault.Id)[0].Id;
        var a = vm.CreateGroup(vault.Id, "A");
        var b = vm.CreateGroup(vault.Id, "B");
        var a1 = vm.CreateGroup(vault.Id, "A1", a);
        var dentro = vm.CreateEntry(vault.Id, new EntryEdit("Dentro", "u", "p", "", "", GroupId: a1));

        vm.MoveGroup(vault.Id, a, b); // A (com A1 e a entrada) vai para dentro de B
        Assert.Equal(["Teste", "Teste / B", "Teste / B / A", "Teste / B / A / A1"],
            vm.GetGroups(vault.Id).Select(g => g.Path));
        Assert.Equal("Teste / B / A / A1", vm.GetDetails(dentro).GroupPath);
        vm.MoveGroup(vault.Id, a, b); // já está lá: nada acontece

        Assert.Throws<InvalidOperationException>(() => vm.MoveGroup(vault.Id, a, a));      // dentro de si
        Assert.Throws<InvalidOperationException>(() => vm.MoveGroup(vault.Id, b, a1));     // dentro de descendente
        Assert.Throws<InvalidOperationException>(() => vm.MoveGroup(vault.Id, raiz, b));   // a raiz não anda
        Assert.Throws<KeyNotFoundException>(() => vm.MoveGroup(vault.Id, a, "00"));

        // Lixeira: nem como origem nem como destino.
        vm.DeleteEntry(vm.CreateEntry(vault.Id, new EntryEdit("Lixo", "u", "p", "", ""))); // cria a lixeira
        var lixeira = vm.GetGroups(vault.Id).Count; // a lixeira não é listada
        Assert.DoesNotContain(vm.GetGroups(vault.Id), g => g.Name == "Lixeira");
        Assert.Equal(4, lixeira);

        await vm.SaveAsync(vault.Id);
        vm.Dispose();
        var (vm2, e2) = await ReopenAsync("Dentro");
        using var _ = vm2;
        Assert.Equal("banco / B / A / A1", e2.GroupPath);
    }

    [Fact]
    public async Task Mover_entradas_em_lote_sem_gerar_historico()
    {
        var (vm, vault, gh) = await NewVaultAsync();
        var s1 = vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", ""));
        var s2 = vm.CreateEntry(vault.Id, new EntryEdit("Teams", "eu", "pw", "", ""));
        var destino = vm.CreateGroup(vault.Id, "Trabalho");

        Assert.Equal(3, vm.MoveEntries([gh, s1, s2], destino));
        Assert.All(vm.SearchIn("", vault.Id, destino, includeSubgroups: false), x => Assert.Equal("Teste / Trabalho", x.GroupPath));
        Assert.Equal(3, vm.GetGroups(vault.Id).Single(g => g.Id == destino).EntryCount);
        Assert.Empty(vm.GetHistory(gh)); // mover não é edição
        Assert.Equal(0, vm.MoveEntries([gh], destino)); // já estão lá
        Assert.Equal(0, vm.MoveEntries([], destino));

        // Destino inválido e bancos misturados.
        Assert.Throws<KeyNotFoundException>(() => vm.MoveEntries([gh], "00"));
        var other = await vm.CreateAsync(new VaultLocation(_local, Path.Combine(_dir, "outro.kdbx")),
            new VaultCredentials("x"), "Outro");
        var estranha = vm.AddEntry(other.Id, "Estranha", "u", "p");
        Assert.Throws<ArgumentException>(() => vm.MoveEntries([gh, estranha], destino));
        vm.Dispose();
    }

    [Fact]
    public async Task Mudar_so_o_grupo_pelo_UpdateEntry_move_sem_historico_e_com_conteudo_gera()
    {
        var (vm, vault, e) = await NewVaultAsync();
        using var _ = vm;
        var g = vm.CreateGroup(vault.Id, "Destino");

        vm.UpdateEntry(e, Basic() with { GroupId = g });          // só o grupo mudou
        Assert.Equal("Teste / Destino", vm.GetDetails(e).GroupPath);
        Assert.Empty(vm.GetHistory(e));                           // mover não é editar

        vm.UpdateEntry(e, Basic("GitHub 2") with { GroupId = vm.GetGroups(vault.Id)[0].Id }); // conteúdo + grupo
        Assert.Equal("Teste", vm.GetDetails(e).GroupPath);
        Assert.Single(vm.GetHistory(e));                          // conteúdo mudou: uma versão guardada
    }
}
