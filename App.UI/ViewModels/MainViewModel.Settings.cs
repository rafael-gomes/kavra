using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Services;

namespace Kavra.ViewModels;

/// <summary>Opção de uma lista de configuração (texto + valor).</summary>
public sealed record Choice(string Label, int Value);

/// <summary>
/// Configurações: bloqueio automático, limpeza da área de transferência, tema, cache offline, sugestões
/// inline do teclado e padrões do gerador de senhas. Cada mudança vale na hora e é gravada.
/// </summary>
public partial class MainViewModel
{
    private UserSettingsStore? SettingsStore => _services.SettingsStore;
    private bool _applyingSettings;

    public IReadOnlyList<Choice> AutoLockChoices { get; } = UserSettings.AutoLockOptions
        .Select(m => new Choice(m == 0 ? "Nunca" : m == 1 ? "1 minuto" : $"{m} minutos", m)).ToList();

    public IReadOnlyList<Choice> ClipboardChoices { get; } = UserSettings.ClipboardOptions
        .Select(s => new Choice(s == 0 ? "Não limpar" : $"{s} segundos", s)).ToList();

    public IReadOnlyList<Choice> AutoTypeDelayChoices { get; } = UserSettings.AutoTypeDelayOptions
        .Select(sec => new Choice(sec == 1 ? "1 segundo" : $"{sec} segundos", sec)).ToList();

    public IReadOnlyList<Choice> ThemeChoices { get; } =
        [new("Seguir o sistema", 0), new("Claro", 1), new("Escuro", 2)];

    /// <summary>Ícones das entradas: logo da marca quando houver, só os ícones do banco, ou a inicial (como antes).</summary>
    public IReadOnlyList<Choice> IconModeChoices { get; } =
        [new("Logos das marcas (quando houver)", 0), new("Só os ícones escolhidos", 1), new("Letra inicial", 2)];

    [ObservableProperty]
    public partial Choice SelectedIconMode { get; set; } = null!;

    partial void OnSelectedIconModeChanged(Choice value)
    {
        Kavra.Controls.ItemIcon.Mode = (Kavra.Controls.EntryIconMode)value.Value;
        PersistSettings();
    }

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    [ObservableProperty]
    public partial Choice SelectedAutoLock { get; set; } = null!;

    [ObservableProperty]
    public partial Choice SelectedClipboardClear { get; set; } = null!;

    [ObservableProperty]
    public partial Choice SelectedAutoTypeDelay { get; set; } = null!;

    [ObservableProperty]
    public partial Choice SelectedTheme { get; set; } = null!;

    /// <summary>Números em azul e símbolos em laranja nas senhas reveladas (ligado por padrão).</summary>
    [ObservableProperty]
    public partial bool ColorizePasswords { get; set; } = true;

    /// <summary>Animações curtas (transições de tela, ✓ ao copiar). Ligadas por padrão.</summary>
    [ObservableProperty]
    public partial bool AnimationsEnabled { get; set; } = true;

    partial void OnAnimationsEnabledChanged(bool value)
    {
        Kavra.Controls.Motion.SetUserEnabled(value);
        PersistSettings();
    }

    partial void OnColorizePasswordsChanged(bool value)
    {
        Kavra.Controls.SecretText.ColorizeEnabled = value;
        PersistSettings();
    }

    [ObservableProperty]
    public partial bool OfflineCacheEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool InlineSuggestionsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial string OfflineCacheInfo { get; set; } = "";

    /// <summary>Pede confirmação antes de apagar as cópias offline quando há alterações que só existem aqui.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingClearCache { get; set; }

    public bool ShowSettingsPage => !IsExpanded && IsSettingsOpen;
    public bool ShowSettingsDialog => IsExpanded && IsSettingsOpen && !HasVaults; // com bancos, Ajustes é uma aba do trilho

    /// <summary>A opção de sugestões no teclado só existe onde o sistema oferece (Android 11+).</summary>
    public bool InlineSuggestionsAvailable => PlatformHooks.Current.SupportsInlineSuggestions;

