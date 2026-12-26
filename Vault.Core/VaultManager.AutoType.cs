using KeePassLib;
using KeePassLib.Collections;
using Vault.Core.AutoType;

namespace Vault.Core;

/// <summary>Uma associação "janela → sequência" (como no KeePass). Sequência vazia = a padrão da entrada.</summary>
public sealed record AutoTypeWindowRule(string Window, string Sequence);

/// <summary>
/// Configuração de auto-type de uma entrada. <see cref="Sequence"/> vazia = herda a do grupo (ou o padrão
/// <see cref="AutoTypeSequence.DefaultSequence"/>).
/// </summary>
public sealed record AutoTypeSettings(bool Enabled, string Sequence, IReadOnlyList<AutoTypeWindowRule> Associations)
{
    public static AutoTypeSettings Default { get; } = new(true, "", []);
}

public sealed partial class VaultManager
{
    public AutoTypeSettings GetAutoType(EntryRef entry)
    {
        var (_, pe) = Resolve(entry);
        return new AutoTypeSettings(pe.AutoType.Enabled, pe.AutoType.DefaultSequence ?? "",
            pe.AutoType.Associations.Select(a => new AutoTypeWindowRule(a.WindowName, a.Sequence)).ToList());
    }

    /// <summary>Sequência efetiva (a da entrada, a do grupo ou a padrão), para mostrar como dica no formulário.</summary>
    public string GetEffectiveAutoTypeSequence(EntryRef entry)
    {
        var (_, pe) = Resolve(entry);
        return EffectiveSequence(pe);
    }

    public void SetAutoType(EntryRef entry, AutoTypeSettings settings)
    {
        var (vault, pe) = Resolve(entry);
        ValidateAutoType(settings);
        if (!AutoTypeDiffers(pe, settings)) return;
        pe.CreateBackup(vault.Database);
        WriteAutoType(pe, settings);
        pe.Touch(true, false);
        vault.Database.Modified = true;
    }

    private static string EffectiveSequence(PwEntry pe)
    {
        var s = pe.GetAutoTypeSequence();
        return string.IsNullOrWhiteSpace(s) ? AutoTypeSequence.DefaultSequence : s;
    }

    /// <summary>Confere (sem digitar) as sequências e os padrões de janela. Lança <see cref="AutoTypeSequenceException"/> ou <see cref="ArgumentException"/>.</summary>
    private static void ValidateAutoType(AutoTypeSettings settings)
    {
        // Só a sintaxe e os nomes conhecidos; se o campo S:Nome existe de fato só se sabe na hora de digitar.
        static string? Any(string n) =>
            n is "USERNAME" or "PASSWORD" or "TITLE" or "URL" or "NOTES" or "TOTP" || n.StartsWith("S:", StringComparison.Ordinal)
                ? "x" : null;
        if (settings.Sequence.Length > 0) AutoTypeSequence.Parse(settings.Sequence, Any);
        foreach (var a in settings.Associations)
        {
            if (string.IsNullOrWhiteSpace(a.Window))
                throw new ArgumentException("Toda associação de auto-type precisa de um título de janela.");
            if (!AutoTypeWindowMatcher.IsValidPattern(a.Window))
                throw new ArgumentException($"A expressão regular de “{a.Window}” é inválida.");
            if (a.Sequence.Length > 0) AutoTypeSequence.Parse(a.Sequence, Any);
        }
    }

    private static bool AutoTypeDiffers(PwEntry pe, AutoTypeSettings s)
    {
        if (pe.AutoType.Enabled != s.Enabled || (pe.AutoType.DefaultSequence ?? "") != s.Sequence) return true;
        var current = pe.AutoType.Associations.Select(a => (a.WindowName, a.Sequence));
        return !current.SequenceEqual(s.Associations.Select(a => (a.Window, a.Sequence)));
    }

    private static void WriteAutoType(PwEntry pe, AutoTypeSettings s)
    {
        pe.AutoType.Clear();
        pe.AutoType.Enabled = s.Enabled;
        pe.AutoType.DefaultSequence = s.Sequence;
        foreach (var a in s.Associations)
            pe.AutoType.Add(new AutoTypeAssociation(a.Window, a.Sequence));
    }

    /// <summary>
    /// Entradas que combinam com o título da janela em foco: pela associação ("janela → sequência") ou, sem
    /// associação, porque o título da entrada (ou o endereço do site) aparece no título da janela.
    /// Só entram entradas com auto-type ligado.
    /// </summary>
    public IReadOnlyList<EntryRef> FindByWindow(string windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle)) return [];
        return AllEntries()
            .Where(x => x.Entry.GetAutoTypeEnabled() && MatchSequence(x.Entry, windowTitle) is not null)
            .Select(x => ToRef(x.Vault, x.Entry))
            .ToList();
    }

    /// <summary>Sequência a usar para esta janela, ou null se a entrada não combina com ela.</summary>
    private static string? MatchSequence(PwEntry pe, string windowTitle)
    {
        foreach (var a in pe.AutoType.Associations)
            if (AutoTypeWindowMatcher.IsMatch(a.WindowName, windowTitle))
                return string.IsNullOrWhiteSpace(a.Sequence) ? EffectiveSequence(pe) : a.Sequence;

        var title = pe.Strings.ReadSafe(PwDefs.TitleField).Trim();
        if (title.Length > 0 && windowTitle.Contains(title, StringComparison.OrdinalIgnoreCase)) return EffectiveSequence(pe);
        if (ParseAddress(pe.Strings.ReadSafe(PwDefs.UrlField)) is { IsApp: false } addr &&
            windowTitle.Contains(addr.Host, StringComparison.OrdinalIgnoreCase)) return EffectiveSequence(pe);
        return null;
    }

    /// <summary>
    /// Prepara a digitação: escolhe a sequência (pela janela, se informada), valida e resolve os campos.
    /// Se algo estiver errado lança <see cref="AutoTypeSequenceException"/> e NADA foi digitado.
    /// </summary>
    public IReadOnlyList<AutoTypeStep> BuildAutoType(EntryRef entry, string? windowTitle, DateTimeOffset now)
    {
        var (_, pe) = Resolve(entry);
        if (!pe.GetAutoTypeEnabled())
            throw new AutoTypeSequenceException("O auto-type está desligado nesta entrada.");
        var sequence = (windowTitle is { Length: > 0 } ? MatchSequence(pe, windowTitle) : null) ?? EffectiveSequence(pe);

        return AutoTypeSequence.Parse(sequence, name => name switch
        {
            "USERNAME" => pe.Strings.ReadSafe(PwDefs.UserNameField),
            "PASSWORD" => pe.Strings.ReadSafe(PwDefs.PasswordField),
            "TITLE" => pe.Strings.ReadSafe(PwDefs.TitleField),
            "URL" => pe.Strings.ReadSafe(PwDefs.UrlField),
            "NOTES" => pe.Strings.ReadSafe(PwDefs.NotesField),
            "TOTP" => GetTotpSource(pe) is null
                ? throw new AutoTypeSequenceException("Esta entrada não tem TOTP configurado.")
                : GetTotp(entry, now).Code,
            _ when name.StartsWith("S:", StringComparison.Ordinal) =>
                pe.Strings.Get(name[2..]) is { } v ? v.ReadString() : null,
            _ => null,
        });
    }
}
