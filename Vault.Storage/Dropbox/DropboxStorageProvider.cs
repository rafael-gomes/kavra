using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vault.Storage.Dropbox;

/// <summary>
/// Dropbox via API HTTP v2. A versão remota é o <c>rev</c> do arquivo; a gravação usa
/// <c>mode=update</c> com o rev esperado e <c>strict_conflict</c>, então o Dropbox recusa
/// se outro cliente gravou depois do nosso download.
/// Com app do tipo "App folder", os caminhos são relativos à pasta Apps/&lt;nome do app&gt;.
/// A listagem traz todas as pastas e arquivos; a tela filtra (.kdbx para bancos, qualquer um para keyfile).
/// </summary>
public sealed class DropboxStorageProvider(DropboxAuth auth, HttpClient http) : IStorageProvider
{
    private const string Api = "https://api.dropboxapi.com/2/";
    private const string Content = "https://content.dropboxapi.com/2/";

    public string ProviderId => DropboxAuth.ProviderId;

    public DropboxAuth Auth => auth;

    public async Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default)
    {
        var result = new List<StorageFileInfo>();
        var page = await RpcAsync("files/list_folder",
            new JsonObject { ["path"] = NormalizeFolder(folder), ["recursive"] = false }, ct).ConfigureAwait(false);
        while (true)
        {
            foreach (var e in page!["entries"]!.AsArray())
            {
                var tag = (string?)e![".tag"];
                var name = (string)e["name"]!;
                var path = (string)e["path_display"]!;
                if (tag == "folder")
                {
                    result.Add(new StorageFileInfo(path, name, new RemoteVersion(""), null, IsFolder: true));
                    continue;
                }
                if (tag != "file") continue;
                result.Add(new StorageFileInfo(path, name, new RemoteVersion((string)e["rev"]!),
                    DateTimeOffset.TryParse((string?)e["server_modified"], out var m) ? m : null));
            }
            if (page["has_more"]?.GetValue<bool>() != true) break;
            page = await RpcAsync("files/list_folder/continue",
                new JsonObject { ["cursor"] = (string)page["cursor"]! }, ct).ConfigureAwait(false);
        }
        return result;
    }

    public async Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        using var resp = await SendAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, Content + "files/download");
            req.Headers.Add("Dropbox-API-Arg", HeaderSafeJson(new JsonObject { ["path"] = NormalizePath(path) }));
            return req;
        }, ct).ConfigureAwait(false);

        if (!resp.Headers.TryGetValues("Dropbox-API-Result", out var values))
            throw new StorageException("Resposta do Dropbox sem metadados (Dropbox-API-Result).");
        var meta = JsonNode.Parse(values.First())!;
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return new DownloadedFile(bytes, new RemoteVersion((string)meta["rev"]!));
    }

    public async Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default)
    {
        try
        {
            var meta = await RpcAsync("files/get_metadata", new JsonObject { ["path"] = NormalizePath(path) }, ct)
                .ConfigureAwait(false);
            return (string?)meta![".tag"] == "file" ? new RemoteVersion((string)meta["rev"]!) : null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public async Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content,
        RemoteVersion? expectedVersion, CancellationToken ct = default)
    {
        JsonObject mode = expectedVersion is null
            ? new JsonObject { [".tag"] = "add" }
            : new JsonObject { [".tag"] = "update", ["update"] = expectedVersion.Value };
        var arg = new JsonObject
        {
            ["path"] = NormalizePath(path),
            ["mode"] = mode,
            ["autorename"] = false,
            ["mute"] = true,
            ["strict_conflict"] = true,
            // O Dropbox recusa o upload se o conteúdo recebido não bater com este hash.
            ["content_hash"] = DropboxContentHash.Compute(content.Span),
        };
        var argHeader = HeaderSafeJson(arg);
        var bytes = content.ToArray();

        try
        {
            using var resp = await SendAsync(() =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, Content + "files/upload")
                {
                    Content = new ByteArrayContent(bytes),
                };
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                req.Headers.Add("Dropbox-API-Arg", argHeader);
                return req;
            }, ct).ConfigureAwait(false);

            var meta = await resp.Content.ReadFromJsonAsync<JsonNode>(ct).ConfigureAwait(false);
            return new RemoteVersion((string)meta!["rev"]!);
        }
        catch (DropboxApiException ex) when (ex.Summary.Contains("/conflict", StringComparison.Ordinal))
        {
            var actual = await GetVersionAsync(path, ct).ConfigureAwait(false);
            throw new StorageConflictException(path, expectedVersion, actual);
        }
    }

    // ---------------------------------------------------------------------------------------------

    private async Task<JsonNode?> RpcAsync(string endpoint, JsonObject arg, CancellationToken ct)
    {
        var json = arg.ToJsonString();
        using var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Api + endpoint)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        }, ct).ConfigureAwait(false);
        return await resp.Content.ReadFromJsonAsync<JsonNode>(ct).ConfigureAwait(false);
    }

    /// <summary>Envia com Bearer; em 401 renova o access token e tenta uma vez mais. Mapeia erros.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> build, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            var token = await auth.GetAccessTokenAsync(forceRefresh: attempt > 0, ct).ConfigureAwait(false);
            using var req = build();
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage resp;
            try
            {
                resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new StorageUnavailableException("O Dropbox demorou demais para responder.", ex); // timeout do HttpClient
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Só a chamada HTTP está dentro deste try: qualquer falha aqui (HttpRequestException, WebException
                // "Connection failure" e exceções Java no Android...) é de rede, seja qual for o tipo.
                throw new StorageUnavailableException($"Sem conexão com o Dropbox: {ex.Message}", ex);
            }

            if (resp.IsSuccessStatusCode) return resp;

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var summary = TryGetErrorSummary(body) ?? body;
                switch (resp.StatusCode)
                {
                    case HttpStatusCode.Unauthorized when attempt == 0:
                        continue; // access token expirado/inválido: renova e repete
                    case HttpStatusCode.Unauthorized:
                        throw new StorageAuthRequiredException(ProviderId, "O Dropbox recusou a autorização. Conecte novamente.");
                    case HttpStatusCode.Conflict when summary.Contains("not_found", StringComparison.Ordinal):
                        throw new FileNotFoundException($"Arquivo não encontrado no Dropbox ({summary}).");
                    case HttpStatusCode.Conflict:
                        throw new DropboxApiException(summary);
                    case HttpStatusCode.TooManyRequests:
                        throw new StorageException("O Dropbox pediu para aguardar (limite de requisições). Tente de novo em instantes.");
                    default:
                        throw new StorageException($"Erro do Dropbox ({(int)resp.StatusCode}): {summary}");
                }
            }
        }
    }

    private static string? TryGetErrorSummary(string body)
    {
        try
        {
            return (string?)JsonNode.Parse(body)?["error_summary"];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// JSON para o cabeçalho Dropbox-API-Arg: caracteres não-ASCII e 0x7F viram \uXXXX
    /// (exigência da API; importante para nomes com acento).
    /// </summary>
    internal static string HeaderSafeJson(JsonNode node)
    {
        var json = node.ToJsonString(new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        var sb = new System.Text.StringBuilder(json.Length);
        foreach (var c in json)
        {
            if (c >= 0x7F) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    internal static string NormalizePath(string path)
    {
        var p = path.Replace('\\', '/').Trim();
        return p.StartsWith('/') ? p : "/" + p;
    }

    private static string NormalizeFolder(string folder)
    {
        return NormalizePath(folder).TrimEnd('/'); // a raiz é "" para a API
    }

    private sealed class DropboxApiException(string summary) : Exception(summary)
    {
        public string Summary { get; } = summary;
    }
}

/// <summary>
/// Content hash do Dropbox: SHA-256 de cada bloco de 4 MiB, concatenados, e SHA-256 do resultado.
/// Serve só para verificar integridade do upload; não tem relação com a criptografia do cofre.
/// </summary>
public static class DropboxContentHash
{
    private const int BlockSize = 4 * 1024 * 1024;

    public static string Compute(ReadOnlySpan<byte> content)
    {
        using var overall = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int offset = 0; offset < content.Length; offset += BlockSize)
        {
            var block = content.Slice(offset, Math.Min(BlockSize, content.Length - offset));
            overall.AppendData(SHA256.HashData(block));
        }
        return Convert.ToHexStringLower(overall.GetHashAndReset());
    }
}
