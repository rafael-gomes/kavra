using System.Text;
using KeePassLib.Keys;

namespace Vault.Core;

/// <summary>
/// Credenciais de um banco: senha e/ou keyfile (YubiKey no futuro).
/// A senha é guardada em UTF-8 num array que é zerado no Dispose.
/// Nunca registre o conteúdo deste objeto em log.
/// </summary>
public sealed class VaultCredentials : IDisposable
{
    private byte[]? _passwordUtf8;
    private byte[]? _keyFileData;

    public string? KeyFilePath { get; }

    /// <summary>Senha e/ou keyfile local (caminho).</summary>
    public VaultCredentials(ReadOnlySpan<char> password, string? keyFilePath = null)
        : this(password, keyFilePath, keyFileData: null)
    {
    }

    /// <summary>Senha e/ou keyfile já carregado em memória (ex.: do Dropbox ou do seletor do Android).</summary>
    public static VaultCredentials WithKeyFileData(ReadOnlySpan<char> password, byte[] keyFileData) =>
        new(password, keyFilePath: null, keyFileData: (byte[])keyFileData.Clone());

    private VaultCredentials(ReadOnlySpan<char> password, string? keyFilePath, byte[]? keyFileData)
    {
        if (password.IsEmpty && keyFilePath is null && keyFileData is null)
            throw new ArgumentException("Informe uma senha, um keyfile ou ambos.");

        if (!password.IsEmpty)
        {
            _passwordUtf8 = new byte[Encoding.UTF8.GetByteCount(password)];
            Encoding.UTF8.GetBytes(password, _passwordUtf8);
        }
        KeyFilePath = keyFilePath;
        _keyFileData = keyFileData;
    }

    public static VaultCredentials KeyFileOnly(string keyFilePath) => new(ReadOnlySpan<char>.Empty, keyFilePath);

    /// <summary>Monta a CompositeKey do KeePassLib. Toda a derivação de chave fica com a biblioteca.</summary>
    internal CompositeKey ToCompositeKey()
    {
        var key = new CompositeKey();
        if (_passwordUtf8 is not null)
            key.AddUserKey(new KcpPassword(_passwordUtf8)); // KcpPassword copia e protege os bytes
        if (KeyFilePath is not null)
            key.AddUserKey(new KcpKeyFile(KeyFilePath));
        else if (_keyFileData is not null)
            key.AddUserKey(Kdbx.KeyFileLoader.FromBytes(_keyFileData));
        return key;
    }

    public void Dispose()
    {
        if (_passwordUtf8 is not null)
        {
            Array.Clear(_passwordUtf8);
            _passwordUtf8 = null;
        }
        if (_keyFileData is not null)
        {
            Array.Clear(_keyFileData);
            _keyFileData = null;
        }
    }

    public override string ToString() => "VaultCredentials(***)";
}
