namespace Vault.Storage;

/// <summary>Identificador opaco de versão remota (rev do Dropbox, ETag do Drive, carimbo local).</summary>
public sealed record RemoteVersion(string Value)
{
    public override string ToString() => Value;
}

/// <summary>Arquivo .kdbx (ou pasta, quando <paramref name="IsFolder"/>) listado por um provedor.</summary>
public sealed record StorageFileInfo(string Path, string Name, RemoteVersion Version, DateTimeOffset? LastModified,
    bool IsFolder = false);

public sealed record DownloadedFile(byte[] Content, RemoteVersion Version);

/// <summary>O arquivo remoto mudou desde o download: é preciso baixar, mesclar e tentar de novo.</summary>
public sealed class StorageConflictException(string path, RemoteVersion? expected, RemoteVersion? actual)
    : Exception($"Conflito de versão em '{path}': esperado {expected?.Value ?? "(novo)"}, atual {actual?.Value ?? "(inexistente)"}.")
{
    public string Path { get; } = path;
    public RemoteVersion? Expected { get; } = expected;
    public RemoteVersion? Actual { get; } = actual;
}

/// <summary>O provedor precisa que o usuário (re)autorize o acesso (token ausente, expirado ou revogado).</summary>
public sealed class StorageAuthRequiredException(string providerId, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string ProviderId { get; } = providerId;
}

/// <summary>Erro do serviço remoto que não é conflito nem falta de autorização.</summary>
public class StorageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>O serviço não pôde ser alcançado (sem internet, tempo esgotado): vale tentar depois ou usar a cópia offline.</summary>
public sealed class StorageUnavailableException(string message, Exception? inner = null)
    : StorageException(message, inner);
