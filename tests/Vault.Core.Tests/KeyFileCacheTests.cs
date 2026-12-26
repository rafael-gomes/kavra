using Vault.Storage;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

public sealed class KeyFileCacheTests
{
    /// <summary>Cofre "do sistema" de mentira, persistente (o InMemorySecretStore real não é).</summary>
    private sealed class PersistentFakeStore : ISecretStore
    {
        public Dictionary<string, string> Items { get; } = [];
        public bool IsPersistent => true;
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Items.GetValueOrDefault(key));
        public Task SetAsync(string key, string secret, CancellationToken ct = default) { Items[key] = secret; return Task.CompletedTask; }
        public Task DeleteAsync(string key, CancellationToken ct = default) { Items.Remove(key); return Task.CompletedTask; }
    }

    private readonly PersistentFakeStore _store = new();

    [Fact]
    public async Task Guarda_e_devolve_os_mesmos_bytes_sem_o_caminho_no_nome_do_segredo()
    {
        var cache = new KeyFileCache(_store);
        byte[] key = [1, 2, 3, 250, 0, 7];
        Assert.True(await cache.StoreAsync("dropbox", "/Chaves/minha chave.keyx", key));

        Assert.Equal(key, await cache.LoadAsync("dropbox", "/Chaves/minha chave.keyx"));
        Assert.Null(await cache.LoadAsync("dropbox", "/outro.keyx"));
        Assert.Null(await cache.LoadAsync("documento", "/Chaves/minha chave.keyx")); // outro provedor
        Assert.All(_store.Items.Keys, k => Assert.DoesNotContain("Chaves", k)); // só hash no nome
    }

    [Fact]
    public async Task Cofre_nao_persistente_ou_opcao_desligada_ou_arquivo_grande_nao_guardam()
    {
        Assert.False(await new KeyFileCache(new InMemorySecretStore()).StoreAsync("dropbox", "/k", [1]));

        var cache = new KeyFileCache(_store) { Enabled = false };
        Assert.False(await cache.StoreAsync("dropbox", "/k", [1]));
        Assert.Null(await cache.LoadAsync("dropbox", "/k"));

        cache.Enabled = true;
        Assert.False(await cache.StoreAsync("dropbox", "/k", new byte[KeyFileCache.MaxBytes + 1]));
        Assert.Empty(_store.Items);
    }

    [Fact]
    public async Task Remover_e_limpar_apagam_tudo_inclusive_o_indice()
    {
        var cache = new KeyFileCache(_store);
        await cache.StoreAsync("dropbox", "/a", [1]);
        await cache.StoreAsync("dropbox", "/b", [2]);
        await cache.RemoveAsync("dropbox", "/a");
        Assert.Null(await cache.LoadAsync("dropbox", "/a"));
        Assert.Equal<byte[]>([2], (await cache.LoadAsync("dropbox", "/b"))!);

        await cache.ClearAsync();
        Assert.Null(await cache.LoadAsync("dropbox", "/b"));
        Assert.Empty(_store.Items); // nada sobrou, nem o índice
    }

    [Fact]
    public async Task Desligar_a_opcao_esconde_a_copia_sem_perder_o_indice_para_limpar()
    {
        var cache = new KeyFileCache(_store);
        await cache.StoreAsync("dropbox", "/a", [1]);
        cache.Enabled = false;
        Assert.Null(await cache.LoadAsync("dropbox", "/a"));
        await cache.ClearAsync(); // a VM chama isto ao desligar
        Assert.Empty(_store.Items);
    }
}
