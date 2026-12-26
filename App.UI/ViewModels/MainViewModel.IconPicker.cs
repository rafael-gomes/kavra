using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Controls;
using Vault.Core;
using Vault.Core.Icons;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>Um ícone da grade (com o desenho já resolvido e a marcação de escolhido).</summary>
public sealed partial class IconChoiceItem(KeePassIcons.Item item) : ObservableObject
{
    public KeePassIcons.Item Item { get; } = item;
    public string Name => Item.Name;
    public Avalonia.Media.Geometry? Geometry =>
        Application.Current?.TryGetResource(Item.ResourceKey, null, out var g) == true ? g as Avalonia.Media.Geometry : null;

    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>Uma das cores sugeridas (null = sem cor).</summary>
public sealed record IconColor(string? Hex, string Name)
{
    public string Swatch => Hex ?? "Transparent";
}

/// <summary>
/// Tela "Escolher ícone" da entrada (no formulário) ou da pasta (menu da pasta): os 69 ícones do KeePass com busca, cor,
/// logo automático (entradas) e imagem própria (vira ícone personalizado dentro do banco, 64×64 PNG).
/// </summary>
public partial class MainViewModel
{
    public const int IconImageSize = 64;
    private const long MaxIconSourceBytes = 8 * 1024 * 1024;

    public IReadOnlyList<IconColor> IconColors { get; } =
    [
        new(null, "Sem cor"), new("#1565C0", "Azul"), new("#2E7D32", "Verde"), new("#C62828", "Vermelho"),
        new("#EF6C00", "Laranja"), new("#6A1B9A", "Roxo"), new("#455A64", "Cinza"), new("#AD1457", "Rosa"),
    ];

    public ObservableCollection<IconChoiceItem> IconPickerItems { get; } = [];

    [ObservableProperty] public partial bool IsIconPickerOpen { get; set; }
    [ObservableProperty] public partial string IconPickerSearch { get; set; } = "";
    [ObservableProperty] public partial int IconPickerIconId { get; set; }
    [ObservableProperty] public partial string? IconPickerCustomId { get; set; }
    [ObservableProperty] public partial string? IconPickerColor { get; set; }
    [ObservableProperty] public partial string? IconPickerError { get; set; }

    /// <summary>Ícone escolhido no formulário (null = não mexer) e cor (null = não mexer, "" = tirar).</summary>
    [ObservableProperty] public partial EntryIcon? EditIcon { get; set; }
    [ObservableProperty] public partial string? EditColor { get; set; }

    private GroupNode? _iconGroup;

    public bool ShowIconPickerPage => !IsExpanded && IsIconPickerOpen;
    public bool ShowIconPickerDialog => IsExpanded && IsIconPickerOpen;
    public bool IconPickerForGroup => _iconGroup is not null;
    public string IconPickerTitle => _iconGroup is { } g ? $"Ícone da pasta “{g.Name}”" : "Ícone da entrada";

    /// <summary>Cor só quando o formato guarda: entradas sempre; pastas só no KDBX 4.</summary>
    public bool IconPickerShowColor => _iconGroup is not { } g || _vaults.SupportsGroupColor(g.Vault.Id);

    private Guid IconPickerVaultId => _iconGroup?.Vault.Id ?? EditVault?.Id ?? Guid.Empty;

    /// <summary>Logo que a entrada ganharia automaticamente (pelo site), ou null.</summary>
    public string? IconPickerBrand => _iconGroup is null ? BrandCatalog.Match(EditUrl)?.Name : null;
    public bool IconPickerHasBrand => IconPickerBrand is not null;

    /// <summary>Prévia (entrada) com o que está escolhido agora.</summary>
    public EntryRef? IconPickerPreviewEntry => _iconGroup is not null ? null
        : new EntryRef(IconPickerVaultId, EditVault?.DisplayName ?? "", "", EditTitle, EditUserName, EditUrl,
            IconId: IconPickerIconId, CustomIconId: IconPickerCustomId, Color: IconPickerColor);

    public GroupInfo? IconPickerPreviewGroup => _iconGroup is { } g
        ? g.Info with { IconId = IconPickerIconId, CustomIconId = IconPickerCustomId, Color = IconPickerColor } : null;

    /// <summary>Prévia do ícone no cabeçalho do formulário.</summary>
    public EntryRef? EditIconPreview => !IsEditing || EditVault is null ? null
        : new EntryRef(EditVault.Id, EditVault.DisplayName, "", EditTitle, EditUserName, EditUrl,
            IconId: EditIcon?.IconId ?? _editingEntry?.IconId ?? 0,
            CustomIconId: EditIcon is { } i ? i.CustomIconId : _editingEntry?.CustomIconId,
            Color: EditColor is null ? _editingEntry?.Color : EditColor.Length == 0 ? null : EditColor);

    partial void OnIsIconPickerOpenChanged(bool value) => NotifyNavigation();
    partial void OnIconPickerSearchChanged(string value) => FilterIcons();
    partial void OnIconPickerIconIdChanged(int value)
    {
        MarkSelectedIcon();
        NotifyIconPreview();
    }
    partial void OnIconPickerCustomIdChanged(string? value)
    {
        IconPickerNotice = null; // quem baixou o ícone define o aviso logo depois
        MarkSelectedIcon();
        NotifyIconPreview();
    }

