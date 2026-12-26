using System.Security.Cryptography;

namespace Vault.Storage.Local;

/// <summary>
/// Provedor de arquivo local. A "versão" é o SHA-256 do conteúdo, para que a checagem de
/// conflito funcione mesmo quando outro programa (KeePassXC, Syncthing) grava o arquivo.
/// A gravação é atômica: escreve num temporário na mesma pasta e depois substitui.
/// </summary>
public sealed class LocalFileStorageProvider : IStorageProvider
{
    // Serializa gravações deste processo no mesmo arquivo (a checagem + troca não é atômica entre processos).
    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    public string ProviderId => "local";

    public Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default)
    {
        var dir = new DirectoryInfo(folder);
        IReadOnlyList<StorageFileInfo> result = dir.EnumerateDirectories()
            .Where(d => !d.Name.StartsWith('.'))
            .Select(d => new StorageFileInfo(d.FullName, d.Name, new RemoteVersion(""), null, IsFolder: true))
            .Concat(dir.EnumerateFiles().Where(f => !f.Name.StartsWith('.'))
                .Select(f => new StorageFileInfo(f.FullName, f.Name, new RemoteVersion(""), f.LastWriteTimeUtc)))
            .ToList();
        return Task.FromResult(result);
    }

    public async Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return new DownloadedFile(bytes, ComputeVersion(bytes));
    }

    public async Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(path)) return null;
        return ComputeVersion(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
    }

    public async Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content,
        RemoteVersion? expectedVersion, CancellationToken ct = default)
    {
        await WriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = await GetVersionAsync(path, ct).ConfigureAwait(false);
            // Criar (expectedVersion null) só vale para arquivo inexistente ou vazio (o seletor de "salvar
            // como" de alguns sistemas já cria o arquivo vazio); nunca sobrescreve conteúdo alheio.
            bool creatingOverEmpty = expectedVersion is null && current == ComputeVersion([]);
            if (current != expectedVersion && !creatingOverEmpty)
                throw new StorageConflictException(path, expectedVersion, current);

            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var tmp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await fs.WriteAsync(content, ct).ConfigureAwait(false);
                    await fs.FlushAsync(ct).ConfigureAwait(false);
                    fs.Flush(flushToDisk: true);
                }
                File.Move(tmp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }

            return ComputeVersion(content.Span);
        }
        finally
        {
            WriteLock.Release();
        }
    }

    private static RemoteVersion ComputeVersion(ReadOnlySpan<byte> content) =>
        new("sha256:" + Convert.ToHexStringLower(SHA256.HashData(content)));
}
