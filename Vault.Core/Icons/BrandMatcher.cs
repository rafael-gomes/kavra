namespace Vault.Core.Icons;

/// <summary>Uma marca do catálogo embutido (<see cref="BrandCatalog"/>).</summary>
public sealed record Brand(string Slug, string Name, string Color, IReadOnlyList<string> Domains, IReadOnlyList<string> Packages);

public static partial class BrandCatalog
{
    private static readonly Dictionary<string, Brand> ByDomain = Build(b => b.Domains);
    private static readonly Dictionary<string, Brand> ByPackage = Build(b => b.Packages);

    private static Dictionary<string, Brand> Build(Func<Brand, IReadOnlyList<string>> keys)
    {
        var map = new Dictionary<string, Brand>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in All)
            foreach (var k in keys(b)) map.TryAdd(k, b);
        return map;
    }

    /// <summary>
    /// Marca do endereço da entrada, ou null. Site: compara o host e os domínios acima dele, do mais específico ao mais
    /// geral ("mail.google.com" → Gmail antes de Google; "www.github.com" → GitHub). App: "androidapp://pacote".
    /// Nada sai do aparelho: é só uma tabela embutida.
    /// </summary>
    public static Brand? Match(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        const string app = "androidapp://";
        if (url.StartsWith(app, StringComparison.OrdinalIgnoreCase))
            return ByPackage.GetValueOrDefault(url[app.Length..].TrimEnd('/'));

        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) return null;
        var host = uri.Host.TrimEnd('.');
        while (true)
        {
            if (ByDomain.TryGetValue(host, out var brand)) return brand;
            int dot = host.IndexOf('.');
            if (dot < 0 || host.IndexOf('.', dot + 1) < 0) return null; // parou no domínio de 2º nível
            host = host[(dot + 1)..];
        }
    }
}
