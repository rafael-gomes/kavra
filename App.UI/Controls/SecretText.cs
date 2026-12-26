using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Vault.Core;

namespace Kavra.Controls;

/// <summary>
/// Texto de senha/código na fonte de senhas (Atkinson Hyperlegible Mono), com números e símbolos coloridos quando
/// <see cref="Colorize"/> está ligado (use só com o valor revelado: a máscara "•••" não deve ser colorida).
/// Cores: recursos <c>MkPwDigit</c> e <c>MkPwSymbol</c> (claro/escuro). A opção global vem das configurações.
/// </summary>
public class SecretText : SelectableTextBlock
{
    public static readonly StyledProperty<string?> SecretProperty =
        AvaloniaProperty.Register<SecretText, string?>(nameof(Secret));

    public static readonly StyledProperty<bool> ColorizeProperty =
        AvaloniaProperty.Register<SecretText, bool>(nameof(Colorize));

    /// <summary>Configuração "Colorir números e símbolos nas senhas" (ligada por padrão).</summary>
    public static bool ColorizeEnabled
    {
        get => _colorizeEnabled;
        set
        {
            if (_colorizeEnabled == value) return;
            _colorizeEnabled = value;
            ColorizeEnabledChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    private static bool _colorizeEnabled = true;
    private static event EventHandler? ColorizeEnabledChanged;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public string? Secret
    {
        get => GetValue(SecretProperty);
        set => SetValue(SecretProperty, value);
    }

    public bool Colorize
    {
        get => GetValue(ColorizeProperty);
        set => SetValue(ColorizeProperty, value);
    }

    public SecretText()
    {
        this[!FontFamilyProperty] = this.GetResourceObservable("MkSecretFont").ToBinding();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ColorizeEnabledChanged += OnGlobalChanged;
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ColorizeEnabledChanged -= OnGlobalChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnGlobalChanged(object? sender, EventArgs e) => Rebuild();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SecretProperty || change.Property == ColorizeProperty) Rebuild();
    }

    private void Rebuild()
    {
        var text = Secret ?? "";
        if (!Colorize || !ColorizeEnabled)
        {
            Inlines = null;
            Text = text;
            return;
        }
        var inlines = new InlineCollection();
        foreach (var run in PasswordGlyphs.Runs(text))
        {
            var r = new Run(run.Text);
            if (run.Kind == GlyphKind.Digit) r[!Run.ForegroundProperty] = this.GetResourceObservable("MkPwDigit").ToBinding();
            else if (run.Kind is GlyphKind.Symbol or GlyphKind.Space) r[!Run.ForegroundProperty] = this.GetResourceObservable("MkPwSymbol").ToBinding();
            inlines.Add(r);
        }
        Text = null;
        Inlines = inlines;
    }
}
