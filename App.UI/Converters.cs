using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Kavra;

/// <summary>Primeira letra (maiúscula) do título, para o avatar da entrada.</summary>
public sealed class InitialConverter : IValueConverter
{
    public static readonly InitialConverter Instance = new();

    public static string Initial(string? title)
    {
        var s = title?.Trim();
        return string.IsNullOrEmpty(s) ? "?" : char.ToUpper(s[0], CultureInfo.CurrentCulture).ToString();
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Initial(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Máscara do campo de senha controlada por binding (true = revelada → sem máscara). Evita o
/// <c>RevealPassword</c> do Avalonia, que no Android reiniciava a visualização ao tocar no campo e
/// deslocava o cursor ao ocultar.
/// </summary>
public static class PasswordMask
{
    public static readonly FuncValueConverter<bool, char> FromRevealed = new(revealed => revealed ? '\0' : '•');
}

/// <summary>Cor estável por banco (a partir do Id), usada no avatar e no chip. Contraste AA com texto branco.</summary>
public sealed class VaultBrushConverter : IValueConverter
{
    public static readonly VaultBrushConverter Instance = new();

    private static readonly IBrush[] Palette =
    [
        new SolidColorBrush(Color.Parse("#34308A")), // índigo (marca)
        new SolidColorBrush(Color.Parse("#0B7A55")), // verde
        new SolidColorBrush(Color.Parse("#9C3D84")), // magenta
        new SolidColorBrush(Color.Parse("#A0521D")), // laranja escuro
        new SolidColorBrush(Color.Parse("#00727F")), // petróleo
        new SolidColorBrush(Color.Parse("#5B3FC4")), // violeta (marca)
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value?.ToString() ?? "";
        uint h = 2166136261; // FNV-1a: estável entre execuções (string.GetHashCode não é)
        foreach (var c in key) h = (h ^ c) * 16777619;
        return Palette[h % (uint)Palette.Length];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Recente tem biometria? Valores: [BiometricKeys, ProviderId, Path].</summary>
public sealed class BiometricBadgeConverter : IMultiValueConverter
{
    public static readonly BiometricBadgeConverter Instance = new();

    public object Convert(System.Collections.Generic.IList<object?> values, Type targetType, object? parameter,
        CultureInfo culture) =>
        values is [System.Collections.Generic.IReadOnlySet<string> keys, string provider, string path]
        && keys.Contains(ViewModels.MainViewModel.VaultKey(provider, path));
}

/// <summary>Tamanho de arquivo legível ("2,4 KB").</summary>
public sealed class FileSizeConverter : IValueConverter
{
    public static readonly FileSizeConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double bytes = value is long l ? l : 0;
        string[] units = ["B", "KB", "MB", "GB"];
        int u = 0;
        while (bytes >= 1024 && u < units.Length - 1) { bytes /= 1024; u++; }
        return (u == 0 ? bytes.ToString("0", culture) : bytes.ToString("0.#", culture)) + " " + units[u];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>true → "Ocultar", false → "Mostrar" (cabeçalho de seção recolhível).</summary>
public sealed class ShowHideConverter : IValueConverter
{
    public static readonly ShowHideConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "Ocultar" : "Mostrar";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Seta do grupo: apagada quando não há subgrupos.</summary>
public sealed class ChevronOpacityConverter : IValueConverter
{
    public static readonly ChevronOpacityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Gira o ícone de voltar (←) para servir de seta: recolhido ▸ (180°), expandido ▾ (270°).</summary>
public sealed class ChevronRotationConverter : IValueConverter
{
    public static readonly ChevronRotationConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Avalonia.Media.Transformation.TransformOperations.Parse(value is true ? "rotate(270deg)" : "rotate(180deg)");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Raiz (o banco) em negrito.</summary>
public sealed class RootWeightConverter : IValueConverter
{
    public static readonly RootWeightConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
