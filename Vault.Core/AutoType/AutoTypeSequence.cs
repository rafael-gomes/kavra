using System.Globalization;
using System.Text;

namespace Vault.Core.AutoType;

/// <summary>Teclas especiais que a sequência pode pressionar (as letras e símbolos vão como texto).</summary>
public enum AutoTypeKey
{
    Tab, Enter, Backspace, Delete, Insert, Escape,
    Up, Down, Left, Right, Home, End, PageUp, PageDown,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
}

[Flags]
public enum AutoTypeModifiers { None = 0, Ctrl = 1, Alt = 2, Shift = 4 }

/// <summary>Um passo da digitação já resolvido (placeholders substituídos).</summary>
public abstract record AutoTypeStep;

/// <summary>Digita este texto, caractere por caractere (inclusive Unicode).</summary>
public sealed record TypeText(string Text) : AutoTypeStep
{
    // Texto pode ser senha: nunca aparece em ToString/log.
    public override string ToString() => $"TypeText({Text.Length} caracteres)";
}

/// <summary>Pressiona uma tecla especial, com modificadores.</summary>
public sealed record PressKey(AutoTypeKey Key, AutoTypeModifiers Modifiers = AutoTypeModifiers.None) : AutoTypeStep;

/// <summary>Pressiona uma tecla de caractere com modificadores (ex.: <c>^a</c> = Ctrl+A).</summary>
public sealed record PressChar(char Character, AutoTypeModifiers Modifiers) : AutoTypeStep;

/// <summary>Espera, em milissegundos.</summary>
public sealed record Pause(int Milliseconds) : AutoTypeStep;

/// <summary>Muda a pausa entre uma tecla e outra (<c>{DELAY=n}</c>).</summary>
public sealed record SetKeyDelay(int Milliseconds) : AutoTypeStep;

/// <summary>Sequência inválida (placeholder desconhecido, chave sem fechar...). A mensagem pode ser mostrada ao usuário.</summary>
public sealed class AutoTypeSequenceException(string message) : FormatException(message);

/// <summary>
/// Interpretador das sequências do KeePass: <c>{USERNAME}{TAB}{PASSWORD}{ENTER}</c>.
/// Aceita <c>{TITLE} {USERNAME} {URL} {PASSWORD} {NOTES} {TOTP} {S:Campo}</c>, teclas (<c>{TAB}</c>, <c>{ENTER 2}</c>,
/// <c>{F5}</c>...), <c>{DELAY n}</c> (pausa), <c>{DELAY=n}</c> (pausa entre teclas), <c>{CLEARFIELD}</c>,
/// os modificadores <c>^</c> (Ctrl), <c>%</c> (Alt) e <c>+</c> (Shift) e os literais <c>{{}</c>, <c>{}}</c>, <c>{+}</c>, <c>{^}</c>,
/// <c>{%}</c>, <c>{~}</c>, <c>{(}</c>, <c>{)}</c>. <c>~</c> sozinho é Enter.
/// Tudo é validado antes de devolver: sequência inválida lança <see cref="AutoTypeSequenceException"/> sem digitar nada.
/// </summary>
public static class AutoTypeSequence
{
    public const string DefaultSequence = "{USERNAME}{TAB}{PASSWORD}{ENTER}";

    public const int MaxDelayMilliseconds = 10_000;
    public const int MaxRepeat = 100;

    private static readonly Dictionary<string, AutoTypeKey> Keys = BuildKeyNames();

