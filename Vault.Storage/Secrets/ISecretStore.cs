namespace Vault.Storage.Secrets;

/// <summary>
/// Guarda segredos pequenos (refresh tokens) no cofre do sistema:
/// Secret Service/KWallet no Linux, Keychain no macOS, Keystore no Android.
/// </summary>
public interface ISecretStore
{
    /// <summary>False quando não há cofre do sistema disponível (o segredo fica só em memória).</summary>
    bool IsPersistent { get; }

    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, string secret, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

public sealed class InMemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _items = [];
    public bool IsPersistent => false;

    public Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        lock (_items) return Task.FromResult(_items.GetValueOrDefault(key));
    }

    public Task SetAsync(string key, string secret, CancellationToken ct = default)
    {
        lock (_items) _items[key] = secret;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        lock (_items) _items.Remove(key);
        return Task.CompletedTask;
    }
}
