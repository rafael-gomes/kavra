using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;

namespace Vault.Core.Kdbx;

/// <summary>
/// Ponte fina entre bytes e PwDatabase. Leitura, escrita, cifras e KDF são todas do KeePassLib.
/// Segue o mesmo padrão do Keepass2Android (PwDatabase.New + KdbxFile.Load a partir de stream),
/// porque o PwDatabase.Open do KeePassLib só abre a partir de IOConnectionInfo/arquivo.
/// </summary>
internal static class KdbxSerializer
{
    public static PwDatabase Load(byte[] content, CompositeKey key, string displayName)
    {
        var db = new PwDatabase();
        db.New(new IOConnectionInfo(), key);
        db.Name = displayName;
        try
        {
            using var ms = new MemoryStream(content, writable: false);
            new KdbxFile(db).Load(ms, KdbxFormat.Default, null);
            db.Modified = false;
            return db;
        }
        catch
        {
            db.Close();
            throw;
        }
    }

    public static byte[] Save(PwDatabase db)
    {
        using var ms = new MemoryStream();
        new KdbxFile(db).Save(ms, null, KdbxFormat.Default, null);
        return ms.ToArray();
    }

    /// <summary>
    /// Cria um banco vazio em KDBX 4 com Argon2id (parâmetros padrão do KeePassLib).
    /// </summary>
    public static PwDatabase CreateNew(CompositeKey key, string name)
    {
        var db = new PwDatabase();
        db.New(new IOConnectionInfo(), key);
        db.Name = name;
        db.RootGroup.Name = name;
        db.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
        return db;
    }
}
