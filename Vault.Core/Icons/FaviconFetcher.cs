using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Vault.Storage;

namespace Vault.Core.Icons;

/// <summary>Por que o ícone do site não veio. A mensagem já é a que o usuário lê (sem a URL da entrada).</summary>
public enum FaviconProblem { InvalidUrl, PrivateAddress, NoConnection, Timeout, NoIcon, TooLarge, SvgOnly }

public sealed class FaviconException(FaviconProblem problem, string message) : Exception(message)
{
    public FaviconProblem Problem { get; } = problem;

    internal static FaviconException Of(FaviconProblem problem) => new(problem, problem switch
    {
        FaviconProblem.InvalidUrl => "A entrada não tem um endereço http ou https",
        FaviconProblem.PrivateAddress => "Endereço local não permitido",
        FaviconProblem.NoConnection => "Sem conexão",
        FaviconProblem.Timeout => "O site demorou demais para responder",
        FaviconProblem.TooLarge => "Imagem grande demais",
        FaviconProblem.SvgOnly => "O site só oferece ícone em SVG",
        _ => "O site não oferece ícone",
    });
}

/// <summary>Imagem baixada: bytes e formato detectado ("png", "ico", "jpeg", "gif" ou "webp").</summary>
public sealed record FaviconImage(byte[] Data, string Format);

/// <summary>Quem sabe buscar o ícone de um site (nos testes, um falso).</summary>
public interface IFaviconSource
{
    Task<FaviconImage> FetchAsync(string entryUrl, CancellationToken ct = default);
}

