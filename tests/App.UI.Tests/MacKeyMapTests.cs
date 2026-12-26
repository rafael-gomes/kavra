using Kavra.Services.AutoType;
using Vault.Core.AutoType;

namespace App.UI.Tests;

/// <summary>Tabelas do auto-type do macOS (a digitação em si só dá para testar em um Mac).</summary>
public sealed class MacKeyMapTests
{
    [Theory]
    [InlineData('a', 0x00, false)]
    [InlineData('A', 0x00, true)]
    [InlineData('v', 0x09, false)]
    [InlineData('1', 0x12, false)]
    [InlineData('!', 0x12, true)]
    [InlineData('0', 0x1D, false)]
    [InlineData(' ', 0x31, false)]
    [InlineData(';', 0x29, false)]
    [InlineData(':', 0x29, true)]
    [InlineData('~', 0x32, true)]
    public void Caracteres_ANSI_viram_tecla_e_shift(char c, int code, bool shift)
    {
        Assert.True(MacKeyMap.TryGetChar(c, out var k, out var s));
        Assert.Equal((ushort)code, k);
        Assert.Equal(shift, s);
    }

    [Fact]
    public void Caractere_fora_do_teclado_ANSI_nao_tem_tecla()
    {
        Assert.False(MacKeyMap.TryGetChar('ç', out _, out _));
        Assert.False(MacKeyMap.TryGetChar(0x1F600, out _, out _)); // emoji, fora do BMP
    }

    [Fact]
    public void Nenhum_codigo_de_tecla_se_repete_entre_caracteres_diferentes_sem_shift()
    {
        var codes = new HashSet<ushort>();
        for (var c = 32; c < 127; c++)
            if (MacKeyMap.TryGetChar(c, out var k, out var shift) && !shift)
                Assert.True(codes.Add(k), $"código repetido para '{(char)c}'");
    }

    [Fact]
    public void Todas_as_teclas_especiais_tem_codigo_distinto()
    {
        var codes = Enum.GetValues<AutoTypeKey>().Select(k => MacKeyMap.Special(k, out _)).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.Equal(0x30, MacKeyMap.Special(AutoTypeKey.Tab, out _));
        Assert.Equal(0x24, MacKeyMap.Special(AutoTypeKey.Enter, out _));
    }

    [Fact]
    public void Navegacao_leva_Fn_e_Tab_Enter_nao()
    {
        MacKeyMap.Special(AutoTypeKey.Left, out var fnSeta);
        MacKeyMap.Special(AutoTypeKey.Tab, out var fnTab);
        MacKeyMap.Special(AutoTypeKey.Enter, out var fnEnter);
        Assert.True(fnSeta);
        Assert.False(fnTab);
        Assert.False(fnEnter);
    }

    [Fact]
    public void Modificadores_viram_flags_do_CoreGraphics()
    {
        Assert.Equal(0UL, MacKeyMap.Flags(AutoTypeModifiers.None));
        Assert.Equal(MacKeyMap.FlagControl, MacKeyMap.Flags(AutoTypeModifiers.Ctrl));
        Assert.Equal(MacKeyMap.FlagOption | MacKeyMap.FlagShift, MacKeyMap.Flags(AutoTypeModifiers.Alt | AutoTypeModifiers.Shift));
    }
}
