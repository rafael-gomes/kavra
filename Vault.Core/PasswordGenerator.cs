using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;

namespace Vault.Core;

/// <summary>Opções do gerador de senhas.</summary>
public sealed record PasswordOptions(
    int Length = 20, bool Lower = true, bool Upper = true, bool Digits = true, bool Symbols = true,
    bool ExcludeSimilar = true)
{
    public const int MinLength = 8, MaxLength = 64;
    public bool HasAnySet => Lower || Upper || Digits || Symbols;
}

/// <summary>
/// Gera senhas aleatórias com o <see cref="PwGenerator"/> do KeePassLib (a aleatoriedade vem dele;
/// aqui só se escolhem os conjuntos de caracteres).
/// </summary>
public static class PasswordGenerator
{
    public static string Generate(PasswordOptions options)
    {
        if (!options.HasAnySet) throw new ArgumentException("Escolha ao menos um tipo de caractere.", nameof(options));
        int length = Math.Clamp(options.Length, PasswordOptions.MinLength, PasswordOptions.MaxLength);

        var profile = new PwProfile
        {
            GeneratorType = PasswordGeneratorType.CharSet,
            Length = (uint)length,
            CharSet = new PwCharSet(),
            ExcludeLookAlike = options.ExcludeSimilar,
        };
        if (options.Lower) profile.CharSet.Add(PwCharSet.LowerCase);
        if (options.Upper) profile.CharSet.Add(PwCharSet.UpperCase);
        if (options.Digits) profile.CharSet.Add(PwCharSet.Digits);
        if (options.Symbols) profile.CharSet.Add("!@#$%&*?-_+=.,;:");

        // O modo "conjunto de caracteres" não garante um de cada tipo; sites costumam exigir.
        // Com 8+ caracteres, repetir poucas vezes basta.
        for (int attempt = 0; attempt < 200; attempt++)
        {
            var result = PwGenerator.Generate(out ProtectedString password, profile, null, null);
            if (result != PwgError.Success)
                throw new InvalidOperationException($"Falha ao gerar a senha ({result}).");
            var text = password.ReadString();
            if (ContainsEverySelectedKind(text, options)) return text;
        }
        throw new InvalidOperationException("Não foi possível gerar uma senha com essas opções.");
    }

    private static bool ContainsEverySelectedKind(string s, PasswordOptions o) =>
        (!o.Lower || s.Any(char.IsAsciiLetterLower)) && (!o.Upper || s.Any(char.IsAsciiLetterUpper)) &&
        (!o.Digits || s.Any(char.IsAsciiDigit)) && (!o.Symbols || s.Any(c => !char.IsAsciiLetterOrDigit(c)));
}
