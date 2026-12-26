using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Vault.Core;
using Vault.Core.Icons;

namespace Kavra.Controls;

/// <summary>Como as entradas aparecem (Configurações › Aparência › Ícones das entradas).</summary>
public enum EntryIconMode { Logos, Icons, Letter }

/// <summary>
/// Ícone de uma entrada (<see cref="Entry"/>) ou pasta (<see cref="Group"/> + <see cref="VaultId"/>): quadrado de cantos
/// arredondados. Ordem para entradas: ícone personalizado do banco → ícone padrão escolhido (≠ chave) → logo da marca
/// (modo Logos) → chave. No modo Letra, a inicial na cor do banco (como antes). Pastas: ícone do grupo (padrão: pasta).
/// A cor da entrada/pasta (campo do KDBX) tinge o fundo e o ícone.
/// </summary>
public class ItemIcon : Border
{
    public static readonly StyledProperty<EntryRef?> EntryProperty = AvaloniaProperty.Register<ItemIcon, EntryRef?>(nameof(Entry));
    public static readonly StyledProperty<GroupInfo?> GroupProperty = AvaloniaProperty.Register<ItemIcon, GroupInfo?>(nameof(Group));
    public static readonly StyledProperty<Guid> VaultIdProperty = AvaloniaProperty.Register<ItemIcon, Guid>(nameof(VaultId));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<ItemIcon, double>(nameof(Size), 40);

    public EntryRef? Entry { get => GetValue(EntryProperty); set => SetValue(EntryProperty, value); }
    public GroupInfo? Group { get => GetValue(GroupProperty); set => SetValue(GroupProperty, value); }
    public Guid VaultId { get => GetValue(VaultIdProperty); set => SetValue(VaultIdProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Lê o PNG de um ícone personalizado (o ViewModel liga ao VaultManager).</summary>
    public static Func<Guid, string, byte[]?>? CustomIconLoader { get; set; }

    public static EntryIconMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            ModeChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    private static EntryIconMode _mode = EntryIconMode.Logos;
    private static event EventHandler? ModeChanged;
    private static readonly Dictionary<(Guid, string), Bitmap?> Cache = new();

    /// <summary>Esquece as imagens guardadas (ao fechar bancos).</summary>
    public static void ClearCache()
    {
        foreach (var b in Cache.Values) b?.Dispose();
        Cache.Clear();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ModeChanged += OnModeChanged;
        ActualThemeVariantChanged += OnModeChanged;
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ModeChanged -= OnModeChanged;
        ActualThemeVariantChanged -= OnModeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnModeChanged(object? sender, EventArgs e) => Rebuild();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EntryProperty || change.Property == GroupProperty || change.Property == VaultIdProperty
            || change.Property == SizeProperty) Rebuild();
    }

    private void Rebuild()
    {
        double s = Size;
        Width = Height = s;
        CornerRadius = new CornerRadius(Math.Round(s * 0.3));
        ClipToBounds = true;
        BorderThickness = default;

        if (Entry is { } e) BuildEntry(e, s);
        else if (Group is { } g) BuildIcon(VaultId, g.CustomIconId, g.IconId, g.Color, s);
        else Child = null;
    }

    private void BuildEntry(EntryRef e, double s)
    {
        if (Mode == EntryIconMode.Letter)
        {
            Background = (IBrush)VaultBrushConverter.Instance.Convert(e.VaultName, typeof(IBrush), null, System.Globalization.CultureInfo.InvariantCulture);
            Child = new TextBlock
            {
                Text = InitialConverter.Initial(e.Title), Foreground = Brushes.White, FontWeight = FontWeight.SemiBold,
                FontSize = s * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            return;
        }
        // Logo só quando a entrada não tem ícone escolhido (o KDBX não distingue "chave escolhida" de "sem escolha").
        if (Mode == EntryIconMode.Logos && e.CustomIconId is null && e.IconId == KeePassIcons.Key
            && BrandCatalog.Match(e.Url) is { } brand
            && this.TryFindResource("Brand_" + brand.Slug, ActualThemeVariant, out var geo) && geo is Geometry g)
        {
            var bg = Color.Parse(brand.Color);
            Background = new SolidColorBrush(bg);
            // Marca em fundo escuro (ex.: GitHub no tema escuro) ganha um contorno para não sumir.
            BorderBrush = this.TryFindResource("MkStroke", ActualThemeVariant, out var stroke) ? stroke as IBrush : null;
            BorderThickness = Luminance(bg) < 0.06 ? new Thickness(1) : default;
            Child = new PathIcon { Data = g, Width = s * 0.56, Height = s * 0.56, Foreground = Luminance(bg) > 0.55 ? Brushes.Black : Brushes.White };
            return;
        }
        BuildIcon(e.VaultId, e.CustomIconId, e.IconId, e.Color, s);
    }

    private void BuildIcon(Guid vaultId, string? customId, int iconId, string? color, double s)
    {
        if (customId is not null && LoadCustom(vaultId, customId) is { } bmp)
        {
            Background = Brushes.Transparent;
            Child = new Image { Source = bmp, Width = s, Height = s, Stretch = Stretch.Uniform };
            return;
        }
        IBrush fg, bg;
        if (color is not null && Color.TryParse(color, out var c))
        {
            fg = new SolidColorBrush(c);
            bg = new SolidColorBrush(c, 0.16);
        }
        else
        {
            fg = Find("MkIconFg") ?? Brushes.Gray;
            bg = Find("MkIconBg") ?? Brushes.LightGray;
        }
        Background = bg;
        var key = iconId is >= 0 and < KeePassIcons.Count ? $"KpIcon{iconId}" : $"KpIcon{KeePassIcons.Key}";
        Child = this.TryFindResource(key, ActualThemeVariant, out var geo) && geo is Geometry g
            ? new PathIcon { Data = g, Width = s * 0.55, Height = s * 0.55, Foreground = fg }
            : null;
    }

    private IBrush? Find(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) ? v as IBrush : null;

    private static Bitmap? LoadCustom(Guid vaultId, string id)
    {
        if (Cache.TryGetValue((vaultId, id), out var cached)) return cached;
        Bitmap? bmp = null;
        try
        {
            if (CustomIconLoader?.Invoke(vaultId, id) is { } png)
                using (var ms = new MemoryStream(png)) bmp = new Bitmap(ms);
        }
        catch { bmp = null; } // imagem corrompida no banco: cai no ícone padrão
        Cache[(vaultId, id)] = bmp;
        return bmp;
    }

    private static double Luminance(Color c)
    {
        static double L(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }
}
