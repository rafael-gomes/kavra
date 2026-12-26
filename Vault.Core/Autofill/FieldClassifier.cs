namespace Vault.Core.Autofill;

public enum FieldKind { Other, Username, Password }

/// <summary>
/// O que se sabe de um campo de formulário (Android: ViewNode do AssistStructure).
/// Sem tipos do Android, para poder testar.
/// </summary>
public sealed record FormField(
    object Id,
    IReadOnlyList<string> AutofillHints,
    int InputType,
    string? HtmlInputType,
    IReadOnlyDictionary<string, string>? HtmlAttributes,
    string? IdEntry,
    string? Hint,
    bool IsFocused = false);

/// <summary>Resultado: os campos a preencher (null quando não existe).</summary>
public sealed record ParsedForm(FormField? Username, FormField? Password)
{
    public bool IsLoginForm => Password is not null || Username is not null;
}

/// <summary>
/// Identifica campos de usuário e senha num formulário, na ordem de confiança:
/// 1. dicas explícitas de autofill (Android/HTML autocomplete); 2. tipo do campo (inputType/type=password);
/// 3. nomes e textos de ajuda (português e inglês).
/// </summary>
public static class FieldClassifier
{
    // android.text.InputType
    private const int ClassMask = 0x0000000f, VariationMask = 0x00000ff0;
    private const int ClassText = 0x1, ClassNumber = 0x2;
    private const int TextPassword = 0x80, TextVisiblePassword = 0x90, TextWebPassword = 0xe0;
    private const int TextEmail = 0x20, TextWebEmail = 0xd0;
    private const int NumberPassword = 0x10;

    private static readonly string[] PasswordWords = ["password", "passwd", "pass", "pwd", "senha", "pin"];
    private static readonly string[] UsernameWords =
        ["username", "user", "login", "email", "e-mail", "mail", "usuario", "usuário", "cpf", "account", "conta", "identifier"];
    private static readonly string[] NotLoginWords =
        ["search", "busca", "pesquisa", "captcha", "otp", "token", "code", "codigo", "código", "confirm", "confirma"];

    public static FieldKind Classify(FormField f)
    {
        // 1. Dicas explícitas.
        foreach (var raw in f.AutofillHints)
        {
            var h = raw.ToLowerInvariant();
            if (h.Contains("password")) return FieldKind.Password;
            if (h is "username" or "emailaddress" or "email" or "newusername" || h.Contains("username"))
                return FieldKind.Username;
        }
        var autocomplete = Attr(f, "autocomplete")?.ToLowerInvariant();
        if (autocomplete is not null)
        {
            if (autocomplete.Contains("password")) return FieldKind.Password;
            if (autocomplete.Contains("username") || autocomplete.Contains("email")) return FieldKind.Username;
            if (autocomplete.Contains("one-time-code")) return FieldKind.Other;
        }

        // 2. Tipo do campo.
        var html = f.HtmlInputType?.ToLowerInvariant();
        if (html == "password") return FieldKind.Password;
        if (html == "email") return FieldKind.Username;
        if (html is "hidden" or "submit" or "button" or "checkbox" or "radio" or "search") return FieldKind.Other;

        var cls = f.InputType & ClassMask;
        var variation = f.InputType & VariationMask;
        if (cls == ClassText && variation is TextPassword or TextVisiblePassword or TextWebPassword)
            return FieldKind.Password;
        if (cls == ClassNumber && variation == NumberPassword) return FieldKind.Password;
        if (cls == ClassText && variation is TextEmail or TextWebEmail) return FieldKind.Username;

        // 3. Nomes/textos (id do recurso, name/id do HTML, texto de ajuda).
        var words = string.Join(' ', new[] { f.IdEntry, Attr(f, "name"), Attr(f, "id"), f.Hint, Attr(f, "placeholder") }
            .Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
        if (words.Length == 0) return FieldKind.Other;
        if (NotLoginWords.Any(words.Contains)) return FieldKind.Other;
        if (PasswordWords.Any(w => ContainsWord(words, w))) return FieldKind.Password;
        if (UsernameWords.Any(words.Contains)) return FieldKind.Username;
        return FieldKind.Other;
    }

    /// <summary>
    /// Escolhe usuário e senha em campos na ordem em que aparecem na tela.
    /// Usuário: o campo de usuário mais próximo antes da primeira senha; sem rótulo claro, o campo de texto
    /// imediatamente anterior à senha.
    /// </summary>
    public static ParsedForm Parse(IReadOnlyList<FormField> fieldsInOrder)
    {
        var kinds = fieldsInOrder.Select(f => (Field: f, Kind: Classify(f))).ToList();
        var pwIndex = kinds.FindIndex(k => k.Kind == FieldKind.Password);
        var password = pwIndex >= 0 ? kinds[pwIndex].Field : null;

        FormField? username = null;
        if (pwIndex > 0)
        {
            username = kinds.Take(pwIndex).LastOrDefault(k => k.Kind == FieldKind.Username).Field
                       ?? kinds.Take(pwIndex).LastOrDefault(k => IsTextLike(k.Field) && k.Kind == FieldKind.Other).Field;
        }
        else
        {
            // Telas de "só usuário" (login em duas etapas: Google, Microsoft...).
            username = kinds.FirstOrDefault(k => k.Kind == FieldKind.Username).Field;
        }
        return new ParsedForm(username, password);
    }

    private static bool IsTextLike(FormField f) =>
        (f.InputType & ClassMask) == ClassText || f.HtmlInputType is "text" or "tel";

    private static string? Attr(FormField f, string name) =>
        f.HtmlAttributes is not null && f.HtmlAttributes.TryGetValue(name, out var v) ? v : null;

    // "pass" não deve casar com "passport"/"compass"; aceita "pass", "password", "pass_field", "senha1"...
    private static bool ContainsWord(string text, string word)
    {
        var i = text.IndexOf(word, StringComparison.Ordinal);
        while (i >= 0)
        {
            var before = i == 0 || !char.IsLetter(text[i - 1]);
            var end = i + word.Length;
            var after = end >= text.Length || !char.IsLetter(text[end]) || text.AsSpan(end).StartsWith("word");
            if (before && after) return true;
            i = text.IndexOf(word, i + 1, StringComparison.Ordinal);
        }
        return false;
    }
}
