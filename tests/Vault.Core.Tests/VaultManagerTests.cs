using KeePassLib.Keys;
using Vault.Storage;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>
/// Todos os testes usam bancos de mentira criados numa pasta temporária.
/// </summary>
public sealed class VaultManagerTests : IDisposable
{
    private const string PasswordA = "senha-de-teste-A";
    private const string PasswordB = "outra-senha-de-teste-B";

    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-test-").FullName;
    private readonly LocalFileStorageProvider _local = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private VaultLocation Loc(string name) => new(_local, Path.Combine(_dir, name));

    private string CreateKeyFile()
    {
        var path = Path.Combine(_dir, "teste.keyx");
        KcpKeyFile.Create(path, null); // gerado pelo próprio KeePassLib
        return path;
    }

    /// <summary>Cria os dois bancos de teste: A (só senha) e B (senha + keyfile).</summary>
    private async Task<(VaultLocation A, VaultLocation B, string KeyFile)> CreateTwoTestVaultsAsync()
    {
        var keyFile = CreateKeyFile();
        using var setup = new VaultManager();

        using (var credA = new VaultCredentials(PasswordA))
        {
            var a = await setup.CreateAsync(Loc("pessoal.kdbx"), credA, "Pessoal");
            setup.AddEntry(a.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
            setup.AddEntry(a.Id, "Banco Fictício", "cliente01", "banco-senha-falsa", "https://banco.example");
            await setup.SaveAsync(a.Id);
        }

        using (var credB = new VaultCredentials(PasswordB, keyFile))
        {
            var b = await setup.CreateAsync(Loc("compartilhado.kdbx"), credB, "Compartilhado");
            setup.AddEntry(b.Id, "Netflix da casa", "casa@example.com", "nf-senha-falsa", "https://www.netflix.com");
            setup.AddEntry(b.Id, "GitHub da org", "org-teste", "org-senha-falsa", "github.com");
            await setup.SaveAsync(b.Id);
        }

        return (Loc("pessoal.kdbx"), Loc("compartilhado.kdbx"), keyFile);
    }

    [Fact]
    public async Task Abre_dois_bancos_com_credenciais_diferentes_ao_mesmo_tempo()
    {
        var (a, b, keyFile) = await CreateTwoTestVaultsAsync();

        using var vm = new VaultManager();
        using (var credA = new VaultCredentials(PasswordA))
            await vm.OpenAsync(a, credA, "Pessoal");
        using (var credB = new VaultCredentials(PasswordB, keyFile))
            await vm.OpenAsync(b, credB, "Compartilhado");

        Assert.Equal(2, vm.OpenVaults.Count);

        // Busca unificada encontra entradas dos dois bancos.
        var github = vm.Search("github");
        Assert.Equal(["Compartilhado", "Pessoal"], github.Select(e => e.VaultName).Order());

        // Base do autofill: casa por host, inclusive subdomínio, nos dois bancos.
        var forLogin = vm.FindByUrl("https://gist.github.com/login");
        Assert.Equal(2, forLogin.Count);

        var netflix = Assert.Single(vm.FindByUrl("https://www.netflix.com/br/login"));
        Assert.Equal("nf-senha-falsa", vm.ReadField(netflix));
    }

    [Fact]
    public async Task Renomear_banco_muda_so_o_nome_de_exibicao_e_nao_toca_no_arquivo()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        var before = await File.ReadAllBytesAsync(a.Path);
        using var vm = new VaultManager();
        using var cred = new VaultCredentials(PasswordA);
        var v = await vm.OpenAsync(a, cred, "Pessoal");
        var changed = new List<string?>();
        v.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("Casa", vm.Rename(v.Id, "  Casa  "));
        Assert.Equal("Casa", v.DisplayName);
        Assert.Contains(nameof(OpenVault.DisplayName), changed);
        Assert.Equal("Casa", vm.GetGroups(v.Id)[0].Name); // a raiz aparece com o nome de exibição
        Assert.All(vm.Search(""), e => Assert.Equal("Casa", e.VaultName));
        Assert.False(v.HasUnsavedChanges);
        Assert.Equal(before, await File.ReadAllBytesAsync(a.Path));

        Assert.Throws<ArgumentException>(() => vm.Rename(v.Id, "   "));
        Assert.Throws<ArgumentException>(() => vm.Rename(v.Id, new string('x', VaultManager.MaxDisplayNameLength + 1)));
        Assert.Equal("Casa", v.DisplayName);
    }

