namespace Vault.Core;

/// <summary>
/// Pasta de dados do app (configurações, recentes, cache offline, token do auto-type): <c>~/.config/Kavra</c> no Linux,
/// <c>%APPDATA%\Kavra</c> no Windows. O app se chamava MeuKeepass; na primeira vez que a pasta é pedida, a antiga é
/// movida para a nova se a nova ainda não existir, para ninguém perder preferências, bancos recentes e cache offline.
/// </summary>
public static class AppPaths
{
    public const string AppFolderName = "Kavra";
    public const string LegacyFolderName = "MeuKeepass";

    private static readonly Lazy<string> Data = new(() =>
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(root, AppFolderName);
        MigrateLegacy(Path.Combine(root, LegacyFolderName), dir);
        return dir;
    });

    public static string DataDirectory => Data.Value;

    /// <summary>Move <paramref name="legacy"/> para <paramref name="target"/> se só a antiga existir. Nunca sobrescreve.</summary>
    internal static bool MigrateLegacy(string legacy, string target)
    {
        try
        {
            if (!Directory.Exists(legacy) || Directory.Exists(target)) return false;
            Directory.Move(legacy, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem conseguir mover, o app começa com a pasta nova vazia; a antiga continua intacta.
            return false;
        }
    }
}
