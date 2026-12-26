namespace Vault.Storage;

/// <summary>
/// Abstração de onde o arquivo .kdbx mora (disco local, Dropbox, Google Drive...).
/// Cada banco aberto guarda o seu próprio provedor, o que permite ter bancos
/// em provedores diferentes abertos ao mesmo tempo.
/// </summary>
public interface IStorageProvider
{
    /// <summary>Identificador estável do provedor, ex.: "local", "dropbox", "gdrive".</summary>
    string ProviderId { get; }

    /// <summary>Subpastas e arquivos de uma pasta (não recursivo). Quem chama filtra por extensão.</summary>
    Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default);

    /// <summary>Texto amigável para mostrar ao usuário (ex.: nome do arquivo em vez de uma URI content://).</summary>
    string DescribePath(string path) => path;

    /// <summary>Baixa o arquivo inteiro junto com o identificador da versão baixada.</summary>
    Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default);

    /// <summary>Versão remota atual (ETag/rev), ou null se o arquivo não existe.</summary>
    Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Envia o conteúdo. Se <paramref name="expectedVersion"/> for informado, só grava se a versão
    /// remota ainda for essa; caso contrário lança <see cref="StorageConflictException"/>.
    /// Passar null significa "criar arquivo novo" (falha se já existir).
    /// </summary>
    Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content, RemoteVersion? expectedVersion,
        CancellationToken ct = default);
}
