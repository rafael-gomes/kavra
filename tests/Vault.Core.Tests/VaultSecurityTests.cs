using KeePassLib.Keys;
using Vault.Storage;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Trocar senha/keyfile, gerar keyfile e ajustar o Argon2.</summary>
public sealed class VaultSecurityTests : IDisposable
{
    private const string Old = "senha-antiga-de-teste";
    private const string New = "senha-nova-de-teste";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-sec-").FullName;
    private readonly LocalFileStorageProvider _local = new();
    private readonly FlakyRemoteProvider _remote = new();
    private readonly FileOfflineCache _cache;

    public VaultSecurityTests() => _cache = new FileOfflineCache(Path.Combine(_dir, "cache"));
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private VaultLocation LocalLoc => new(_local, Path.Combine(_dir, "local.kdbx"));
    private VaultLocation RemoteLoc => new(_remote, Path.Combine(_dir, "remoto.kdbx"));

    private async Task<OpenVault> CreateAsync(VaultManager vm, VaultLocation loc, string password, string? keyFile = null)
    {
        using var cred = new VaultCredentials(password, keyFile);
        var v = await vm.CreateAsync(loc, cred, "Teste");
        vm.AddEntry(v.Id, "GitHub", "rafael-teste", "senha-falsa", "https://github.com");
        await vm.SaveAsync(v.Id);
        return v;
    }

    private static async Task<VaultManager> OpenAsync(VaultLocation loc, string password, string? keyFile = null, IOfflineCache? cache = null)
    {
        var vm = new VaultManager(cache);
        using var cred = new VaultCredentials(password, keyFile);
        await vm.OpenAsync(loc, cred);
        return vm;
    }

    private string NewKeyFile(string name = "k.keyx")
    {
        var path = Path.Combine(_dir, name);
        KcpKeyFile.Create(path, null);
        return path;
    }

    [Fact]
    public async Task Verifica_a_senha_atual_e_diz_se_o_banco_usa_keyfile()
    {
        using var vm = new VaultManager();
        var plain = await CreateAsync(vm, LocalLoc, Old);
        Assert.True(vm.UsesPassword(plain.Id));
        Assert.False(vm.UsesKeyFile(plain.Id));
        Assert.True(vm.VerifyPassword(plain.Id, Old));
        Assert.False(vm.VerifyPassword(plain.Id, "errada"));
        Assert.False(vm.VerifyPassword(plain.Id, ""));
        Assert.False(vm.VerifyPassword(plain.Id, Old + " ")); // exato

        var kf = NewKeyFile();
        var withKey = await CreateAsync(vm, new VaultLocation(_local, Path.Combine(_dir, "k.kdbx")), Old, kf);
        Assert.True(vm.UsesKeyFile(withKey.Id));
    }