/// <summary>
/// Baixa o ícone (favicon) do site de uma entrada. Só roda quando o usuário pede.
/// <list type="bullet">
/// <item>Envia só o host (e a porta, se não for a padrão) da URL: nunca caminho, query, usuário, senha, cookies ou Referer.</item>
/// <item>Página inicial (até 512 KB) → <c>&lt;link rel="icon"&gt;</c> (prefere PNG de até 256 px) → <c>/favicon.ico</c>.</item>
/// <item>10 s no total, 3 redirecionamentos no máximo, imagem de até 1 MB; PNG, ICO, JPEG, GIF e WebP (SVG não).</item>
/// <item>Recusa localhost e endereços locais/privados (também depois de resolver o DNS e em cada redirecionamento), para que
/// uma URL gravada no banco não sirva para sondar a rede interna.</item>
/// </list>
/// O <see cref="HttpClient"/> recebido NÃO pode seguir redirecionamentos sozinho (use <see cref="CreateClient"/>): cada
/// salto é conferido aqui.
/// </summary>
public sealed partial class FaviconFetcher(HttpClient http, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
    : IFaviconSource
{
    public const int MaxPageBytes = 512 * 1024;
    public const int MaxImageBytes = 1024 * 1024;
    public const int MaxRedirects = 3;
    private const int MaxCandidates = 4;

    /// <summary>Tempo total (página + imagens). Só os testes mudam.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve =
        resolve ?? ((host, ct) => Dns.GetHostAddressesAsync(host, ct));

    /// <summary>HttpClient próprio do buscador: sem redirecionamento automático, sem cookies, User-Agent genérico.</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        handler ??= new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        var client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Kavra", null));
        return client;
    }

    public async Task<FaviconImage> FetchAsync(string entryUrl, CancellationToken ct = default)
    {
        var origin = OriginOf(entryUrl) ?? throw FaviconException.Of(FaviconProblem.InvalidUrl);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try
        {
            return await FetchCoreAsync(origin, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw FaviconException.Of(FaviconProblem.Timeout);
        }
        catch (Exception ex) when (ex is not FaviconException && ex is not OperationCanceledException
                                       && NetworkErrors.IsNetworkFailure(ex, cts.Token))
        {
            throw FaviconException.Of(FaviconProblem.NoConnection);
        }
    }

    /// <summary>"https://host/" (ou com a porta, se não for a padrão), ou null se a URL não é http/https.</summary>
    internal static Uri? OriginOf(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return null;
        if (string.IsNullOrEmpty(u.Host)) return null;
        var authority = u.IsDefaultPort ? u.Host : $"{u.Host}:{u.Port}";
        return Uri.TryCreate($"{u.Scheme}://{authority}/", UriKind.Absolute, out var origin) ? origin : null;
    }

    private async Task<FaviconImage> FetchCoreAsync(Uri origin, CancellationToken ct)
    {
        await EnsurePublicAsync(origin, ct).ConfigureAwait(false); // o host da própria entrada: erro claro
        bool sawSvg = false, tooLarge = false, networkFailure = false, gotResponse = false;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        var queue = new List<Uri>();
        var baseUri = origin;

        try
        {
            if (await GetAsync(origin, MaxPageBytes, truncate: true, ct).ConfigureAwait(false) is { } page)
            {
                gotResponse = true;
                baseUri = page.FinalUri;
                var candidates = ParseLinks(System.Text.Encoding.UTF8.GetString(page.Body), page.FinalUri);
                sawSvg |= candidates.Any(c => c.IsSvg);
                queue.AddRange(Rank(candidates.Where(c => !c.IsSvg)).Take(MaxCandidates).Select(c => c.Uri));
            }
        }
        catch (Exception ex) when (ex is not FaviconException && ex is not OperationCanceledException
                                       && NetworkErrors.IsNetworkFailure(ex, ct))
        {
            networkFailure = true;
        }
        queue.Add(new Uri(baseUri, "/favicon.ico"));

        foreach (var uri in queue)
        {
            if (!tried.Add(uri.AbsoluteUri)) continue;
            try
            {
                if (await GetAsync(uri, MaxImageBytes, truncate: false, ct).ConfigureAwait(false) is not { } image) continue;
                gotResponse = true;
                switch (Sniff(image.Body))
                {
                    case "svg": sawSvg = true; break;
                    case { } format: return new FaviconImage(image.Body, format);
                }
            }
            catch (FaviconException ex) when (ex.Problem == FaviconProblem.TooLarge) { tooLarge = true; }
            catch (FaviconException ex) when (ex.Problem == FaviconProblem.PrivateAddress) { } // ícone em host local: ignora
            catch (Exception ex) when (ex is not FaviconException && ex is not OperationCanceledException
                                           && NetworkErrors.IsNetworkFailure(ex, ct))
            {
                networkFailure = true;
            }
        }

        if (tooLarge) throw FaviconException.Of(FaviconProblem.TooLarge);
        if (sawSvg) throw FaviconException.Of(FaviconProblem.SvgOnly);
        throw FaviconException.Of(networkFailure && !gotResponse ? FaviconProblem.NoConnection : FaviconProblem.NoIcon);
    }

    private sealed record Fetched(Uri FinalUri, byte[] Body);

    /// <summary>GET com redirecionamentos conferidos um a um. null = o site não tem o recurso (404, redirecionamentos demais...).</summary>
    private async Task<Fetched?> GetAsync(Uri uri, int limit, bool truncate, CancellationToken ct)
    {
        for (int redirects = 0; ; redirects++)
        {
            await EnsurePublicAsync(uri, ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri); // sem Referer, sem credenciais
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (redirects >= MaxRedirects || response.Headers.Location is not { } location) return null;
                var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps) return null;
                uri = next;
                continue;
            }
            if (!response.IsSuccessStatusCode) return null;
            if (!truncate && response.Content.Headers.ContentLength > limit) throw FaviconException.Of(FaviconProblem.TooLarge);

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                ms.Write(buffer, 0, read);
                if (ms.Length > limit)
                {
                    if (!truncate) throw FaviconException.Of(FaviconProblem.TooLarge);
                    break;
                }
            }
            var body = ms.ToArray();
            return new Fetched(uri, truncate && body.Length > limit ? body[..limit] : body);
        }
    }

    // ---------- Endereços locais ----------

    private async Task EnsurePublicAsync(Uri uri, CancellationToken ct)
    {
        var host = uri.IdnHost.Trim('[', ']').TrimEnd('.');
        if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            throw FaviconException.Of(FaviconProblem.PrivateAddress);

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal)) addresses = [literal];
        else
        {
            addresses = await _resolve(host, ct).WaitAsync(ct).ConfigureAwait(false);
            if (addresses.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
        }
        if (addresses.Any(IsPrivate)) throw FaviconException.Of(FaviconProblem.PrivateAddress);
    }

    /// <summary>Loopback, privados, link-local, CGNAT, "não especificado", multicast e reservados (IPv4 e IPv6).</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return b[0] == 0 || b[0] == 10 || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] is >= 16 and <= 31)
                   || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] >= 224;
        return address.Equals(IPAddress.IPv6None) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal
               || address.IsIPv6SiteLocal || address.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC;
    }

    // ---------- HTML e formatos ----------

    internal sealed record Candidate(Uri Uri, int Size, bool IsSvg, bool IsPng);

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();
    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTagRegex();
    [GeneratedRegex("""([a-zA-Z][a-zA-Z0-9:_-]*)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'>]+))""")]
    private static partial Regex AttributeRegex();
    [GeneratedRegex(@"(\d+)\s*[xX]\s*(\d+)")]
    private static partial Regex SizeRegex();

    /// <summary>Links de ícone da página (rel icon, shortcut icon, apple-touch-icon), com o href resolvido.</summary>
    internal static List<Candidate> ParseLinks(string html, Uri pageUri)
    {
        var result = new List<Candidate>();
        html = CommentRegex().Replace(html, "");
        foreach (Match tag in LinkTagRegex().Matches(html))
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match a in AttributeRegex().Matches(tag.Value))
                attrs.TryAdd(a.Groups[1].Value, WebUtility.HtmlDecode(
                    a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value));

            if (!attrs.TryGetValue("rel", out var rel) || !attrs.TryGetValue("href", out var href)) continue;
            var tokens = rel.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool apple = tokens.Any(t => t.StartsWith("apple-touch-icon", StringComparison.Ordinal));
            if (!(tokens.Contains("icon") || apple) || tokens.Contains("mask-icon")) continue;
            href = href.Trim();
            if (href.Length == 0 || !Uri.TryCreate(pageUri, href, out var uri)) continue;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) continue;

            attrs.TryGetValue("type", out var type);
            attrs.TryGetValue("sizes", out var sizes);
            var path = uri.AbsolutePath.ToLowerInvariant();
            bool svg = type?.Contains("svg", StringComparison.OrdinalIgnoreCase) == true || path.EndsWith(".svg", StringComparison.Ordinal);
            bool png = type?.Contains("png", StringComparison.OrdinalIgnoreCase) == true || path.EndsWith(".png", StringComparison.Ordinal);
            int size = 0;
            foreach (Match m in SizeRegex().Matches(sizes ?? ""))
                size = Math.Max(size, Math.Max(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
            if (size == 0 && apple) size = 180; // o tamanho típico quando o site não diz
            result.Add(new Candidate(uri, size, svg, png));
        }
        return result;
    }

    /// <summary>Do melhor para o pior: de 32 a 256 px (maior primeiro), sem tamanho, acima de 256 (menor primeiro), abaixo de 32.</summary>
    internal static IEnumerable<Candidate> Rank(IEnumerable<Candidate> candidates) => candidates
        .OrderBy(c => c.Size switch { >= 32 and <= IcoReader.PreferredMaxSize => 0, 0 => 1, > IcoReader.PreferredMaxSize => 2, _ => 3 })
        .ThenBy(c => c.Size switch { >= 32 and <= IcoReader.PreferredMaxSize => -c.Size, > IcoReader.PreferredMaxSize => c.Size, 0 => 0, _ => -c.Size })
        .ThenBy(c => c.IsPng ? 0 : 1);

    /// <summary>Formato pelos primeiros bytes ("svg" para o que não pode ser usado); null se não é imagem conhecida.</summary>
    internal static string? Sniff(byte[] d)
    {
        if (d.Length >= 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47) return "png";
        if (IcoReader.IsIco(d)) return "ico";
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return "jpeg";
        if (d.Length >= 6 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8') return "gif";
        if (d.Length >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F'
            && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return "webp";
        var head = System.Text.Encoding.UTF8.GetString(d, 0, Math.Min(d.Length, 512)).TrimStart('﻿', ' ', '\t', '\r', '\n');
        return head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)
               || (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && head.Contains("<svg", StringComparison.OrdinalIgnoreCase))
            ? "svg" : null;
    }
}
