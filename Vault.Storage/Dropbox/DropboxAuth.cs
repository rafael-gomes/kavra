using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Vault.Storage.Secrets;

namespace Vault.Storage.Dropbox;

/// <param name="AppKey">App key do app criado no Dropbox App Console. Não é segredo (fluxo PKCE).</param>
/// <param name="RedirectUri">
/// Precisa estar cadastrado EXATAMENTE igual em Settings → OAuth 2 → Redirect URIs.
/// Null = fluxo sem redirect: o Dropbox mostra o código e o usuário cola no app.
/// </param>
public sealed record DropboxOptions(string AppKey, Uri? RedirectUri)
{
    public static readonly Uri DefaultLoopbackRedirect = new("http://localhost:53682/dropbox-callback");
}

/// <summary>Pedido de autorização em andamento (guarde até receber o código).</summary>
public sealed record DropboxAuthorizationRequest(Uri AuthorizeUri, string CodeVerifier, string State);

/// <summary>
/// OAuth 2 com PKCE para o Dropbox. Guarda só o refresh token (no <see cref="ISecretStore"/>);
/// o access token, de vida curta, fica apenas em memória.
/// </summary>
public sealed class DropboxAuth
{
    internal const string ProviderId = "dropbox";
    private const string RefreshTokenKey = "dropbox/refresh-token";
    private static readonly Uri TokenEndpoint = new("https://api.dropboxapi.com/oauth2/token");
    private static readonly Uri RevokeEndpoint = new("https://api.dropboxapi.com/2/auth/token/revoke");

    private readonly DropboxOptions _options;
    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private string? _refreshToken;
    private bool _loaded;
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;

    public DropboxAuth(DropboxOptions options, HttpClient http, ISecretStore secrets, TimeProvider? time = null)
    {
        if (string.IsNullOrWhiteSpace(options.AppKey))
            throw new ArgumentException("Informe o App key do Dropbox.", nameof(options));
        _options = options;
        _http = http;
        _secrets = secrets;
        _time = time ?? TimeProvider.System;
    }

    public DropboxOptions Options => _options;

    /// <summary>True se há um refresh token salvo (não garante que ainda seja válido).</summary>
    public async Task<bool> IsConnectedAsync(CancellationToken ct = default)
    {
        await LoadAsync(ct).ConfigureAwait(false);
        return _refreshToken is not null;
    }

