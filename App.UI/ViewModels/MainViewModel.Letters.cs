using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Controls;
using Kavra.Services;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Uma casa da tela "letra por letra".</summary>
public sealed record LetterCell(string Glyph, int Position, string KindName, bool IsDigit, bool IsSymbol);

/// <summary>
/// Tela "letra por letra": a senha da entrada selecionada em caracteres grandes, com posição e tipo, para digitar em
/// outro aparelho. A senha só é lida ao abrir e as casas são descartadas ao fechar. A tela fica ligada enquanto aberta.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<LetterCell> LetterCells { get; } = [];

    [ObservableProperty]
    public partial bool IsLettersOpen { get; set; }

    [ObservableProperty]
    public partial string LettersTitle { get; set; } = "";

    public bool ShowLettersPage => !IsExpanded && IsLettersOpen;
    public bool ShowLettersDialog => IsExpanded && IsLettersOpen;
    public bool LettersEmpty => IsLettersOpen && LetterCells.Count == 0;

    partial void OnIsLettersOpenChanged(bool value)
    {
        NotifyNavigation();
        OnPropertyChanged(nameof(LettersEmpty));
        try { PlatformHooks.Current.KeepScreenOn?.Invoke(value); }
        catch { /* manter a tela ligada é conveniência: falhar não pode derrubar a tela */ }
    }

    [RelayCommand]
    private void OpenLetters()
    {
        var entry = SelectedEntry;
        if (entry is null) return;
        var password = _vaults.ReadField(entry, "Password");
        LetterCells.Clear();
        foreach (var g in PasswordGlyphs.Split(password))
        {
            var (glyph, kind) = g.Kind switch
            {
                GlyphKind.Letter => (g.Text, IsUpper(g.Text) ? "maiúscula" : IsLower(g.Text) ? "minúscula" : "letra"),
                GlyphKind.Digit => (g.Text, "número"),
                GlyphKind.Space => ("␣", "espaço"),
                _ => (g.Text, "símbolo"),
            };
            bool colors = SecretText.ColorizeEnabled;
            LetterCells.Add(new LetterCell(glyph, g.Position, kind,
                colors && g.Kind == GlyphKind.Digit, colors && g.Kind is GlyphKind.Symbol or GlyphKind.Space));
        }
        LettersTitle = entry.Title;
        IsLettersOpen = true;
    }

    [RelayCommand]
    private void CloseLetters()
    {
        IsLettersOpen = false;
        LetterCells.Clear();
    }

    private static bool IsUpper(string s) => s.Length > 0 && char.IsUpper(s, 0);
    private static bool IsLower(string s) => s.Length > 0 && char.IsLower(s, 0);
}
