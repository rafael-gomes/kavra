using System.Security.Cryptography;
using KeePassLib.Keys;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Keyfile por bytes (Dropbox/Android) precisa abrir exatamente o que abre por caminho.</summary>
public sealed class KeyFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-keyfile-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Formatos => ["xml-v2", "binario-32", "hex-64", "qualquer"];

    [Theory]
    [MemberData(nameof(Formatos))]
    public async Task KeyFile_por_bytes_equivale_ao_por_caminho(string formato)
    {
        var keyPath = Path.Combine(_dir, "chave." + formato);
        switch (formato)
        {
            case "xml-v2": KcpKeyFile.Create(keyPath, null); break; // formato do KeePass/KeePassXC
            case "binario-32": File.WriteAllBytes(keyPath, RandomNumberGenerator.GetBytes(32)); break;
            case "hex-64": File.WriteAllText(keyPath, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))); break;
            default: File.WriteAllBytes(keyPath, RandomNumberGenerator.GetBytes(1000)); break; // vira SHA-256
        }
        var loc = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));

        using (var vm = new VaultManager())
        using (var porCaminho = new VaultCredentials("senha", keyPath))
            await vm.CreateAsync(loc, porCaminho, "teste");

        using var vm2 = new VaultManager();
        var keyBytes = await File.ReadAllBytesAsync(keyPath);
        using var porBytes = VaultCredentials.WithKeyFileData("senha", keyBytes);
        var aberto = await vm2.OpenAsync(loc, porBytes);
        Assert.Equal("b", aberto.DisplayName); // abriu: nome de exibição padrão = nome do arquivo

        using var errado = VaultCredentials.WithKeyFileData("senha", RandomNumberGenerator.GetBytes(32));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => new VaultManager().OpenAsync(loc, errado));
    }

    [Fact]
    public async Task Escolher_um_kdbx_como_keyfile_da_erro_claro()
    {
        var loc = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));
        using (var vm = new VaultManager())
        using (var c = new VaultCredentials("senha"))
            await vm.CreateAsync(loc, c, "teste");

        var kdbxBytes = await File.ReadAllBytesAsync(loc.Path);
        using var cred = VaultCredentials.WithKeyFileData("senha", kdbxBytes);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => new VaultManager().OpenAsync(loc, cred));
        Assert.Contains("não um keyfile", ex.Message);
    }
}