    public DropboxAuthorizationRequest BeginAuthorization()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48)); // 64 caracteres, dentro de [43,128]
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        var query = new Dictionary<string, string>
        {
            ["client_id"] = _options.AppKey,
            ["response_type"] = "code",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["token_access_type"] = "offline",
            ["state"] = state,
        };
        if (_options.RedirectUri is not null) query["redirect_uri"] = _options.RedirectUri.OriginalString;

        var qs = string.Join("&", query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
        return new DropboxAuthorizationRequest(new Uri("https://www.dropbox.com/oauth2/authorize?" + qs), verifier, state);
    }

    /// <summary>Conclui a partir da URL de retorno (fluxo com redirect). Valida o <c>state</c>.</summary>
    public Task CompleteFromCallbackAsync(DropboxAuthorizationRequest request, Uri callback,
        CancellationToken ct = default)
    {
        var q = ParseQuery(callback.Query);
        if (q.TryGetValue("error", out var error))
            throw new StorageAuthRequiredException(ProviderId,
                $"Autorização negada: {q.GetValueOrDefault("error_description") ?? error}");
        if (q.GetValueOrDefault("state") != request.State)
            throw new StorageAuthRequiredException(ProviderId, "Resposta de autorização inválida (state não confere).");
        var code = q.GetValueOrDefault("code")
                   ?? throw new StorageAuthRequiredException(ProviderId, "Resposta sem código de autorização.");
        return CompleteWithCodeAsync(request, code, ct);
    }

    /// <summary>Conclui com o código (colado pelo usuário no fluxo sem redirect, ou extraído do callback).</summary>
    public async Task CompleteWithCodeAsync(DropboxAuthorizationRequest request, string code,
        CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["code"] = code.Trim(),
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = request.CodeVerifier,
            ["client_id"] = _options.AppKey,
        };
        if (_options.RedirectUri is not null) form["redirect_uri"] = _options.RedirectUri.OriginalString;

        var token = await PostTokenAsync(form, ct).ConfigureAwait(false);
        if (token.RefreshToken is null)
            throw new StorageException("O Dropbox não devolveu refresh token (token_access_type=offline).");

        _refreshToken = token.RefreshToken;
        _loaded = true;
        SetAccessToken(token);
        await _secrets.SetAsync(RefreshTokenKey, token.RefreshToken, ct).ConfigureAwait(false);
    }

    /// <summary>Access token válido, renovando com o refresh token se preciso.</summary>
    public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _accessToken is not null && _time.GetUtcNow() < _accessTokenExpiresAt)
                return _accessToken;

            await LoadAsync(ct).ConfigureAwait(false);
            if (_refreshToken is null)
                throw new StorageAuthRequiredException(ProviderId, "Conecte sua conta do Dropbox.");

            var token = await PostTokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = _refreshToken,
                ["client_id"] = _options.AppKey,
            }, ct).ConfigureAwait(false);
            SetAccessToken(token);
            return _accessToken!;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <summary>Revoga o token no Dropbox (melhor esforço) e apaga o refresh token salvo.</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        try
        {
            if (await IsConnectedAsync(ct).ConfigureAwait(false))
            {
                var token = await GetAccessTokenAsync(ct: ct).ConfigureAwait(false);
                using var req = new HttpRequestMessage(HttpMethod.Post, RevokeEndpoint);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var _ = await _http.SendAsync(req, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or StorageAuthRequiredException or StorageException)
        {
            // Sem rede ou token já inválido: apagar localmente é o que importa.
        }
        finally
        {
            _refreshToken = null;
            _accessToken = null;
            _loaded = true;
            await _secrets.DeleteAsync(RefreshTokenKey, ct).ConfigureAwait(false);
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (_loaded) return;
        _refreshToken = await _secrets.GetAsync(RefreshTokenKey, ct).ConfigureAwait(false);
        _loaded = true;
    }

    private void SetAccessToken(TokenResponse token)
    {
        _accessToken = token.AccessToken;
        // Margem de 60 s para não usar um token prestes a expirar.
        _accessTokenExpiresAt = _time.GetUtcNow().AddSeconds(Math.Max(0, token.ExpiresIn - 60));
    }

    private async Task<TokenResponse> PostTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await _http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Só a chamada HTTP está neste try (qualquer tipo de falha dela é de rede). Renovar o token também precisa de internet: sem ela é "sem conexão", não "reconectar".
            throw new StorageUnavailableException($"Sem conexão com o Dropbox: {ex.Message}", ex);
        }
        using var _ = resp;
        if (resp.IsSuccessStatusCode)
            return await resp.Content.ReadFromJsonAsync<TokenResponse>(ct).ConfigureAwait(false)
                   ?? throw new StorageException("Resposta vazia do endpoint de token do Dropbox.");

        // Não incluir o corpo da requisição (tem código/refresh token) em mensagens.
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized &&
            body.Contains("invalid_grant", StringComparison.Ordinal))
        {
            // Refresh token revogado/expirado ou código já usado: precisa autorizar de novo.
            if (form["grant_type"] == "refresh_token")
            {
                _refreshToken = null;
                _accessToken = null;
                await _secrets.DeleteAsync(RefreshTokenKey, ct).ConfigureAwait(false);
            }
            throw new StorageAuthRequiredException(ProviderId, "A autorização do Dropbox expirou ou foi revogada. Conecte novamente.");
        }
        throw new StorageException($"Dropbox recusou o token ({(int)resp.StatusCode}).");
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            result.TryAdd(Uri.UnescapeDataString(kv[0]),
                kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "");
        }
        return result;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("account_id")] string? AccountId);
}

public static class DropboxHttp
{
    /// <summary>HttpClient com User-Agent identificando o app (genérico, sem dados do usuário).</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Kavra/0.1");
        http.Timeout = TimeSpan.FromSeconds(60);
        return http;
    }
}
