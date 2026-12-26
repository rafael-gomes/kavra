using Vault.Core.Icons;

namespace Vault.Core.Tests;

/// <summary>Associação do endereço da entrada a um logo do catálogo embutido.</summary>
public sealed class BrandMatcherTests
{
    [Theory]
    [InlineData("https://github.com/login", "github")]
    [InlineData("https://www.github.com", "github")]
    [InlineData("github.com", "github")]
    [InlineData("https://mail.google.com/mail/u/0", "gmail")]
    [InlineData("https://accounts.google.com", "google")]
    [InlineData("https://www.google.com.br", "google")]
    [InlineData("https://app.nubank.com.br", "nubank")]
    [InlineData("androidapp://com.nu.production", "nubank")]
    [InlineData("https://twitter.com/home", "x")]
    [InlineData("HTTPS://WWW.NETFLIX.COM/br/", "netflix")]
    public void Reconhece_o_servico(string url, string slug) => Assert.Equal(slug, BrandCatalog.Match(url)?.Slug);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://banco.exemplo.com.br")]
    [InlineData("https://github.com.golpe.example")] // domínio parecido não engana
    [InlineData("ssh://vps.exemplo.com")]
    [InlineData("androidapp://com.desconhecido")]
    [InlineData("não é endereço")]
    public void Desconhecido_fica_sem_logo(string? url) => Assert.Null(BrandCatalog.Match(url));

    [Fact]
    public void Catalogo_sem_dominio_ou_pacote_repetido_e_cores_validas()
    {
        var doms = BrandCatalog.All.SelectMany(b => b.Domains).ToList();
        Assert.Equal(doms.Count, doms.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var pkgs = BrandCatalog.All.SelectMany(b => b.Packages).ToList();
        Assert.Equal(pkgs.Count, pkgs.Distinct().Count());
        Assert.All(BrandCatalog.All, b => Assert.Matches("^#[0-9A-F]{6}$", b.Color));
    }
}
