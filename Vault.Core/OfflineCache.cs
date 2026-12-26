using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vault.Storage;

namespace Vault.Core;

/// <summary>Cópia local de um banco remoto. <see cref="Content"/> é o próprio .kdbx (já cifrado).</summary>
/// <param name="BaseVersion">Versão remota sobre a qual a cópia foi feita (para mesclar depois).</param>
/// <param name="Pending">A cópia tem alterações que o serviço remoto ainda não recebeu.</param>
public sealed record CachedVault(byte[] Content, RemoteVersion BaseVersion, bool Pending, DateTimeOffset StoredAt);

/// <summary>
/// Cache offline: guarda o arquivo .kdbx (que já é cifrado; nunca a senha) de bancos remotos para abrir sem
/// internet e enviar as alterações depois.
/// </summary>
public interface IOfflineCache
{
    /// <summary>Desligado = nada é lido nem gravado (as cópias existentes ficam, mas não são usadas).</summary>
    bool Enabled { get; set; }

    Task<CachedVault?> LoadAsync(string providerId, string path, CancellationToken ct = default);
    /// <summary>Guarda a cópia. Devolve false se não gravou (cache desligado ou sem espaço/permissão).</summary>
    Task<bool> StoreAsync(string providerId, string path, byte[] content, RemoteVersion baseVersion, bool pending,
        CancellationToken ct = default);

    /// <summary>Apaga a cópia de um banco. Se <paramref name="keepPending"/>, não apaga quando há alterações não enviadas.</summary>
    Task DeleteAsync(string providerId, string path, bool keepPending = false);

    /// <summary>Apaga todas as cópias (inclusive as com alterações pendentes: o chamador deve avisar o usuário).</summary>
    void Clear();

    long SizeBytes();
    bool HasPending();
}

/// <summary>
/// Cache em pasta do app (padrão: ~/.config/Kavra/offline). Um par <c>&lt;hash&gt;.kdbx</c>/<c>&lt;hash&gt;.json</c> por
/// banco; o nome vem do SHA-256 de provedor+caminho, então o caminho (que pode ter dados pessoais) não vai para o disco.
/// Grava de forma atômica (temporário + troca).
/// </summary>
public sealed class FileOfflineCache(string directory) : IOfflineCache
{
    private sealed record Meta(string BaseVersion, bool Pending, DateTimeOffset StoredAt);

    public static string DefaultDirectory => Path.Combine(AppPaths.DataDirectory, "offline");

    public bool Enabled { get; set; } = true;

    private string Key(string providerId, string path) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(providerId + "\n" + path)));

    private string DataFile(string key) => Path.Combine(directory, key + ".kdbx");
    private string MetaFile(string key) => Path.Combine(directory, key + ".json");

    public async Task<CachedVault?> LoadAsync(string providerId, string path, CancellationToken ct = default)
    {
        if (!Enabled) return null;
        var key = Key(providerId, path);
        try
        {
            if (!File.Exists(DataFile(key)) || !File.Exists(MetaFile(key))) return null;
            var meta = JsonSerializer.Deserialize<Meta>(await File.ReadAllTextAsync(MetaFile(key), ct).ConfigureAwait(false));
            if (meta is null) return null;
            var bytes = await File.ReadAllBytesAsync(DataFile(key), ct).ConfigureAwait(false);
            return new CachedVault(bytes, new RemoteVersion(meta.BaseVersion), meta.Pending, meta.StoredAt);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null; // cópia ilegível não pode impedir o app de funcionar
        }
    }

    public async Task<bool> StoreAsync(string providerId, string path, byte[] content, RemoteVersion baseVersion, bool pending,
        CancellationToken ct = default)
    {
        if (!Enabled) return false;
        var key = Key(providerId, path);
        try
        {
            Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            // Dados primeiro, metadados por último: sem metadados a cópia é ignorada (nunca meio gravada).
            await WriteAtomicAsync(DataFile(key), content, ct).ConfigureAwait(false);
            var meta = JsonSerializer.SerializeToUtf8Bytes(new Meta(baseVersion.Value, pending, DateTimeOffset.UtcNow));
            await WriteAtomicAsync(MetaFile(key), meta, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem espaço/permissão: o cache é um extra, não pode quebrar a gravação do banco.
            return false;
        }
    }

    private static async Task WriteAtomicAsync(string file, byte[] bytes, CancellationToken ct)
    {
        var tmp = file + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, file, overwrite: true);
    }

    public async Task DeleteAsync(string providerId, string path, bool keepPending = false)
    {
        var key = Key(providerId, path);
        try
        {
            if (keepPending)
            {
                var meta = File.Exists(MetaFile(key))
                    ? JsonSerializer.Deserialize<Meta>(await File.ReadAllTextAsync(MetaFile(key)).ConfigureAwait(false))
                    : null;
                if (meta?.Pending == true) return;
            }
            File.Delete(MetaFile(key));
            File.Delete(DataFile(key));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    public void Clear()
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (var f in Directory.EnumerateFiles(directory)) File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public long SizeBytes()
    {
        try
        {
            return Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, "*.kdbx").Sum(f => new FileInfo(f).Length)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public bool HasPending()
    {
        try
        {
            return Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*.json").Any(f =>
            {
                try { return JsonSerializer.Deserialize<Meta>(File.ReadAllText(f))?.Pending == true; }
                catch (Exception ex) when (ex is IOException or JsonException) { return false; }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
