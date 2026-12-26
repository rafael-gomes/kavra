using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Copiar entradas para outro grupo ou outro banco aberto (base do "copiar" e do "mover entre bancos").</summary>
public sealed class TransferTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-transf-").FullName;
    private readonly LocalFileStorageProvider _local = new();

    // PNG 1×1 válido, só para o ícone personalizado.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private VaultLocation Loc(string name) => new(_local, Path.Combine(_dir, name));

    private async Task<OpenVault> CreateAsync(VaultManager vm, string file, string name)
    {
        using var cred = new VaultCredentials("senha-" + name);
        return await vm.CreateAsync(Loc(file), cred, name);
    }

    [Fact]
    public async Task Copiar_para_outro_banco_leva_campos_anexos_e_icone_mas_nao_o_historico()
    {
        using var vm = new VaultManager();
        var a = await CreateAsync(vm, "a.kdbx", "Pessoal");
        var b = await CreateAsync(vm, "b.kdbx", "Trabalho");
        var icon = vm.AddCustomIcon(a.Id, Png);
        var original = vm.CreateEntry(a.Id, new EntryEdit("GitHub", "rafael-teste", "senha-falsa-1", "https://github.com", "nota",
            CustomFields: [new CustomFieldEdit("PIN", "1234", IsProtected: true)], Tags: ["dev"],
            Totp: "JBSWY3DPEHPK3PXP", Attachments: [new AttachmentEdit("chave.txt", [1, 2, 3])],
            Icon: new EntryIcon(0, icon)));
        original = vm.UpdateEntry(original, new EntryEdit("GitHub", "rafael-teste", "senha-falsa-2", "https://github.com", "nota"));
        Assert.Equal(1, vm.GetDetails(original).HistoryCount);

        var destino = vm.CreateGroup(b.Id, "Dev");
        var copia = vm.CopyEntry(original, b.Id, destino);

        Assert.Equal(b.Id, copia.VaultId);
        Assert.NotEqual(original.EntryId, copia.EntryId); // UUID novo
        Assert.Equal("Trabalho / Dev", copia.GroupPath);
        Assert.Equal("senha-falsa-2", vm.ReadField(copia));
        Assert.Equal("1234", vm.ReadField(copia, "PIN"));
        var det = vm.GetDetails(copia);
        Assert.Equal(["dev"], det.Tags);
        Assert.True(det.HasTotp);
        Assert.Equal([1, 2, 3], vm.ReadAttachment(copia, "chave.txt"));
        Assert.Equal(0, det.HistoryCount); // sem histórico
        Assert.Equal(icon, copia.CustomIconId);
        Assert.Equal(Png, vm.GetCustomIcon(b.Id, icon)); // o ícone foi para o banco de destino

        // A original fica intacta, com o histórico.
        Assert.Equal(1, vm.GetDetails(original).HistoryCount);
        Assert.Equal("senha-falsa-2", vm.ReadField(original));

        // Gravada e reaberta, a cópia continua lá (com o ícone).
        await vm.SaveAsync(b.Id);
        using var again = new VaultManager();
        using var cred = new VaultCredentials("senha-Trabalho");
        var reaberto = await again.OpenAsync(Loc("b.kdbx"), cred);
        var lida = again.Search("GitHub").Single();
        Assert.Equal("senha-falsa-2", again.ReadField(lida));
        Assert.Equal(Png, again.GetCustomIcon(reaberto.Id, icon));
    }

    [Fact]
    public async Task Copiar_no_mesmo_banco_duplica_com_UUID_novo()
    {
        using var vm = new VaultManager();
        var a = await CreateAsync(vm, "a.kdbx", "Pessoal");
        var e = vm.AddEntry(a.Id, "GitHub", "u", "p");
        var raiz = vm.GetGroups(a.Id)[0].Id;

        var copia = vm.CopyEntry(e, a.Id, raiz);
        Assert.Equal(2, vm.Search("GitHub").Count);
        Assert.NotEqual(e.EntryId, copia.EntryId);
        Assert.Throws<KeyNotFoundException>(() => vm.CopyEntry(e, a.Id, "00"));
    }
}