    private void MarkSelectedIcon()
    {
        foreach (var i in IconPickerItems) i.IsSelected = IconPickerCustomId is null && i.Item.Id == IconPickerIconId;
    }
    partial void OnIconPickerColorChanged(string? value) => NotifyIconPreview();
    partial void OnEditIconChanged(EntryIcon? value) => OnPropertyChanged(nameof(EditIconPreview));
    partial void OnEditColorChanged(string? value) => OnPropertyChanged(nameof(EditIconPreview));
    partial void OnEditTitleChanged(string value) => OnPropertyChanged(nameof(EditIconPreview));
    partial void OnEditUrlChanged(string value) => OnPropertyChanged(nameof(EditIconPreview));

    private void NotifyIconPreview()
    {
        OnPropertyChanged(nameof(IconPickerPreviewEntry));
        OnPropertyChanged(nameof(IconPickerPreviewGroup));
    }

    private void FilterIcons()
    {
        var q = IconPickerSearch.Trim();
        IconPickerItems.Clear();
        foreach (var i in KeePassIcons.All.Where(i => q.Length == 0
                     || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                     || i.Symbol.Replace('_', ' ').Contains(q, StringComparison.OrdinalIgnoreCase)))
            IconPickerItems.Add(new IconChoiceItem(i));
        MarkSelectedIcon();
    }

    private void OpenIconPicker(GroupNode? group, int iconId, string? customId, string? color)
    {
        _iconGroup = group;
        IconPickerSearch = "";
        FilterIcons();
        IconPickerIconId = iconId;
        IconPickerCustomId = customId;
        IconPickerColor = color;
        IconPickerError = null;
        ResetFavicon();
        foreach (var name in new[] { nameof(IconPickerForGroup), nameof(IconPickerTitle), nameof(IconPickerShowColor),
                     nameof(IconPickerBrand), nameof(IconPickerHasBrand) })
            OnPropertyChanged(name);
        NotifyIconPreview();
        IsIconPickerOpen = true;
    }

    /// <summary>Do formulário de entrada.</summary>
    [RelayCommand]
    private void OpenEntryIconPicker()
    {
        if (!IsEditing || EditVault is null) return;
        var preview = EditIconPreview!;
        OpenIconPicker(null, preview.IconId, preview.CustomIconId, preview.Color);
    }

    /// <summary>Do menu ⋮ da pasta.</summary>
    internal void OpenGroupIconPicker(GroupNode node)
    {
        node.IsActionsOpen = false;
        OpenIconPicker(node, node.Info.IconId, node.Info.CustomIconId, node.Info.Color);
    }

    [RelayCommand]
    private void PickIcon(IconChoiceItem choice)
    {
        IconPickerIconId = choice.Item.Id;
        IconPickerCustomId = null;
    }

    [RelayCommand]
    private void PickIconColor(IconColor color) => IconPickerColor = color.Hex;

    /// <summary>Volta ao "sem escolha" (chave): o logo do site aparece sozinho.</summary>
    [RelayCommand]
    private void UseAutomaticIcon()
    {
        IconPickerIconId = KeePassIcons.Key;
        IconPickerCustomId = null;
    }

    /// <summary>Imagem própria: reduzida para 64×64 e guardada no banco como ícone personalizado.</summary>
    [RelayCommand]
    private async Task PickIconImage()
    {
        if (Ui is null || IconPickerVaultId == Guid.Empty) return;
        var picked = await Ui.PickFileAsync("Escolher imagem do ícone", ImagePatterns);
        if (picked is null) return;
        try
        {
            byte[] data;
            if (picked.LocalPath is { } path)
            {
                if (new FileInfo(path).Length > MaxIconSourceBytes) { IconPickerError = "Imagem grande demais."; return; }
                data = await File.ReadAllBytesAsync(path);
            }
            else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
                data = (await docs.DownloadAsync(uri.ToString())).Content;
            else { IconPickerError = "Este tipo de arquivo ainda não é suportado nesta plataforma."; return; }

            var png = ToIconPng(data);
            IconPickerCustomId = _vaults.AddCustomIcon(IconPickerVaultId, png);
            IconPickerError = null;
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException
                                       or ArgumentException or InvalidDataException or NotSupportedException)
        {
            IconPickerError = $"Não foi possível usar a imagem: {ex.Message}";
        }
    }

    /// <summary>Reduz a imagem para caber em 64×64 (sem distorcer) e devolve PNG.</summary>
    public static byte[] ToIconPng(byte[] image)
    {
        using var source = new Bitmap(new MemoryStream(image, writable: false));
        var size = source.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) throw new InvalidDataException("Imagem vazia.");
        double scale = Math.Min(1.0, (double)IconImageSize / Math.Max(size.Width, size.Height));
        var target = new PixelSize(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
        using var scaled = target == size ? null : source.CreateScaledBitmap(target, BitmapInterpolationMode.HighQuality);
        using var ms = new MemoryStream();
        (scaled ?? source).Save(ms);
        return ms.ToArray();
    }

    [RelayCommand]
    private async Task ApplyIconPicker()
    {
        var icon = new EntryIcon(IconPickerIconId, IconPickerCustomId);
        if (_iconGroup is { } g)
        {
            try
            {
                _vaults.SetGroupIcon(g.Vault.Id, g.Id, icon, IconPickerShowColor ? IconPickerColor ?? "" : null);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                IconPickerError = ex.Message;
                return;
            }
            CloseIconPicker();
            var report = await SaveVaultWithProgressAsync(g.Vault.Id, $"Trocando o ícone de “{g.Name}”…");
            RebuildGroupTree();
            StatusMessage = $"Ícone da pasta trocado.{report.Suffix}";
            return;
        }
        EditIcon = icon;
        EditColor = IconPickerColor ?? "";
        CloseIconPicker();
    }

    [RelayCommand]
    private void CloseIconPicker()
    {
        ResetFavicon();
        IsIconPickerOpen = false;
        _iconGroup = null;
    }
}