    private static Dictionary<string, AutoTypeKey> BuildKeyNames()
    {
        var d = new Dictionary<string, AutoTypeKey>(StringComparer.OrdinalIgnoreCase)
        {
            ["TAB"] = AutoTypeKey.Tab, ["ENTER"] = AutoTypeKey.Enter, ["BACKSPACE"] = AutoTypeKey.Backspace,
            ["BS"] = AutoTypeKey.Backspace, ["BKSP"] = AutoTypeKey.Backspace, ["DELETE"] = AutoTypeKey.Delete,
            ["DEL"] = AutoTypeKey.Delete, ["INSERT"] = AutoTypeKey.Insert, ["INS"] = AutoTypeKey.Insert,
            ["ESC"] = AutoTypeKey.Escape, ["ESCAPE"] = AutoTypeKey.Escape,
            ["UP"] = AutoTypeKey.Up, ["DOWN"] = AutoTypeKey.Down, ["LEFT"] = AutoTypeKey.Left, ["RIGHT"] = AutoTypeKey.Right,
            ["HOME"] = AutoTypeKey.Home, ["END"] = AutoTypeKey.End, ["PGUP"] = AutoTypeKey.PageUp, ["PGDN"] = AutoTypeKey.PageDown,
        };
        for (int i = 1; i <= 12; i++) d[$"F{i}"] = Enum.Parse<AutoTypeKey>($"F{i}");
        return d;
    }

    /// <summary>
    /// Resolve a sequência em passos. <paramref name="resolve"/> recebe o nome do campo (<c>USERNAME</c>, <c>PASSWORD</c>,
    /// <c>TITLE</c>, <c>URL</c>, <c>NOTES</c>, <c>TOTP</c> ou <c>S:Nome</c>) e devolve o valor; null = campo inexistente (erro).
    /// </summary>
    public static IReadOnlyList<AutoTypeStep> Parse(string template, Func<string, string?> resolve)
    {
        var steps = new List<AutoTypeStep>();
        var text = new StringBuilder();
        var mods = AutoTypeModifiers.None;
        int i = 0;

        void FlushText()
        {
            if (text.Length > 0) { AddText(steps, text.ToString()); text.Clear(); }
        }

        // Um caractere "comum" (ou o resultado de um placeholder) respeitando modificadores pendentes.
        void Literal(char c)
        {
            if (mods != AutoTypeModifiers.None) { FlushText(); steps.Add(new PressChar(c, mods)); mods = AutoTypeModifiers.None; }
            else text.Append(c);
        }

        while (i < template.Length)
        {
            char c = template[i];
            switch (c)
            {
                case '^': mods |= AutoTypeModifiers.Ctrl; i++; break;
                case '%': mods |= AutoTypeModifiers.Alt; i++; break;
                case '+': mods |= AutoTypeModifiers.Shift; i++; break;
                case '~':
                    FlushText(); steps.Add(new PressKey(AutoTypeKey.Enter, mods)); mods = AutoTypeModifiers.None; i++;
                    break;
                case '(' when mods != AutoTypeModifiers.None:
                    // Grupos "^(ab)" não são suportados: o modificador vale só para a próxima tecla.
                    throw new AutoTypeSequenceException(
                        "Grupos com parênteses após ^, % ou + não são suportados; use o modificador antes de cada tecla.");
                case '{':
                {
                    int end = template.IndexOf('}', i + 1);
                    // "{}}" é o literal "}" (o fecha-chave logo após a abertura faz parte do nome).
                    if (end == i + 1 && end + 1 < template.Length && template[end + 1] == '}') end++;
                    if (end < 0) throw new AutoTypeSequenceException("Falta fechar uma “{” na sequência.");
                    var body = template.Substring(i + 1, end - i - 1);
                    i = end + 1;
                    HandleBrace(body);
                    break;
                }
                case '\r' or '\n':
                    FlushText(); steps.Add(new PressKey(AutoTypeKey.Enter, mods)); mods = AutoTypeModifiers.None; i++;
                    if (c == '\r' && i < template.Length && template[i] == '\n') i++;
                    break;
                default:
                    Literal(c); i++;
                    break;
            }
        }
        if (mods != AutoTypeModifiers.None)
            throw new AutoTypeSequenceException("A sequência termina com um modificador (^, % ou +) sem tecla depois.");
        FlushText();
        return steps;

        void HandleBrace(string body)
        {
            // Literais.
            if (body is "{" or "}" or "+" or "^" or "%" or "~" or "(" or ")") { foreach (var ch in body) Literal(ch); return; }

            var name = body.Trim();
            if (name.Length == 0) throw new AutoTypeSequenceException("Há um {} vazio na sequência.");

            // {DELAY=n}
            if (name.StartsWith("DELAY=", StringComparison.OrdinalIgnoreCase))
            {
                FlushText();
                steps.Add(new SetKeyDelay(ParseMs(name[6..])));
                return;
            }

            // Nome e argumento ("TAB 3", "DELAY 500"). {S:Campo com espaço} não separa por espaço.
            string arg = "";
            string key = name;
            if (!name.StartsWith("S:", StringComparison.OrdinalIgnoreCase))
            {
                int sp = name.IndexOf(' ');
                if (sp > 0) { key = name[..sp]; arg = name[(sp + 1)..].Trim(); }
            }

            if (key.Equals("DELAY", StringComparison.OrdinalIgnoreCase))
            {
                FlushText();
                steps.Add(new Pause(ParseMs(arg)));
                return;
            }

            if (key.Equals("CLEARFIELD", StringComparison.OrdinalIgnoreCase))
            {
                FlushText();
                steps.Add(new PressChar('a', AutoTypeModifiers.Ctrl));
                steps.Add(new PressKey(AutoTypeKey.Backspace));
                return;
            }

            if (Keys.TryGetValue(key, out var special))
            {
                int times = arg.Length == 0 ? 1 : ParseRepeat(arg, key);
                FlushText();
                for (int n = 0; n < times; n++) steps.Add(new PressKey(special, mods));
                mods = AutoTypeModifiers.None;
                return;
            }

            if (key.Equals("SPACE", StringComparison.OrdinalIgnoreCase))
            {
                int times = arg.Length == 0 ? 1 : ParseRepeat(arg, key);
                for (int n = 0; n < times; n++) Literal(' ');
                return;
            }

            // Placeholders de campo.
            var value = resolve(name.StartsWith("S:", StringComparison.OrdinalIgnoreCase) ? "S:" + name[2..] : name.ToUpperInvariant());
            if (value is null) throw new AutoTypeSequenceException(UnknownMessage(name));
            if (mods != AutoTypeModifiers.None)
                throw new AutoTypeSequenceException("Modificadores (^, % ou +) não valem para {" + name + "}; use-os com uma tecla.");
            // O valor vai como texto: \n vira Enter e \t vira Tab (como o KeePass).
            text.Append(value);
        }
    }

