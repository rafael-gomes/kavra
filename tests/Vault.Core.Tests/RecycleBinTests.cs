using KeePassLib;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Lixeira: listar, restaurar para a pasta de origem, apagar de vez e esvaziar.</summary>
public sealed class RecycleBinTests : IDisposable
{
    private const string Password = "senha-de-teste";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-lixeira-").FullName;
    private readonly LocalFileStorageProvider _local = new();
    private VaultLocation Loc => new(_local, Path.Combine(_dir, "banco.kdbx"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(VaultManager Vm, OpenVault Vault)> NewVaultAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        return (vm, await vm.CreateAsync(Loc, cred, "Teste"));
    }

    private async Task<(VaultManager Vm, OpenVault Vault)> ReopenAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        return (vm, await vm.OpenAsync(Loc, cred));
    }

    [Fact]
    public async Task Excluir_lista_na_lixeira_e_restaurar_volta_para_a_pasta_de_origem_mesmo_depois_de_reabrir()
    {
        var (vm, vault) = await NewVaultAsync();
        var redes = vm.CreateGroup(vault.Id, "Redes");
        var trabalho = vm.CreateGroup(vault.Id, "Trabalho");
        var slack = vm.CreateEntry(vault.Id, new EntryEdit("Slack", "eu", "pw", "", "", GroupId: trabalho));
        vm.CreateEntry(vault.Id, new EntryEdit("Mastodon", "eu", "pw", "", "", GroupId: redes));
        Assert.Empty(vm.ListRecycleBin(vault.Id));

        vm.DeleteEntry(slack);
        vm.DeleteGroup(vault.Id, redes);
        var itens = vm.ListRecycleBin(vault.Id);
        Assert.Equal(2, vm.RecycleBinCount(vault.Id));
        var pasta = Assert.Single(itens, i => i.IsGroup);
        Assert.Equal(("Redes", "Pasta com 1 entrada", "Teste"), (pasta.Title, pasta.Detail, pasta.OriginalPath));
        var entrada = Assert.Single(itens, i => !i.IsGroup);
        Assert.Equal(("Slack", "eu", "Teste / Trabalho"), (entrada.Title, entrada.Detail, entrada.OriginalPath));
        Assert.Empty(vm.Search("Slack")); // na lixeira não aparece na busca
        await vm.SaveAsync(vault.Id);
        vm.Dispose();

        // A pasta de origem fica gravada no arquivo (CustomData, porque o KeePassLib salva em KDBX 4.0).
        var (vm2, v2) = await ReopenAsync();
        using var _ = vm2;
        Assert.Equal("banco / Trabalho", vm2.RestoreFromRecycleBin(v2.Id, entrada.Id));
        Assert.Equal("banco / Trabalho", vm2.Search("Slack").Single().GroupPath);
        vm2.RestoreFromRecycleBin(v2.Id, pasta.Id);
        Assert.Equal("banco / Redes", vm2.Search("Mastodon").Single().GroupPath); // o conteúdo volta junto
        Assert.Empty(vm2.ListRecycleBin(v2.Id));
        Assert.Throws<KeyNotFoundException>(() => vm2.RestoreFromRecycleBin(v2.Id, entrada.Id));
    }

    [Fact]
    public async Task Pasta_de_origem_que_sumiu_restaura_na_raiz()
    {
        var (vm, vault) = await NewVaultAsync();
        using var _ = vm;
        var tmp = vm.CreateGroup(vault.Id, "Temporária");
        var e = vm.CreateEntry(vault.Id, new EntryEdit("Avulsa", "u", "p", "", "", GroupId: tmp));
        vm.DeleteEntry(e);
        vm.DeleteGroup(vault.Id, tmp);                                 // pasta vai para a lixeira
        vm.DeleteFromRecycleBin(vault.Id, vm.ListRecycleBin(vault.Id).Single(i => i.IsGroup).Id); // e some de vez

        var item = vm.ListRecycleBin(vault.Id).Single();
        Assert.Equal("Teste", item.OriginalPath);
        Assert.Equal("Teste", vm.RestoreFromRecycleBin(vault.Id, item.Id));
    }

    [Fact]
    public async Task Apagar_de_vez_e_esvaziar_registram_exclusao_para_o_merge()
    {
        var (vm, vault) = await NewVaultAsync();
        using var _ = vm;
        var pasta = vm.CreateGroup(vault.Id, "Velha");
        var dentro = vm.CreateEntry(vault.Id, new EntryEdit("Dentro", "u", "p", "", "", GroupId: pasta));
        var a = vm.AddEntry(vault.Id, "A", "u", "p");
        var b = vm.AddEntry(vault.Id, "B", "u", "p");
        vm.DeleteEntry(a);
        vm.DeleteEntry(b);
        vm.DeleteGroup(vault.Id, pasta);

        vm.DeleteFromRecycleBin(vault.Id, a.EntryId);
        Assert.Equal(2, vm.RecycleBinCount(vault.Id));
        Assert.Equal(2, vm.EmptyRecycleBin(vault.Id));
        Assert.Empty(vm.ListRecycleBin(vault.Id));
        Assert.Equal(0, vm.EmptyRecycleBin(vault.Id));

        var db = vault.Database;
        foreach (var id in new[] { a.EntryId, b.EntryId, dentro.EntryId, pasta })
            Assert.Contains(db.DeletedObjects, d => d.Uuid.ToHexString() == id);
    }
}
