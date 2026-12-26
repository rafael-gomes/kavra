using System.Security.Cryptography;
using System.Text.Json;
using Vault.Storage.Secrets;

namespace Vault.Core.Browser;

/// <summary>
/// Extensões pareadas: id → chave de pareamento (32 bytes aleatórios). Guardadas no cofre de segredos do sistema
/// (<see cref="ISecretStore"/>), nunca em arquivo comum. Sem cofre persistente os pareamentos duram só até fechar o app.
/// </summary>
public sealed class PairedClients(ISecretStore store)
{
    private const string Key = "browser/paired-clients";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public sealed record Client(string Id, string Name, string KeyBase64);

    public async Task<IReadOnlyList<Client>> ListAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await ReadAsync(ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public async Task<(string Id, byte[] Key)> AddAsync(string name, CancellationToken ct = default)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = (await ReadAsync(ct).ConfigureAwait(false)).ToList();
            list.Add(new Client(id, name, Convert.ToBase64String(key)));
            await store.SetAsync(Key, JsonSerializer.Serialize(list), ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
        return (id, key);
    }

    /// <summary>Chave do cliente, ou null se não está pareado. Quem chama deve zerar o retorno.</summary>
    public async Task<byte[]?> GetKeyAsync(string id, CancellationToken ct = default) =>
        (await ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(c => c.Id == id) is { } c
            ? Convert.FromBase64String(c.KeyBase64) : null;

    public async Task RemoveAsync(string id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = (await ReadAsync(ct).ConfigureAwait(false)).Where(c => c.Id != id).ToList();
            await store.SetAsync(Key, JsonSerializer.Serialize(list), ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<Client>> ReadAsync(CancellationToken ct)
    {
        var json = await store.GetAsync(Key, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<List<Client>>(json) ?? []; }
        catch (JsonException) { return []; }
    }
}
