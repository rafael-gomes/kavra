using System.Reflection;
using KeePassLib.Keys;

namespace Vault.Core.Kdbx;

/// <summary>
/// Keyfile a partir de bytes (ex.: baixado do Dropbox), sem gravar em disco.
/// Usa o próprio interpretador do KeePassLib (XML v1/v2, 32 bytes, 64 hex, ou SHA-256 do conteúdo),
/// que é privado: <c>KcpKeyFile.LoadKeyFile(byte[])</c>. O teste <c>KeyFile_por_bytes_equivale_ao_por_caminho</c>
/// garante que o resultado é idêntico ao de <see cref="KcpKeyFile"/>; se uma versão nova da biblioteca
/// mudar isso, o teste falha.
/// </summary>
internal static class KeyFileLoader
{
    private static readonly Func<byte[], byte[]> LoadKeyFile =
        (Func<byte[], byte[]>)Delegate.CreateDelegate(typeof(Func<byte[], byte[]>),
            typeof(KcpKeyFile).GetMethod("LoadKeyFile", BindingFlags.NonPublic | BindingFlags.Static, [typeof(byte[])])
            ?? throw new MissingMethodException("KcpKeyFile.LoadKeyFile(byte[]) não existe nesta versão do KeePassLib."));

    public static IUserKey FromBytes(byte[] data)
    {
        if (LooksLikeKdbx(data))
            throw new InvalidDataException("O arquivo escolhido como keyfile é um banco .kdbx, não um keyfile.");
        var key = LoadKeyFile(data);
        // KcpCustomKey sem hash adicional = mesmos bytes que o KcpKeyFile entrega à CompositeKey.
        return new KcpCustomKey("KeyFile", key, bPerformHash: false);
    }

    // Assinaturas do formato KeePass (KDB 1.x e KDBX 2.x/3.x/4.x); as constantes do KeePassLib são internas.
    private static bool LooksLikeKdbx(byte[] d) =>
        d.Length >= 8 && BitConverter.ToUInt32(d, 0) == 0x9AA2D903u &&
        BitConverter.ToUInt32(d, 4) is 0xB54BFB65u or 0xB54BFB66u or 0xB54BFB67u;
}