    [Fact]
    public async Task Trocar_a_senha_grava_e_so_a_nova_abre_o_banco()
    {
        using (var vm = new VaultManager())
        {
            var v = await CreateAsync(vm, LocalLoc, Old);
            Assert.Equal(SaveOutcome.Synced, await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep));
            Assert.True(vm.VerifyPassword(v.Id, New));
            Assert.False(vm.VerifyPassword(v.Id, Old));
            Assert.Equal("senha-falsa", vm.ReadField(vm.Search("GitHub").Single())); // dados intactos
        }
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => OpenAsync(LocalLoc, Old));
        using var novo = await OpenAsync(LocalLoc, New);
        Assert.Single(novo.Search("GitHub"));
    }

    [Fact]
    public async Task Keyfile_manter_remover_e_trocar()
    {
        var k1 = NewKeyFile("um.keyx");
        var loc = LocalLoc;
        using (var vm = new VaultManager())
        {
            var v = await CreateAsync(vm, loc, Old, k1);

            // Mantém o keyfile (a nova senha + o MESMO keyfile abrem).
            await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep);
            Assert.True(vm.UsesKeyFile(v.Id));
        }
        using (var a = await OpenAsync(loc, New, k1)) Assert.Single(a.Search("GitHub"));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => OpenAsync(loc, New)); // sem o keyfile não abre

        // Troca por um keyfile novo (gerado pelo KeePassLib).
        var k2Bytes = VaultManager.GenerateKeyFile();
        Assert.True(k2Bytes.Length > 50);
        Assert.NotEqual(k2Bytes, VaultManager.GenerateKeyFile()); // cada um é único
        using (var vm = await OpenAsync(loc, New, k1))
        {
            var v = vm.OpenVaults.Single();
            await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Replace, k2Bytes);
        }
        var k2Path = Path.Combine(_dir, "dois.keyx");
        await File.WriteAllBytesAsync(k2Path, k2Bytes);
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => OpenAsync(loc, New, k1)); // o antigo não serve mais
        using (var b = await OpenAsync(loc, New, k2Path)) Assert.Single(b.Search("GitHub"));

        // Remove o keyfile: abre só com a senha.
        using (var vm = await OpenAsync(loc, New, k2Path))
            await vm.ChangeMasterKeyAsync(vm.OpenVaults.Single().Id, New, KeyFileChange.Remove);
        using (var c = await OpenAsync(loc, New)) Assert.False(c.UsesKeyFile(c.OpenVaults.Single().Id));
    }

    [Fact]
    public async Task Troca_invalida_nao_altera_nada()
    {
        using var vm = new VaultManager();
        var v = await CreateAsync(vm, LocalLoc, Old);
        await Assert.ThrowsAsync<ArgumentException>(() => vm.ChangeMasterKeyAsync(v.Id, "", KeyFileChange.Keep)); // sem senha e sem keyfile
        await Assert.ThrowsAsync<ArgumentException>(() => vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Replace, null));
        await Assert.ThrowsAsync<ArgumentException>(() => vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Replace, []));
        Assert.True(vm.VerifyPassword(v.Id, Old));
        using var again = await OpenAsync(LocalLoc, Old);
        Assert.Single(again.Search("GitHub"));
    }

    [Fact]
    public async Task Remoto_troca_online_o_servico_passa_a_ter_a_chave_nova()
    {
        using (var vm = new VaultManager(_cache))
        {
            var v = await CreateAsync(vm, RemoteLoc, Old);
            Assert.Equal(SaveOutcome.Synced, await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep));
        }
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => OpenAsync(RemoteLoc, Old));
        using var ok = await OpenAsync(RemoteLoc, New, cache: _cache);
        Assert.Single(ok.Search("GitHub"));
    }

    [Fact]
    public async Task Remoto_sem_conexao_desfaz_a_troca_e_nada_muda_no_servico()
    {
        using var vm = new VaultManager(_cache);
        var v = await CreateAsync(vm, RemoteLoc, Old);
        var antes = await File.ReadAllBytesAsync(RemoteLoc.Path);

        _remote.Online = false;
        await Assert.ThrowsAsync<StorageUnavailableException>(() => vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep));
        Assert.True(vm.VerifyPassword(v.Id, Old));          // desfeito: continua com a chave antiga
        Assert.False(v.HasPendingChanges);                  // nada ficou "pendente" só neste aparelho
        Assert.False(_cache.HasPending());
        _remote.Online = true;
        Assert.Equal(antes, await File.ReadAllBytesAsync(RemoteLoc.Path));
    }

    [Fact]
    public async Task Remoto_com_alteracao_de_outro_dispositivo_no_meio_mescla_com_a_chave_antiga_e_envia_a_nova()
    {
        using var vm = new VaultManager(_cache);
        var v = await CreateAsync(vm, RemoteLoc, Old);

        // Outro dispositivo (ainda com a senha antiga) grava uma entrada nova no serviço.
        using (var outro = await OpenAsync(RemoteLoc, Old))
        {
            outro.AddEntry(outro.OpenVaults.Single().Id, "Do outro aparelho", "eu", "pw");
            await outro.SaveAsync(outro.OpenVaults.Single().Id);
        }

        // Aqui, a troca de senha: o servidor mudou, então precisa abrir o remoto com a chave ANTIGA para mesclar.
        Assert.Equal(SaveOutcome.Synced, await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep));
        Assert.Contains("Do outro aparelho", vm.Search("").Select(e => e.Title));

        using var check = await OpenAsync(RemoteLoc, New);
        Assert.Equal(["Do outro aparelho", "GitHub"], check.Search("").Select(e => e.Title).Order());
    }

    [Fact]
    public async Task Argon2_ler_ajustar_gravar_validar_limites_e_medir_sem_alterar()
    {
        var loc = LocalLoc;
        using (var vm = new VaultManager())
        {
            var v = await CreateAsync(vm, loc, Old);
            var kdf = vm.GetKdf(v.Id);
            Assert.Equal("Argon2id", kdf.Algorithm);
            Assert.True(kdf.MemoryMiB >= 16 && kdf.Iterations >= 2 && kdf.Parallelism >= 1); // o padrão do app não é fraco
            Assert.Contains("MiB", kdf.ToString());

            var novo = kdf with { Iterations = 4, MemoryBytes = 32UL * 1024 * 1024, Parallelism = 3 };
            vm.SetKdf(v.Id, novo);
            Assert.True(v.HasUnsavedChanges);
            Assert.Equal(novo, vm.GetKdf(v.Id));
            await vm.SaveAsync(v.Id);

            // Medir não muda o banco nem o que está configurado.
            var t = await vm.MeasureUnlockAsync(v.Id);
            Assert.True(t > TimeSpan.Zero);
            var tCand = await vm.MeasureUnlockAsync(v.Id, kdf with { Iterations = 1, MemoryBytes = KdfSettings.MinMemory, Parallelism = 1 });
            Assert.True(tCand > TimeSpan.Zero);
            Assert.Equal(novo, vm.GetKdf(v.Id));

            Assert.Throws<ArgumentException>(() => vm.SetKdf(v.Id, novo with { Iterations = 0 }));
            Assert.Throws<ArgumentException>(() => vm.SetKdf(v.Id, novo with { MemoryBytes = 1024 }));
            Assert.Throws<ArgumentException>(() => vm.SetKdf(v.Id, novo with { MemoryBytes = 8UL << 30 }));
            Assert.Throws<ArgumentException>(() => vm.SetKdf(v.Id, novo with { Parallelism = 0 }));
            Assert.Throws<ArgumentException>(() => vm.SetKdf(v.Id, novo with { Algorithm = "AES-KDF" }));
        }

        using var reaberto = await OpenAsync(loc, Old);
        var lido = reaberto.GetKdf(reaberto.OpenVaults.Single().Id);
        Assert.Equal((4UL, 32UL, 3U), (lido.Iterations, lido.MemoryMiB, lido.Parallelism)); // persistiu no arquivo
        Assert.Single(reaberto.Search("GitHub"));
    }

    [Fact]
    public async Task Argon2d_e_aceito_e_trocar_a_senha_mantem_os_parametros()
    {
        var loc = LocalLoc;
        using (var vm = new VaultManager())
        {
            var v = await CreateAsync(vm, loc, Old);
            vm.SetKdf(v.Id, vm.GetKdf(v.Id) with { Algorithm = "Argon2d" });
            await vm.SaveAsync(v.Id);
            await vm.ChangeMasterKeyAsync(v.Id, New, KeyFileChange.Keep);
            Assert.Equal("Argon2d", vm.GetKdf(v.Id).Algorithm);
        }
        using var again = await OpenAsync(loc, New);
        Assert.Equal("Argon2d", again.GetKdf(again.OpenVaults.Single().Id).Algorithm);
    }
}
