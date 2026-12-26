namespace Vault.Core.Tests;

public sealed class PasswordGeneratorTests
{
    [Fact]
    public void Respeita_tamanho_e_inclui_todos_os_tipos_escolhidos()
    {
        for (int i = 0; i < 50; i++)
        {
            var s = PasswordGenerator.Generate(new PasswordOptions(Length: 12));
            Assert.Equal(12, s.Length);
            Assert.Contains(s, char.IsAsciiLetterLower);
            Assert.Contains(s, char.IsAsciiLetterUpper);
            Assert.Contains(s, char.IsAsciiDigit);
            Assert.Contains(s, c => !char.IsAsciiLetterOrDigit(c));
        }
    }

    [Fact]
    public void Somente_digitos_e_sem_caracteres_parecidos()
    {
        var s = PasswordGenerator.Generate(new PasswordOptions(30, Lower: false, Upper: false, Symbols: false));
        Assert.All(s, c => Assert.True(char.IsAsciiDigit(c)));
        Assert.DoesNotContain('0', s);
        Assert.DoesNotContain('1', s);

        var t = PasswordGenerator.Generate(new PasswordOptions(64, Symbols: false));
        Assert.DoesNotContain(t, c => "Il1O0|".Contains(c));
    }

    [Fact]
    public void Limita_o_tamanho_e_exige_algum_tipo()
    {
        Assert.Equal(PasswordOptions.MaxLength, PasswordGenerator.Generate(new PasswordOptions(500)).Length);
        Assert.Equal(PasswordOptions.MinLength, PasswordGenerator.Generate(new PasswordOptions(2)).Length);
        Assert.Throws<ArgumentException>(() =>
            PasswordGenerator.Generate(new PasswordOptions(Lower: false, Upper: false, Digits: false, Symbols: false)));
    }

    [Fact]
    public void Senhas_geradas_sao_diferentes()
    {
        var set = Enumerable.Range(0, 20).Select(_ => PasswordGenerator.Generate(new PasswordOptions())).ToHashSet();
        Assert.Equal(20, set.Count);
    }
}
