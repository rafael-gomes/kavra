using System.Globalization;

namespace Vault.Core;

/// <summary>
/// Fonte de "intervalos" do Have I Been Pwned (k-anonimato): dado o prefixo de 5 caracteres hexadecimais do SHA-1
/// da senha, devolve as linhas <c>SUFIXO:CONTAGEM</c>. Só o prefixo sai do aparelho.
/// </summary>
public interface IPwnedRangeSource
{
    Task<string> GetRangeAsync(string prefix, CancellationToken ct = default);
}

/// <summary>Cliente HTTP da API de intervalos (<c>api.pwnedpasswords.com/range/{prefixo}</c>).</summary>
public sealed class PwnedPasswordsClient(HttpClient http, string baseUrl = "https://api.pwnedpasswords.com/range/")
    : IPwnedRangeSource
{
    public async Task<string> GetRangeAsync(string prefix, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + prefix);
        // Preenchimento: a API acrescenta linhas falsas (contagem 0), escondendo quantos sufixos reais existem.
        request.Headers.Add("Add-Padding", "true");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>HttpClient com User-Agent genérico (sem dados do usuário).</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Kavra/0.1");
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    /// <summary>Contagem do sufixo na resposta (0 se ausente ou se for linha de preenchimento).</summary>
    internal static long FindCount(string body, string suffix)
    {
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(':');
            if (parts.Length == 2 && parts[0].Equals(suffix, StringComparison.OrdinalIgnoreCase)
                && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                return n;
        }
        return 0;
    }
}
