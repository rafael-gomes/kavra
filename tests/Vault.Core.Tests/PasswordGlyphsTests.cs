namespace Vault.Core.Tests;

/// <summary>Classes de caractere usadas para colorir senhas e na tela "letra por letra".</summary>
public sealed class PasswordGlyphsTests
{
    [Fact]
    public void Separa_letras_numeros_simbolos_e_espaco()
    {
        var glyphs = PasswordGlyphs.Split("Il1|O0 é");
        Assert.Equal(
            [GlyphKind.Letter, GlyphKind.Letter, GlyphKind.Digit, GlyphKind.Symbol, GlyphKind.Letter, GlyphKind.Digit,
             GlyphKind.Space, GlyphKind.Letter],
            glyphs.Select(g => g.Kind));
        Assert.Equal(Enumerable.Range(1, 8), glyphs.Select(g => g.Position));
    }

    [Fact]
    public void Junta_vizinhos_do_mesmo_tipo()
    {
        var runs = PasswordGlyphs.Runs("abc123#$x");
        Assert.Equal([new GlyphRun(GlyphKind.Letter, "abc"), new GlyphRun(GlyphKind.Digit, "123"),
            new GlyphRun(GlyphKind.Symbol, "#$"), new GlyphRun(GlyphKind.Letter, "x")], runs);
    }

    [Fact]
    public void Emoji_e_acento_combinado_contam_como_um_caractere()
    {
        // "e" + acento combinado (2 chars) e um emoji (par substituto): 2 posições, nenhuma partida ao meio.
        var glyphs = PasswordGlyphs.Split("é🔑");
        Assert.Equal(2, glyphs.Count);
        Assert.Equal("é", glyphs[0].Text);
        Assert.Equal(GlyphKind.Letter, glyphs[0].Kind);
        Assert.Equal(GlyphKind.Symbol, glyphs[1].Kind);
        Assert.Equal("é🔑", string.Concat(PasswordGlyphs.Runs("é🔑").Select(r => r.Text)));
    }

    [Fact]
    public void Vazio_ou_nulo_nao_tem_caracteres()
    {
        Assert.Empty(PasswordGlyphs.Split(""));
        Assert.Empty(PasswordGlyphs.Split(null));
        Assert.Empty(PasswordGlyphs.Runs(null));
    }
}