    private static string UnknownMessage(string name) =>
        name.StartsWith("S:", StringComparison.OrdinalIgnoreCase)
            ? $"Esta entrada não tem o campo “{name[2..]}” usado em {{{name}}}."
            : $"Comando desconhecido na sequência: {{{name}}}.";

    private static int ParseMs(string s)
    {
        if (!int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) || ms > MaxDelayMilliseconds)
            throw new AutoTypeSequenceException($"Pausa inválida: use um número de 0 a {MaxDelayMilliseconds} milissegundos.");
        return ms;
    }

    private static int ParseRepeat(string s, string key)
    {
        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > MaxRepeat)
            throw new AutoTypeSequenceException($"Repetição inválida em {{{key} {s}}}: use um número de 1 a {MaxRepeat}.");
        return n;
    }

    /// <summary>Quebra o texto em partes: quebras de linha viram Enter e tabs viram Tab.</summary>
    private static void AddText(List<AutoTypeStep> steps, string text)
    {
        var sb = new StringBuilder();
        void Flush() { if (sb.Length > 0) { steps.Add(new TypeText(sb.ToString())); sb.Clear(); } }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '\r': Flush(); steps.Add(new PressKey(AutoTypeKey.Enter)); if (i + 1 < text.Length && text[i + 1] == '\n') i++; break;
                case '\n': Flush(); steps.Add(new PressKey(AutoTypeKey.Enter)); break;
                case '\t': Flush(); steps.Add(new PressKey(AutoTypeKey.Tab)); break;
                default: sb.Append(c); break;
            }
        }
        Flush();
    }
}
