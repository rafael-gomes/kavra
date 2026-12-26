using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Abas da navegação principal.</summary>
public enum MainTab { Passwords, Codes, Generator, Health, Vaults, Settings }

/// <summary>Uma aba da barra (celular) ou do trilho (desktop).</summary>
public sealed partial class TabItem(MainTab tab, string label, string iconKey) : ObservableObject
{
    public MainTab Tab { get; } = tab;
    public string Label { get; } = label;
    public Avalonia.Media.Geometry? Icon =>
        Avalonia.Application.Current?.TryGetResource(iconKey, null, out var g) == true ? g as Avalonia.Media.Geometry : null;

    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>Uma linha da aba "Códigos": TOTP (renova sozinho) ou HOTP (gera sob pedido).</summary>
public sealed partial class CodeRow(EntryRef entry, bool isHotp) : ObservableObject
{
    public EntryRef Entry { get; } = entry;
    public bool IsHotp { get; } = isHotp;
    public bool IsTotp => !IsHotp;
    internal string Code = "";

    [ObservableProperty] public partial string Display { get; set; } = "";
    [ObservableProperty] public partial string SecondsText { get; set; } = "";
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Info { get; set; }
}

/// <summary>
/// Navegação por abas. 1ª passada: a aba escolhida fica sincronizada com as páginas que já existiam
/// (<see cref="IsVaultsPageOpen"/>, <see cref="IsSettingsOpen"/>, <see cref="IsHealthOpen"/>), então as telas e o
/// "voltar" de antes continuam valendo. Celular: barra embaixo (Senhas · Códigos · Gerador · Bancos · Ajustes).
/// Desktop: trilho à esquerda com a Saúde a mais.
/// </summary>
public partial class MainViewModel
{
    public IReadOnlyList<TabItem> MobileTabs { get; } =
    [
        new(MainTab.Passwords, "Senhas", "IconKey"), new(MainTab.Codes, "Códigos", "IconPin"),
        new(MainTab.Generator, "Gerador", "IconCasino"), new(MainTab.Vaults, "Bancos", "IconShieldLock"),
        new(MainTab.Settings, "Ajustes", "KpIcon20"),
    ];

    public IReadOnlyList<TabItem> DesktopTabs { get; } =
    [
        new(MainTab.Passwords, "Senhas", "IconKey"), new(MainTab.Codes, "Códigos", "IconPin"),
        new(MainTab.Generator, "Gerador", "IconCasino"), new(MainTab.Health, "Saúde", "IconHealth"),
        new(MainTab.Vaults, "Bancos", "IconShieldLock"), new(MainTab.Settings, "Ajustes", "KpIcon20"),
    ];

    [ObservableProperty]
    public partial MainTab SelectedTab { get; set; }

    private bool _syncingTab;

    // ---- Onde cada aba aparece -------------------------------------------------------------------

    private bool NoOverlay => !IsOpenFormVisible && !IsEditing && !IsHealthOpen && !IsImportOpen && !IsRecycleBinOpen && !IsVaultSecurityOpen
                              && !IsGroupPickerOpen && !IsLettersOpen && !IsIconPickerOpen;

    /// <summary>Barra de abas do celular: só nas telas de topo de cada aba (some no detalhe, edição, desbloqueio...).</summary>
    public bool ShowTabBar => !IsExpanded && HasVaults && !IsAutofillPicking && !IsSavingFromAutofill && NoOverlay && !ShowDetailPage;

    /// <summary>Trilho do desktop.</summary>
    public bool ShowNavRail => IsExpanded && HasVaults && !IsAutofillPicking;

    public bool ShowCodesPage => !IsExpanded && HasVaults && SelectedTab == MainTab.Codes && NoOverlay;
    public bool ShowGeneratorPage => !IsExpanded && HasVaults && SelectedTab == MainTab.Generator && NoOverlay;
    public bool ShowCodesPane => IsExpanded && HasVaults && SelectedTab == MainTab.Codes;
    public bool ShowGeneratorPane => IsExpanded && HasVaults && SelectedTab == MainTab.Generator;
    public bool ShowHealthPane => IsExpanded && HasVaults && IsHealthOpen;
    public bool ShowVaultsPane => IsExpanded && HasVaults && SelectedTab == MainTab.Vaults;
    public bool ShowSettingsPane => IsExpanded && HasVaults && IsSettingsOpen && !IsHealthOpen;

    private static readonly string[] TabProperties =
    [
        nameof(ShowTabBar), nameof(ShowNavRail), nameof(ShowCodesPage), nameof(ShowGeneratorPage), nameof(ShowCodesPane),
        nameof(ShowGeneratorPane), nameof(ShowHealthPane), nameof(ShowVaultsPane), nameof(ShowSettingsPane),
    ];

    private void NotifyTabs()
    {
        foreach (var name in TabProperties) OnPropertyChanged(name);
    }

    [RelayCommand]
    private void SelectTab(MainTab tab) => SelectedTab = tab;

    partial void OnSelectedTabChanged(MainTab oldValue, MainTab newValue)
    {
        foreach (var t in MobileTabs.Concat(DesktopTabs)) t.IsSelected = t.Tab == newValue;
        if (!_syncingTab)
        {
            _syncingTab = true;
            try
            {
                IsVaultsPageOpen = newValue == MainTab.Vaults;
                IsSettingsOpen = newValue == MainTab.Settings;
                if (newValue == MainTab.Health && !IsHealthOpen) _ = OpenHealth(null);
                else if (newValue != MainTab.Health && oldValue == MainTab.Health && IsHealthOpen && IsExpanded) CloseHealth();
            }
            finally { _syncingTab = false; }
        }
        if (newValue == MainTab.Codes) StartCodes(); else StopCodes();
        if (newValue == MainTab.Generator && GeneratedPassword.Length == 0) GenerateStandalone();
        NotifyNavigation();
    }