    public bool OfflineCacheAvailable => _vaults.OfflineCache is not null;

    public string AppVersionText { get; } = BuildVersionText();

    private static string BuildVersionText()
    {
        // "1.0.0+abc1234": a versão e o commit de onde o pacote foi gerado (carimbado pelo packaging/empacotar.sh).
        var info = typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";
        var parts = info.Split('+', 2);
        return parts.Length == 2 ? $"Kavra {parts[0]} · build {parts[1]}" : $"Kavra {parts[0]}";
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        if (value) RefreshOfflineCacheInfo();
        IsConfirmingClearCache = false;
        SyncTabFromPages();
        NotifyNavigation();
    }

    [RelayCommand]
    private void OpenSettings() => IsSettingsOpen = true;

    [RelayCommand]
    private void CloseSettings() => IsSettingsOpen = false;

    /// <summary>Lê as configurações gravadas e aplica (chamado uma vez na criação do ViewModel).</summary>
    private void LoadSettings()
    {
        var s = SettingsStore?.Load() ?? new UserSettings();
        _applyingSettings = true;
        try
        {
            SelectedAutoLock = AutoLockChoices.First(c => c.Value == s.AutoLockMinutes);
            SelectedClipboardClear = ClipboardChoices.First(c => c.Value == s.ClipboardClearSeconds);
            SelectedAutoTypeDelay = AutoTypeDelayChoices.First(c => c.Value == s.AutoTypeDelaySeconds);
            SelectedTheme = ThemeChoices[s.Theme switch { "light" => 1, "dark" => 2, _ => 0 }];
            OfflineCacheEnabled = s.OfflineCache;
            InlineSuggestionsEnabled = s.InlineSuggestions;
            BrowserIntegrationEnabled = s.BrowserIntegration;
            _faviconNoticeAccepted = s.FaviconNoticeAccepted;
            GenLength = s.GeneratorLength;
            GenLower = s.GeneratorLower;
            GenUpper = s.GeneratorUpper;
            GenDigits = s.GeneratorDigits;
            GenSymbols = s.GeneratorSymbols;
            GenExcludeSimilar = s.GeneratorExcludeSimilar;
            ColorizePasswords = s.ColorizePasswords;
            AnimationsEnabled = s.Animations;
            SelectedIconMode = IconModeChoices[s.EntryIcons switch { "icons" => 1, "letter" => 2, _ => 0 }];
        }
        finally
        {
            _applyingSettings = false;
        }
        ApplyAutoLock();
        ApplyClipboard();
        ApplyTheme();
        ApplyOfflineCache();
    }

    private void PersistSettings()
    {
        if (_applyingSettings || SettingsStore is null || SelectedAutoLock is null) return;
        SettingsStore.Save(new UserSettings
        {
            AutoLockMinutes = SelectedAutoLock.Value,
            ClipboardClearSeconds = SelectedClipboardClear.Value,
            AutoTypeDelaySeconds = SelectedAutoTypeDelay.Value,
            Theme = SelectedTheme.Value switch { 1 => "light", 2 => "dark", _ => "system" },
            OfflineCache = OfflineCacheEnabled,
            InlineSuggestions = InlineSuggestionsEnabled,
            BrowserIntegration = BrowserIntegrationEnabled,
            FaviconNoticeAccepted = _faviconNoticeAccepted,
            GeneratorLength = (int)Math.Round(GenLength),
            GeneratorLower = GenLower,
            GeneratorUpper = GenUpper,
            GeneratorDigits = GenDigits,
            GeneratorSymbols = GenSymbols,
            GeneratorExcludeSimilar = GenExcludeSimilar,
            ColorizePasswords = ColorizePasswords,
            Animations = AnimationsEnabled,
            EntryIcons = SelectedIconMode?.Value switch { 1 => "icons", 2 => "letter", _ => "logos" },
        });
    }

