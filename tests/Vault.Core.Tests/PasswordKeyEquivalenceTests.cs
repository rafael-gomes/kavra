using System.Text;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;

namespace Vault.Core.Tests;

/// <summary>O app guarda a senha em UTF-8 (bytes); o KeePass original usa string. A chave tem de ser idêntica.</summary>
public sealed class PasswordKeyEquivalenceTests
{
    [Theory]
    [InlineData("senha")]
    [InlineData("Abc123!@#$%¨&*()_+-=[]{};':\",.<>/?\\|`~")]
    [InlineData("Sénha çãõ ÀÉÍ 123")]
    [InlineData("café decomposto")]
    [InlineData("日本語😀")]
    public void Chave_por_bytes_UTF8_igual_a_chave_por_string(string senha)
    {
        var kdf = new AesKdf().GetDefaultParameters();
        kdf.SetUInt64(AesKdf.ParamRounds, 10);
        kdf.SetByteArray(AesKdf.ParamSeed, new byte[32]);

        var porString = new CompositeKey();
        porString.AddUserKey(new KcpPassword(senha));
        var porBytes = new CompositeKey();
        porBytes.AddUserKey(new KcpPassword(Encoding.UTF8.GetBytes(senha)));

        Assert.Equal(porString.GenerateKey32(kdf).ReadData(), porBytes.GenerateKey32(kdf).ReadData());
    }
}
