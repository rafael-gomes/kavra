using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Ícones e cores de entradas e grupos, gravados nos campos do próprio KDBX.</summary>
public sealed class IconsTests : IDisposable
{
    private const string Password = "senha-de-teste";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-icon-").FullName;
    private readonly LocalFileStorageProvider _local = new();
    private string FilePath => Path.Combine(_dir, "banco.kdbx");
    private VaultLocation Loc => new(_local, FilePath);

    // PNG 1×1 válido (assinatura + IHDR + IDAT + IEND).
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static EntryEdit Basic => new("GitHub", "rafael-teste", null, "https://github.com", "");

    private async Task<(VaultManager Vm, OpenVault Vault, EntryRef Entry)> NewVaultAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        var vault = await vm.CreateAsync(Loc, cred, "Teste");
        return (vm, vault, vm.AddEntry(vault.Id, "GitHub", "rafael-teste", "senha-falsa", "https://github.com", ""));
    }

    private async Task<VaultManager> ReopenAsync()
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        await vm.OpenAsync(Loc, cred);
        return vm;
    }

    [Fact]
    public async Task Icone_padrao_e_cor_da_entrada_vao_e_voltam_do_arquivo()
    {
        var (vm, vault, e) = await NewVaultAsync();
        Assert.Equal(0, e.IconId);
        Assert.Null(e.Color);

        var updated = vm.UpdateEntry(e, Basic with { Icon = new EntryIcon((int)PwIcon.Homebanking), Color = "#2e7d32" });
        Assert.Equal((int)PwIcon.Homebanking, updated.IconId);
        Assert.Equal("#2E7D32", updated.Color);
        await vm.SaveAsync(vault.Id);

        using var again = await ReopenAsync();
        var r = again.Search("GitHub").Single();
        Assert.Equal((int)PwIcon.Homebanking, r.IconId);
        Assert.Equal("#2E7D32", r.Color);

        // "" tira a cor; null não mexe.
        var semCor = again.UpdateEntry(r, Basic with { Color = "" });
        Assert.Null(semCor.Color);
        Assert.Equal((int)PwIcon.Homebanking, semCor.IconId);
    }

    [Fact]
    public async Task Icone_personalizado_fica_dentro_do_banco_e_nao_duplica()
    {
        var (vm, vault, e) = await NewVaultAsync();
        var id = vm.AddCustomIcon(vault.Id, Png);
        Assert.Equal(id, vm.AddCustomIcon(vault.Id, (byte[])Png.Clone())); // mesmo PNG = mesmo ícone
        vm.UpdateEntry(e, Basic with { Icon = new EntryIcon(0, id) });
        await vm.SaveAsync(vault.Id);

        using var again = await ReopenAsync();
        var r = again.Search("GitHub").Single();
        Assert.Equal(id, r.CustomIconId);
        Assert.Equal(Png, again.GetCustomIcon(r.VaultId, id));

        // Voltar ao ícone padrão tira o personalizado da entrada.
        Assert.Null(again.UpdateEntry(r, Basic with { Icon = new EntryIcon((int)PwIcon.Key) }).CustomIconId);
    }

    [Fact]
    public async Task Compatibilidade_o_KeePassLib_puro_le_o_icone_e_a_cor()
    {
        var (vm, vault, e) = await NewVaultAsync();
        vm.UpdateEntry(e, Basic with { Icon = new EntryIcon((int)PwIcon.EMail), Color = "#C62828" });
        await vm.SaveAsync(vault.Id);

        var db = new PwDatabase();
        var key = new CompositeKey();
        key.AddUserKey(new KcpPassword(Password));
        db.Open(IOConnectionInfo.FromPath(FilePath), key, null);
        try
        {
            var pe = db.RootGroup.GetEntries(true).Single();
            Assert.Equal(PwIcon.EMail, pe.IconId);
            Assert.Equal(System.Drawing.Color.FromArgb(255, 0xC6, 0x28, 0x28).ToArgb(), pe.BackgroundColor.ToArgb());
        }
        finally { db.Close(); }
    }

    [Fact]
    public async Task Icone_e_cor_do_grupo()
    {
        var (vm, vault, _) = await NewVaultAsync();
        var g = vm.CreateGroup(vault.Id, "Finanças");
        Assert.Equal((int)PwIcon.Folder, vm.GetGroups(vault.Id).Single(x => x.Id == g).IconId);
        Assert.True(vm.SupportsGroupColor(vault.Id)); // banco novo é KDBX 4 (Argon2)

        vm.SetGroupIcon(vault.Id, g, new EntryIcon((int)PwIcon.Money), "#2E7D32");
        await vm.SaveAsync(vault.Id);

        using var again = await ReopenAsync();
        var info = again.GetGroups(again.OpenVaults.Single().Id).Single(x => x.Name == "Finanças");
        Assert.Equal((int)PwIcon.Money, info.IconId);
        Assert.Equal("#2E7D32", info.Color);
    }

    [Fact]
    public async Task Valida_antes_de_mexer()
    {
        var (vm, vault, e) = await NewVaultAsync();
        Assert.Throws<ArgumentException>(() => vm.UpdateEntry(e, Basic with { Title = "Outro", Icon = new EntryIcon(99) }));
        Assert.Throws<KeyNotFoundException>(() => vm.UpdateEntry(e, Basic with { Title = "Outro", Icon = new EntryIcon(0, new string('a', 32)) }));
        Assert.Throws<ArgumentException>(() => vm.UpdateEntry(e, Basic with { Title = "Outro", Color = "verde" }));
        Assert.Equal("GitHub", vm.Search("GitHub").Single().Title); // nada mudou (edição é tudo-ou-nada)

        Assert.Throws<ArgumentException>(() => vm.AddCustomIcon(vault.Id, [1, 2, 3]));
        Assert.Throws<ArgumentException>(() => vm.AddCustomIcon(vault.Id, new byte[VaultManager.MaxCustomIconBytes + 1]));
    }
}
