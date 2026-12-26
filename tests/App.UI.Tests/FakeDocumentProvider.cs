using System.Security.Cryptography;
using Vault.Storage;

namespace App.UI.Tests;

/// <summary>Imita o provedor de documentos do Android (URIs content://) em memória.</summary>
public sealed class FakeDocumentProvider : IStorageProvider
{
    private readonly Dictionary<string, (string Name, byte[] Data)> _docs = [];

    public string ProviderId => "documento";

    /// <summary>false = simula o Drive/serviço sem conexão (as operações falham como um provedor real falharia).</summary>
    public bool Online { get; set; } = true;

    /// <summary>Erro a lançar enquanto offline (ex.: autorização perdida). Padrão: sem conexão.</summary>
    public Exception? OfflineError { get; set; }

    private void Check()
    {
        if (!Online) throw OfflineError ?? new StorageUnavailableException("Sem conexão (teste).");
    }

    public void Add(string uri, string name, byte[] data) => _docs[uri] = (name, data);

    public string DescribePath(string path) => _docs.TryGetValue(path, out var d) ? d.Name : path;

    public Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StorageFileInfo>>([]);

    public Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        Check();
        return Download(path);
    }

    private Task<DownloadedFile> Download(string path) =>
        _docs.TryGetValue(path, out var d)
            ? Task.FromResult(new DownloadedFile((byte[])d.Data.Clone(), V(d.Data))) // cópia, como um provedor real
            : throw new FileNotFoundException(path);

    public Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default)
    {
        Check();
        return Task.FromResult(_docs.TryGetValue(path, out var d) ? V(d.Data) : null);
    }

    public Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content, RemoteVersion? expectedVersion,
        CancellationToken ct = default)
    {
        Check();
        if (!_docs.TryGetValue(path, out var d) || V(d.Data) != expectedVersion)
            throw new StorageConflictException(path, expectedVersion, null);
        _docs[path] = (d.Name, content.ToArray());
        return Task.FromResult(V(content.Span));
    }

    private static RemoteVersion V(ReadOnlySpan<byte> b) => new(Convert.ToHexString(SHA256.HashData(b)));
}