    [Fact]
    public void Recentes_renomeiam_sem_mudar_a_ordem()
    {
        var store = new RecentVaultsStore(Path.Combine(_dir, "recentes.json"));
        var now = DateTimeOffset.UnixEpoch;
        store.Remember(new RecentVault("local", "/a.kdbx", "A", null, now));
        store.Remember(new RecentVault("dropbox", "/b.kdbx", "B", "/k.keyx", now, "dropbox"));

        var list = store.Rename("local", "/a.kdbx", "Trabalho");

        Assert.Equal(["B", "Trabalho"], list.Select(r => r.DisplayName));
        Assert.Equal("/k.keyx", list[0].KeyFilePath); // o resto do registro fica igual
        Assert.Equal(list, store.Load());
    }

    [Fact]
    public async Task Bancos_gerados_sao_KDBX4_com_Argon2id()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();

        var bytes = await File.ReadAllBytesAsync(a.Path);
        Assert.Equal(0x9AA2D903u, BitConverter.ToUInt32(bytes, 0)); // assinatura KeePass
        Assert.Equal(0xB54BFB67u, BitConverter.ToUInt32(bytes, 4)); // KDBX 2.x+
        Assert.Equal(4, BitConverter.ToUInt16(bytes, 10));           // versão maior do formato

