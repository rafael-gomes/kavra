using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace Kavra;

/// <summary>
/// Fontes embutidas no app (Assets/Fonts, licença OFL em Assets/Licencas): Atkinson Hyperlegible Next na interface e
/// Atkinson Hyperlegible Mono nas senhas e códigos. Feitas pelo Braille Institute para não confundir caracteres
/// parecidos (I/l/1/|, O/0). Embutir garante o mesmo desenho no Android, Linux, Windows e macOS.
/// </summary>
public sealed class KavraFontCollection() : EmbeddedFontCollection(
    new Uri("fonts:Kavra", UriKind.Absolute), new Uri("avares://Kavra.UI/Assets/Fonts", UriKind.Absolute));

public static class KavraFonts
{
    public const string Interface = "fonts:Kavra#Atkinson Hyperlegible Next";
    public const string Secret = "fonts:Kavra#Atkinson Hyperlegible Mono";

    /// <summary>Registra as fontes do app. Use no lugar de <c>WithInterFont()</c>.</summary>
    public static AppBuilder WithKavraFonts(this AppBuilder builder) => builder
        .ConfigureFonts(fonts => fonts.AddFontCollection(new KavraFontCollection()))
        .With(new FontManagerOptions { DefaultFamilyName = Interface });
}