    /// <summary>As páginas antigas mexem na aba (abrir as configurações = ir para Ajustes, e assim por diante).</summary>
    private void SyncTabFromPages()
    {
        if (_syncingTab) return;
        _syncingTab = true;
        try
        {
            if (IsHealthOpen && IsExpanded) SelectedTab = MainTab.Health;
            else if (IsSettingsOpen) SelectedTab = MainTab.Settings;
            else if (IsVaultsPageOpen && !IsExpanded) SelectedTab = MainTab.Vaults;
            else if (SelectedTab is MainTab.Settings or MainTab.Vaults or MainTab.Health) SelectedTab = MainTab.Passwords;
        }
        finally { _syncingTab = false; }
    }

    /// <summary>"Voltar" numa aba que não é Senhas leva para Senhas (e só lá o app pode sair).</summary>
    private bool BackToPasswordsTab()
    {
        if (SelectedTab == MainTab.Passwords) return false;
        SelectedTab = MainTab.Passwords;
        return true;
    }

    // ---- Aba Códigos -----------------------------------------------------------------------------

    public ObservableCollection<CodeRow> CodeRows { get; } = [];
    public bool CodesEmpty => CodeRows.Count == 0;
    private System.Threading.ITimer? _codesTimer;

    private void StartCodes()
    {
        CodeRows.Clear();
        foreach (var o in _vaults.ListOtpEntries()) CodeRows.Add(new CodeRow(o.Entry, o.IsHotp));
        OnPropertyChanged(nameof(CodesEmpty));
        UpdateCodes();
        _codesTimer ??= _services.Time.CreateTimer(_ => Dispatcher.UIThread.Post(UpdateCodes), null,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    private void StopCodes()
    {
        _codesTimer?.Dispose();
        _codesTimer = null;
        foreach (var r in CodeRows) r.Code = "";
        CodeRows.Clear();
    }

    internal void UpdateCodes()
    {
        if (SelectedTab != MainTab.Codes) return;
        var now = _services.Time.GetUtcNow();
        foreach (var row in CodeRows.Where(r => r.IsTotp))
        {
            try
            {
                var t = _vaults.GetTotp(row.Entry, now);
                row.Code = t.Code;
                row.Display = Split(t.Code);
                row.SecondsText = $"{t.SecondsRemaining} s";
                row.Progress = t.SecondsRemaining / (double)t.Period;
                row.Info = null;
            }
            catch (Exception ex) when (ex is NotSupportedException or FormatException or InvalidOperationException
                                           or KeyNotFoundException)
            {
                row.Code = "";
                row.Display = "";
                row.Info = ex.Message;
            }
        }
    }

    private static string Split(string code) =>
        code.Length >= 6 ? $"{code[..(code.Length / 2)]} {code[(code.Length / 2)..]}" : code;

    [RelayCommand]
    private async Task CopyCode(CodeRow row)
    {
        if (row.IsHotp)
        {
            await NextHotpForRow(row);
            if (row.Code.Length == 0) return;
        }
        if (row.Code.Length == 0) return;
        await Clipboard.CopyAsync(row.Code);
        StatusMessage = $"Código de “{row.Entry.Title}” copiado." + ClipboardNote("apagado");
    }

    /// <summary>HOTP: gera o próximo código (gasta um contador) e grava o banco, como no detalhe.</summary>
    private async Task NextHotpForRow(CodeRow row)
    {
        try
        {
            var h = _vaults.NextHotp(row.Entry);
            row.Code = h.Code;
            row.Display = Split(h.Code);
            row.Info = $"Contador usado: {h.Counter}.";
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or InvalidOperationException)
        {
            row.Code = "";
            row.Display = "";
            row.Info = ex.Message;
            return;
        }
        var report = await SaveVaultWithProgressAsync(row.Entry.VaultId, "Gravando o contador do código…");
        if (report.Failed) row.Info += $" Atenção: não foi possível gravar o banco ({report.Error}).";
    }

    // ---- Aba Gerador -----------------------------------------------------------------------------

    [ObservableProperty] public partial string GeneratedPassword { get; set; } = "";
    [ObservableProperty] public partial string? GeneratorError { get; set; }

    [RelayCommand]
    private void GenerateStandalone()
    {
        var options = new PasswordOptions((int)Math.Round(GenLength), GenLower, GenUpper, GenDigits, GenSymbols,
            GenExcludeSimilar);
        if (!options.HasAnySet)
        {
            GeneratorError = "Marque ao menos um tipo de caractere.";
            GeneratedPassword = "";
            return;
        }
        GeneratorError = null;
        GeneratedPassword = PasswordGenerator.Generate(options);
    }

    [RelayCommand]
    private async Task CopyGenerated()
    {
        if (GeneratedPassword.Length == 0) return;
        await Clipboard.CopyAsync(GeneratedPassword);
        StatusMessage = "Senha copiada." + ClipboardNote("apagada");
    }

    /// <summary>Abre o formulário de entrada nova (na aba Senhas) já com a senha gerada.</summary>
    [RelayCommand]
    private void UseGeneratedInNewEntry()
    {
        if (GeneratedPassword.Length == 0 || !CanAddEntry) return;
        var password = GeneratedPassword;
        SelectedTab = MainTab.Passwords;
        NewEntry();
        EditPassword = password;
        IsEditPasswordVisible = true;
    }

    /// <summary>Mudou uma opção do gerador: guarda e, com a aba aberta, gera outra.</summary>
    private void OnGeneratorOptionChanged()
    {
        PersistSettings();
        if (SelectedTab == MainTab.Generator) GenerateStandalone();
    }
}
