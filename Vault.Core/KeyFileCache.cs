using System.Security.Cryptography;
using System.Text;
using Vault.Storage.Secrets;

namespace Vault.Core;

/// <summary>
/// Cópia do keyfile que mora num serviço online (Dropbox, Drive), para abrir o banco sem internet.
/// Vai para o cofre de segredos do sistema (<see cref="ISecretStore"/>: Keystore no Android, Secret Service/KWallet
/// no Linux), nunca para um arquivo comum; nenhuma cifra é implementada aqui. Só funciona com cofre persistente
/// e com o cache offline ligado, e é apagada junto com as cópias offline. O nome do segredo é um SHA-256 do
/// caminho (não revela onde está o keyfile).
/// </summary>
public sealed class KeyFileCache(ISecretStore store)
{
    /// <summary>Keyfiles maiores que isso não são guardados (o cofre é para segredos pequenos).</summary>
    public const int MaxBytes = 64 * 1024;

    private const string IndexKey = "keyfile-cache/index";
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Acompanha a opção "cópias offline" das configurações.</summary>
    public bool Enabled { get; set; } = true;

    public bool IsAvailable => Enabled && store.IsPersistent;

    private static string KeyFor(string providerId, string path) =>
        "keyfile-cache/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(providerId + "\n" + path)));

    public async Task<bool> StoreAsync(string providerId, string path, byte[] data, CancellationToken ct = default)
    {
        if (!IsAvailable || data.Length is 0 or > MaxBytes) return false;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var key = KeyFor(providerId, path);
            await store.SetAsync(key, Convert.ToBase64String(data), ct).ConfigureAwait(false);
            var index = await ReadIndexAsync(ct).ConfigureAwait(false);
            if (index.Add(key)) await WriteIndexAsync(index, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // sem cofre agora: abrir online continua funcionando, só não há cópia para o offline
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A cópia guardada, ou null (desligado, sem cofre, nunca guardada, apagada).</summary>
    public async Task<byte[]?> LoadAsync(string providerId, string path, CancellationToken ct = default)
    {
        if (!IsAvailable) return null;
        try
        {
            var text = await store.GetAsync(KeyFor(providerId, path), ct).ConfigureAwait(false);
            return text is null ? null : Convert.FromBase64String(text);
        }
        catch (Exception ex) when (ex is FormatException or Storage.StorageException)
        {
            return null;
        }
    }

    public async Task RemoveAsync(string providerId, string path, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var key = KeyFor(providerId, path);
            await store.DeleteAsync(key, ct).ConfigureAwait(false);
            var index = await ReadIndexAsync(ct).ConfigureAwait(false);
            if (index.Remove(key)) await WriteIndexAsync(index, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Storage.StorageException)
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Apaga todas as cópias (limpar cópias offline, desligar a opção).</summary>
    public async Task ClearAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var key in await ReadIndexAsync(ct).ConfigureAwait(false))
                await store.DeleteAsync(key, ct).ConfigureAwait(false);
            await store.DeleteAsync(IndexKey, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Storage.StorageException)
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HashSet<string>> ReadIndexAsync(CancellationToken ct)
    {
        var text = await store.GetAsync(IndexKey, ct).ConfigureAwait(false);
        return text is null ? [] : [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
    }

    private Task WriteIndexAsync(HashSet<string> index, CancellationToken ct) =>
        index.Count == 0 ? store.DeleteAsync(IndexKey, ct) : store.SetAsync(IndexKey, string.Join('\n', index), ct);
}
