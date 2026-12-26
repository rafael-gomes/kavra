using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Bancos criados pelo KeePass original (AES-KDF/KDBX 3.1, Argon2d) com senha + keyfile precisam abrir.</summary>
public sealed class LegacyKdfTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-legacy-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Kdfs => ["aes", "argon2d", "argon2id"];

    [Theory]
    [MemberData(nameof(Kdfs))]
    public async Task Abre_banco_com_kdf_e_senha_com_simbolos_e_keyfile(string kdf)
    {
        const string senha = "Abc123!@#$%¨&*()_+ ção";
        var keyPath = Path.Combine(_dir, "chave.keyx");
        KcpKeyFile.Create(keyPath, null);
        var path = Path.Combine(_dir, "b.kdbx");

        // Grava como o KeePass original (direto no KeePassLib, sem passar pelo código do app).
        var key = new CompositeKey();
        key.AddUserKey(new KcpPassword(senha));
        key.AddUserKey(new KcpKeyFile(keyPath));
        var db = new PwDatabase();
        db.New(new IOConnectionInfo { Path = path }, key);
        db.Name = "legado";
        db.KdfParameters = kdf switch
        {
            "aes" => new AesKdf().GetDefaultParameters(),
            "argon2d" => new Argon2Kdf(Argon2Type.D).GetDefaultParameters(),
            _ => new Argon2Kdf(Argon2Type.ID).GetDefaultParameters(),
        };
        using (var fs = File.Create(path))
            new KdbxFile(db).Save(fs, null, KdbxFormat.Default, null);
        db.Close();

        using var cred = new VaultCredentials(senha, keyPath);
        using var vm = new VaultManager();
        var aberto = await vm.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), path), cred);
        Assert.NotNull(aberto);
    }
}