        using var vm = new VaultManager();
        using var cred = new VaultCredentials(PasswordA);
        var v = await vm.OpenAsync(a, cred);
        Assert.Equal("Argon2id", v.KdfName);
    }

    [Fact]
    public async Task Senha_errada_ou_keyfile_faltando_falha()
    {
        var (a, b, _) = await CreateTwoTestVaultsAsync();
        using var vm = new VaultManager();

        using (var wrong = new VaultCredentials("errada"))
            await Assert.ThrowsAsync<VaultAuthenticationException>(() => vm.OpenAsync(a, wrong));
        using (var noKeyFile = new VaultCredentials(PasswordB))
            await Assert.ThrowsAsync<VaultAuthenticationException>(() => vm.OpenAsync(b, noKeyFile));

        Assert.Empty(vm.OpenVaults);
    }

    [Fact]
    public async Task Nao_abre_o_mesmo_banco_duas_vezes_e_CloseAll_fecha_tudo()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var vm = new VaultManager();
        using var cred = new VaultCredentials(PasswordA);
        await vm.OpenAsync(a, cred);

        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.OpenAsync(a, cred));

        vm.CloseAll();
        Assert.Empty(vm.OpenVaults);
        Assert.Empty(vm.Search(""));
    }

    [Fact]
    public async Task Gravacoes_concorrentes_sao_mescladas_sem_perder_dados()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();

        // Dois "dispositivos" com o mesmo banco aberto.
        using var celular = new VaultManager();
        using var desktop = new VaultManager();
        using var cred = new VaultCredentials(PasswordA);
        var vCel = await celular.OpenAsync(a, cred);
        var vDesk = await desktop.OpenAsync(a, cred);

        celular.AddEntry(vCel.Id, "Criada no celular", "u1", "p1");
        var ghDesk = desktop.Search("GitHub").Single();
        desktop.AddEntry(vDesk.Id, "Criada no desktop", "u2", "p2");
        desktop.UpdateField(ghDesk, "Password", "gh-senha-nova");

        await celular.SaveAsync(vCel.Id);
        await desktop.SaveAsync(vDesk.Id); // remoto mudou: baixa, mescla e grava

        using var check = new VaultManager();
        await check.OpenAsync(a, cred);
        var titles = check.Search("").Select(e => e.Title).ToHashSet();
        Assert.Contains("Criada no celular", titles);
        Assert.Contains("Criada no desktop", titles);
        Assert.Contains("Banco Fictício", titles);
        Assert.Equal("gh-senha-nova", check.ReadField(check.Search("GitHub").Single()));

        // O celular puxa as mudanças do desktop na próxima gravação.
        await celular.SaveAsync(vCel.Id);
        Assert.Contains("Criada no desktop", celular.Search("").Select(e => e.Title));
    }

    [Fact]
    public async Task Upload_condicional_detecta_conflito()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        var original = await _local.DownloadAsync(a.Path);

        var v2 = await _local.UploadAsync(a.Path, original.Content.Append((byte)0).ToArray(), original.Version);
        Assert.NotEqual(original.Version, v2);

        await Assert.ThrowsAsync<StorageConflictException>(
            () => _local.UploadAsync(a.Path, original.Content, original.Version));
    }

    [Fact]
    public async Task Editar_entrada_grava_e_mantem_historico()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var cred = new VaultCredentials(PasswordA);
        using var vm = new VaultManager();
        var vault = await vm.OpenAsync(a, cred);
        var gh = vm.Search("GitHub").Single();

        // Sem mudança nenhuma: nada a gravar.
        vm.UpdateEntry(gh, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", ""));
        Assert.False(vault.HasUnsavedChanges);

        var novo = vm.UpdateEntry(gh, new EntryEdit("GitHub Pessoal", "novo-usuario", "senha-nova-falsa",
            "https://github.com/login", "nota de teste"));
        Assert.True(vault.HasUnsavedChanges);
        Assert.Equal("GitHub Pessoal", novo.Title);
        await vm.SaveAsync(vault.Id);

        using var check = new VaultManager();
        await check.OpenAsync(a, cred);
        var e = Assert.Single(check.Search("GitHub Pessoal"));
        Assert.Equal("novo-usuario", e.UserName);
        Assert.Equal("senha-nova-falsa", check.ReadField(e));
        Assert.Equal("nota de teste", check.ReadField(e, "Notes"));

        // Senha null mantém a atual.
        check.UpdateEntry(e, new EntryEdit("GitHub Pessoal", "novo-usuario", null, e.Url, "outra nota"));
        Assert.Equal("senha-nova-falsa", check.ReadField(e));
    }

    [Fact]
    public async Task Excluir_move_para_lixeira_e_depois_apaga_de_vez()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var cred = new VaultCredentials(PasswordA);
        using var vm = new VaultManager();
        var vault = await vm.OpenAsync(a, cred);
        var banco = vm.Search("Banco").Single();

        vm.DeleteEntry(banco);
        Assert.Empty(vm.Search("Banco")); // some da busca (está na lixeira)
        await vm.SaveAsync(vault.Id);

        using var check = new VaultManager();
        await check.OpenAsync(a, cred);
        Assert.Empty(check.Search("Banco"));
        Assert.Single(check.Search("GitHub")); // o resto continua

        // Segunda exclusão (já na lixeira) apaga de vez: a entrada não resolve mais.
        Assert.Throws<KeyNotFoundException>(() => { check.DeleteEntry(banco); check.DeleteEntry(banco); });
    }

    [Fact]
    public async Task Criar_banco_aceita_arquivo_vazio_mas_nunca_sobrescreve_conteudo()
    {
        // Seletor "salvar como" do sistema pode já ter criado o arquivo vazio: tudo bem.
        var vazio = Path.Combine(_dir, "vazio.kdbx");
        await File.WriteAllBytesAsync(vazio, []);
        using var vm = new VaultManager();
        using var cred = new VaultCredentials(PasswordA);
        var criado = await vm.CreateAsync(new VaultLocation(_local, vazio), cred, "Vazio");
        Assert.Equal("Vazio", criado.DisplayName);
        Assert.NotEmpty(await File.ReadAllBytesAsync(vazio));

        // Já tem conteúdo: recusa, e o arquivo continua igual.
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        var antes = await File.ReadAllBytesAsync(a.Path);
        await Assert.ThrowsAsync<StorageConflictException>(() => vm.CreateAsync(a, cred, "Outro"));
        Assert.Equal(antes, await File.ReadAllBytesAsync(a.Path));
    }

    [Fact]
    public async Task Associar_app_a_entrada_acha_pelo_pacote_e_persiste_no_arquivo()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var cred = new VaultCredentials(PasswordA);
        using var vm = new VaultManager();
        var vault = await vm.OpenAsync(a, cred);
        var gh = vm.Search("GitHub").Single(); // tem URL https://github.com

        Assert.Empty(vm.FindByUrl("androidapp://com.github.android"));
        Assert.True(vm.AssociateUrl(gh, "androidapp://com.github.android"));
        Assert.False(vm.AssociateUrl(gh, "androidapp://com.github.android")); // já associado
        Assert.False(vm.AssociateUrl(gh, "https://gist.github.com")); // já coberto pelo domínio

        // Pacote é exato: um pacote "filho" não casa, e site não casa app.
        Assert.Empty(vm.FindByUrl("androidapp://com.github.android.beta"));
        Assert.Empty(vm.FindByUrl("androidapp://github.com"));
        Assert.Single(vm.FindByUrl("androidapp://com.github.android"));
        Assert.Equal(["androidapp://com.github.android"], vm.GetExtraUrls(gh));

        // Sem URL no campo principal, a associação vai nele.
        var banco = vm.Search("Banco").Single();
        vm.UpdateEntry(banco, new EntryEdit("Banco Fictício", "cliente01", null, "", ""));
        Assert.True(vm.AssociateUrl(banco, "androidapp://br.banco.app"));
        Assert.Empty(vm.GetExtraUrls(banco));
        await vm.SaveAsync(vault.Id);

        using var check = new VaultManager();
        await check.OpenAsync(a, cred);
        Assert.Equal("GitHub", Assert.Single(check.FindByUrl("androidapp://com.github.android")).Title);
        Assert.Equal("Banco Fictício", Assert.Single(check.FindByUrl("androidapp://br.banco.app")).Title);
    }

    [Fact]
    public async Task Editar_substitui_a_lista_de_enderecos_extras()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var cred = new VaultCredentials(PasswordA);
        using var vm = new VaultManager();
        await vm.OpenAsync(a, cred);
        var gh = vm.Search("GitHub").Single();

        vm.UpdateEntry(gh, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", "",
            ["androidapp://um", " androidapp://dois ", "androidapp://um"]));
        Assert.Equal(["androidapp://um", "androidapp://dois"], vm.GetExtraUrls(gh));

        vm.UpdateEntry(gh, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", "", ["androidapp://dois"]));
        Assert.Empty(vm.FindByUrl("androidapp://um"));
        Assert.Single(vm.FindByUrl("androidapp://dois"));

        // null = não mexer; lista vazia = remover todos.
        vm.UpdateEntry(gh, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", ""));
        Assert.Single(vm.GetExtraUrls(gh));
        vm.UpdateEntry(gh, new EntryEdit("GitHub", "rafael-teste", null, "https://github.com", "", []));
        Assert.Empty(vm.GetExtraUrls(gh));
    }

    [Fact]
    public async Task Arquivo_local_alterado_por_fora_e_puxado_sem_reenviar_e_arquivo_incompleto_e_ignorado()
    {
        var (a, _, _) = await CreateTwoTestVaultsAsync();
        using var cred = new VaultCredentials(PasswordA);
        using var aberto = new VaultManager();   // o Kavra do desktop, já aberto
        using var outro = new VaultManager();    // "o celular", gravando pela pasta sincronizada
        var va = await aberto.OpenAsync(a, cred);
        var vo = await outro.OpenAsync(a, cred);

        outro.AddEntry(vo.Id, "Cadastrada no celular", "u", "p");
        await outro.SaveAsync(vo.Id);
        var bytesDoCelular = await File.ReadAllBytesAsync(a.Path);

        // Cliente do Drive no meio da cópia: arquivo cortado. Nada muda e nada é sobrescrito.
        await File.WriteAllBytesAsync(a.Path, bytesDoCelular.AsMemory(0, bytesDoCelular.Length / 2).ToArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => aberto.SaveAsync(va.Id));
        Assert.DoesNotContain(aberto.Search(""), e => e.Title == "Cadastrada no celular");
        Assert.False(va.HasUnsavedChanges);

        // Cópia terminada: o banco aberto recebe a entrada e não regrava o arquivo.
        await File.WriteAllBytesAsync(a.Path, bytesDoCelular);
        Assert.Equal(SaveOutcome.Received, await aberto.SaveAsync(va.Id));
        Assert.Contains(aberto.Search(""), e => e.Title == "Cadastrada no celular");
        Assert.Equal(bytesDoCelular, await File.ReadAllBytesAsync(a.Path));
    }
}
