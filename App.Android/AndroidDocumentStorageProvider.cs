using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Provider;
using Vault.Storage;
using AUri = Android.Net.Uri;

namespace Kavra.Android;

/// <summary>
/// Arquivos escolhidos no seletor do sistema (Storage Access Framework): armazenamento do aparelho,
/// Google Drive, Dropbox, OneDrive... O "caminho" é a URI content://.
/// - Guarda a permissão de acesso (persistable) para o banco continuar acessível nos recentes.
/// - Versão = SHA-256 do conteúdo (provedores SAF não expõem ETag/rev de forma confiável).
/// - Grava com modo "wt" (trunca) e relê para confirmar; o modo "w", usado por padrão em vários lugares,
///   não trunca em alguns provedores do Android 10+ e deixaria lixo no fim do .kdbx.
/// </summary>
public sealed class AndroidDocumentStorageProvider(Context context) : IStorageProvider
{
    public const string Id = "documento";
    public string ProviderId => Id;

    private ContentResolver Resolver => context.ContentResolver!;

    public Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StorageFileInfo>>([]); // a navegação é feita pelo seletor do sistema

    public async Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        var bytes = await ReadAllAsync(path, ct);
        return new DownloadedFile(bytes, Version(bytes));
    }

    public async Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default)
    {
        try
        {
            return Version(await ReadAllAsync(path, ct));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public async Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content, RemoteVersion? expectedVersion,
        CancellationToken ct = default)
    {
        var current = await GetVersionAsync(path, ct);
        // Criar (expectedVersion null): o seletor "Criar documento" do sistema já cria o arquivo vazio;
        // só aceitamos gravar por cima de um documento vazio, nunca de conteúdo existente.
        bool creatingOverEmpty = expectedVersion is null && current == Version([]);
        if (current != expectedVersion && !creatingOverEmpty)
            throw new StorageConflictException(path, expectedVersion, current);

        var uri = Parse(path);
        Stream? output;
        try
        {
            output = Resolver.OpenOutputStream(uri, "wt");
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or Java.Lang.IllegalArgumentException
                                       or Java.Lang.UnsupportedOperationException)
        {
            // Sem "wt" não dá para garantir que o arquivo é truncado: melhor não gravar.
            throw new StorageException("Este local não permite gravação segura (o provedor não aceita sobrescrever).", ex);
        }
        if (output is null) throw new StorageException("Não foi possível abrir o arquivo para gravação.");

        await using (output)
        {
            await output.WriteAsync(content, ct);
            await output.FlushAsync(ct);
        }

        // Confere o que ficou gravado.
        var written = await ReadAllAsync(path, ct);
        var expected = Version(content.Span);
        if (Version(written) != expected)
            throw new StorageException("A gravação não foi confirmada: o conteúdo lido de volta é diferente.");
        return expected;
    }

    /// <summary>Nome do arquivo (ex.: "pessoal.kdbx") em vez da URI content://.</summary>
    public string DescribePath(string path)
    {
        try
        {
            using var cursor = Resolver.Query(Parse(path), [IOpenableColumns.DisplayName], null, null, null);
            if (cursor is not null && cursor.MoveToFirst()) return cursor.GetString(0) ?? path;
        }
        catch (Exception)
        {
            // Sem permissão ou provedor indisponível: mostra a URI mesmo.
        }
        return path;
    }

    private async Task<byte[]> ReadAllAsync(string path, CancellationToken ct)
    {
        var uri = Parse(path);
        KeepPermission(uri);
        Stream? input;
        try
        {
            input = Resolver.OpenInputStream(uri);
        }
        catch (Java.IO.FileNotFoundException ex)
        {
            throw new FileNotFoundException("Arquivo não encontrado ou sem permissão de acesso.", ex);
        }
        catch (Java.Lang.SecurityException ex)
        {
            throw new UnauthorizedAccessException("O app perdeu a permissão para este arquivo. Escolha-o de novo.", ex);
        }
        if (input is null) throw new FileNotFoundException("Arquivo não encontrado.");

        await using (input)
        {
            using var ms = new MemoryStream();
            await input.CopyToAsync(ms, ct);
            return ms.ToArray();
        }
    }

    /// <summary>Pede ao Android para manter o acesso depois que o app for fechado (necessário para os recentes).</summary>
    private void KeepPermission(AUri uri)
    {
        try
        {
            Resolver.TakePersistableUriPermission(uri,
                ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        catch (Java.Lang.SecurityException)
        {
            try
            {
                Resolver.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission);
            }
            catch (Java.Lang.SecurityException)
            {
                // Provedor não oferece permissão persistente: funciona até o app fechar.
            }
        }
    }

    private static AUri Parse(string path) => AUri.Parse(path) ?? throw new FileNotFoundException(path);

    private static RemoteVersion Version(ReadOnlySpan<byte> content) =>
        new("sha256:" + Convert.ToHexStringLower(SHA256.HashData(content)));
}
