using System.Globalization;
using System.Text;

namespace Vault.Core;

/// <summary>Tipo de caractere de uma senha, para exibir cada classe com uma cor (e na tela "letra por letra").</summary>
public enum GlyphKind { Letter, Digit, Symbol, Space }

/// <summary>Trecho contínuo de caracteres do mesmo tipo.</summary>
public readonly record struct GlyphRun(GlyphKind Kind, string Text);

/// <summary>Um caractere (um "rune" Unicode, então emoji e acentos combinados não são partidos ao meio).</summary>
public readonly record struct Glyph(GlyphKind Kind, string Text, int Position);

/// <summary>
/// Classifica os caracteres de uma senha. Só leitura e exibição: nada é guardado aqui.
/// </summary>
public static class PasswordGlyphs
{
    public static GlyphKind Classify(Rune r) =>
        Rune.IsLetter(r) ? GlyphKind.Letter
        : Rune.IsDigit(r) ? GlyphKind.Digit
        : Rune.IsWhiteSpace(r) ? GlyphKind.Space
        : GlyphKind.Symbol;

    /// <summary>Caracteres um a um, com posição a partir de 1 (contando elementos de texto, não bytes).</summary>
    public static IReadOnlyList<Glyph> Split(string? text)
    {
        var list = new List<Glyph>();
        if (string.IsNullOrEmpty(text)) return list;
        var e = StringInfo.GetTextElementEnumerator(text);
        int pos = 0;
        while (e.MoveNext())
        {
            var element = (string)e.Current;
            var kind = Classify(Rune.GetRuneAt(element, 0));
            list.Add(new Glyph(kind, element, ++pos));
        }
        return list;
    }

    /// <summary>Junta caracteres vizinhos do mesmo tipo (menos trechos = menos elementos na tela).</summary>
    public static IReadOnlyList<GlyphRun> Runs(string? text)
    {
        var runs = new List<GlyphRun>();
        var sb = new StringBuilder();
        GlyphKind? current = null;
        foreach (var g in Split(text))
        {
            if (current is not null && g.Kind != current)
            {
                runs.Add(new GlyphRun(current.Value, sb.ToString()));
                sb.Clear();
            }
            current = g.Kind;
            sb.Append(g.Text);
        }
        if (current is not null) runs.Add(new GlyphRun(current.Value, sb.ToString()));
        return runs;
    }
}