    private void ApplyAutoLock() =>
        AutoLockAfter = SelectedAutoLock.Value == 0 ? TimeSpan.MaxValue : TimeSpan.FromMinutes(SelectedAutoLock.Value);

    private void ApplyClipboard() => Clipboard.ClearAfter = TimeSpan.FromSeconds(SelectedClipboardClear.Value);

    private void ApplyTheme()
    {
        if (Application.Current is not { } app) return;
        app.RequestedThemeVariant = SelectedTheme.Value switch
        {
            1 => ThemeVariant.Light,
            2 => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    private void ApplyOfflineCache()
    {
        if (_vaults.OfflineCache is { } cache) cache.Enabled = OfflineCacheEnabled;
        if (_services.KeyFiles is { } keyFiles)
        {
            keyFiles.Enabled = OfflineCacheEnabled;
            if (!OfflineCacheEnabled) _ = keyFiles.ClearAsync(); // segredo: desligou, apaga (não só deixa de usar)
        }
    }

    partial void OnSelectedAutoLockChanged(Choice value)
    {
        if (_applyingSettings) return;
        ApplyAutoLock();
        PersistSettings();
    }

    partial void OnSelectedClipboardClearChanged(Choice value)
    {
        if (_applyingSettings) return;
        ApplyClipboard();
        PersistSettings();
    }

    partial void OnSelectedAutoTypeDelayChanged(Choice value)
    {
        if (_applyingSettings) return;
        PersistSettings();
    }

    partial void OnSelectedThemeChanged(Choice value)
    {
        if (_applyingSettings) return;
        ApplyTheme();
        PersistSettings();
    }

    partial void OnOfflineCacheEnabledChanged(bool value)
    {
        if (_applyingSettings) return;
        ApplyOfflineCache();
        PersistSettings();
        RefreshOfflineCacheInfo();
    }

    partial void OnInlineSuggestionsEnabledChanged(bool value)
    {
        if (!_applyingSettings) PersistSettings();
    }

    /// <summary>Texto "Cópias offline: 2,4 MB" (e aviso se há alterações só neste aparelho).</summary>
    private void RefreshOfflineCacheInfo()
    {
        var cache = _vaults.OfflineCache;
        if (cache is null) { OfflineCacheInfo = ""; return; }
        var size = cache.SizeBytes();
        var text = size == 0 ? "Nenhuma cópia guardada." : $"Cópias guardadas: {FormatSize(size)}.";
        if (cache.HasPending() || Vaults.Any(v => v.HasPendingChanges))
            text += " Há alterações que ainda não foram enviadas.";
        if (!OfflineCacheEnabled && size > 0) text += " Com a opção desligada elas não são usadas.";
        OfflineCacheInfo = text;
    }

    private static string FormatSize(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1024.0 / 1024.0:0.#} MB";

    /// <summary>Apaga as cópias offline. Com alterações pendentes pede um segundo toque (perderia dados).</summary>
    [RelayCommand]
    private void ClearOfflineCache()
    {
        if (_vaults.OfflineCache is not { } cache) return;
        if (HasPendingChanges && !IsConfirmingClearCache)
        {
            IsConfirmingClearCache = true;
            return;
        }
        cache.Clear();
        if (_services.KeyFiles is { } keyFiles) _ = keyFiles.ClearAsync();
        IsConfirmingClearCache = false;
        // Bancos abertos continuam funcionando (o estado em memória não muda); a cópia é refeita na próxima gravação.
        RefreshOfflineCacheInfo();
        StatusMessage = "Cópias offline apagadas.";
    }

    [RelayCommand]
    private void CancelClearOfflineCache() => IsConfirmingClearCache = false;

    /// <summary>Texto sobre a limpeza da área de transferência para acrescentar às mensagens de "copiado".</summary>
    private string ClipboardNote(string verb) =>
        Clipboard.ClearAfter > TimeSpan.Zero
            ? $" Será {verb} em {Clipboard.ClearAfter.TotalSeconds:0} s."
            : "";
}
