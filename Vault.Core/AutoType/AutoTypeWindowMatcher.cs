using System.Text.RegularExpressions;

namespace Vault.Core.AutoType;

/// <summary>
/// Casa o título da janela em foco com o padrão de uma associação: texto com <c>*</c> como curinga
/// (ignora maiúsculas) ou, com o prefixo <c>//</c>, uma expressão regular.
/// </summary>
public static class AutoTypeWindowMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    public static bool IsMatch(string pattern, string windowTitle)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrEmpty(windowTitle)) return false;
        try
        {
            return pattern.StartsWith("//", StringComparison.Ordinal)
                ? Regex.IsMatch(windowTitle, pattern[2..], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout)
                : Regex.IsMatch(windowTitle, "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, RegexTimeout);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            // Regex inválida ou lenta numa entrada não pode quebrar a busca nas outras.
            return false;
        }
    }

    /// <summary>Valida o padrão ao salvar (regex mal formada é recusada antes de gravar).</summary>
    public static bool IsValidPattern(string pattern)
    {
        if (!pattern.StartsWith("//", StringComparison.Ordinal)) return true;
        try { _ = new Regex(pattern[2..], RegexOptions.None, RegexTimeout); return true; }
        catch (ArgumentException) { return false; }
    }
}
