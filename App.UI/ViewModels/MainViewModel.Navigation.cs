using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Filtro da lista por banco (Id null = todos).</summary>
public sealed record VaultFilter(Guid? VaultId, string Name);

/// <summary>
/// Navegação adaptativa (docs/ux.md): em janelas compactas uma tela por vez (bancos → lista → detalhe);
/// em janelas expandidas (≥ 840 dp) três painéis lado a lado.
/// </summary>
public partial class MainViewModel
{
    public const double ExpandedMinWidth = 840;
    private static readonly TimeSpan SnackbarDuration = TimeSpan.FromSeconds(4);
    private CancellationTokenSource? _snackbarCts;

    // ---- Tamanho da janela e páginas ------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    /// <summary>Página "Bancos" aberta por cima da lista (só no layout compacto).</summary>
    [ObservableProperty]
    public partial bool IsVaultsPageOpen { get; set; }

    public bool ShowUnlockPage => !IsExpanded && IsOpenFormVisible && !IsDropboxBrowserOpen;
    public bool ShowDropboxBrowserPage => !IsExpanded && IsOpenFormVisible && IsDropboxBrowserOpen;
    public bool ShowUnlockDialog => IsExpanded && IsOpenFormVisible;
    public bool ShowUnlockDialogForm => ShowUnlockDialog && !IsDropboxBrowserOpen;
    public bool ShowDropboxBrowserInDialog => ShowUnlockDialog && IsDropboxBrowserOpen;
    public bool ShowDetailPage => !IsExpanded && !IsOpenFormVisible && !IsEditing && !IsSettingsOpen && SelectedEntry is not null
                                  && SelectedTab == MainTab.Passwords;
    public bool ShowVaultsPage => !IsExpanded && !IsOpenFormVisible && !IsEditing && !IsSettingsOpen && !ShowDetailPage && (IsVaultsPageOpen || !HasVaults);
    public bool ShowEntriesPage => !IsExpanded && !IsOpenFormVisible && !IsEditing && !IsSettingsOpen && !ShowDetailPage && !ShowVaultsPage
                                   && SelectedTab == MainTab.Passwords;
    public bool ShowExpandedHome => IsExpanded && !HasVaults;
    public bool ShowExpandedPanes => IsExpanded && HasVaults && SelectedTab == MainTab.Passwords;
    public bool HasDetail => SelectedEntry is not null;

    partial void OnIsExpandedChanged(bool value) => NotifyNavigation();
    partial void OnIsVaultsPageOpenChanged(bool value)
    {
        SyncTabFromPages();
        NotifyNavigation();
    }
    partial void OnIsOpenFormVisibleChanged(bool value) => NotifyNavigation();

    private void NotifyNavigation()
    {
        foreach (var name in new[]
                 {
                     nameof(ShowUnlockPage), nameof(ShowUnlockDialog), nameof(ShowDetailPage), nameof(ShowVaultsPage),
                     nameof(ShowDropboxBrowserPage), nameof(ShowUnlockDialogForm), nameof(ShowDropboxBrowserInDialog),
                     nameof(ShowEntriesPage), nameof(ShowExpandedHome), nameof(ShowExpandedPanes), nameof(HasDetail),
                     nameof(HasVaults), nameof(ShowEmptyState), nameof(ShowVaultFilters),
                     nameof(CanUnlockAllWithBiometrics), nameof(UnlockAllWithBiometricsLabel),
                     nameof(ShowEditPage), nameof(ShowEditPane), nameof(CanAddEntry), nameof(ShowAddFab), nameof(ShowAddButton), nameof(ShowSettingsPage), nameof(ShowSettingsDialog), nameof(ShowGroupPickerPage), nameof(ShowGroupPickerDialog), nameof(ShowVaultSecurityPage), nameof(ShowVaultSecurityDialog), nameof(ShowHealthPage), nameof(ShowHealthDialog), nameof(ShowLettersPage), nameof(ShowLettersDialog), nameof(ShowIconPickerPage), nameof(ShowIconPickerDialog), nameof(ShowImportPage), nameof(ShowImportDialog), nameof(ShowRecycleBinPage), nameof(ShowRecycleBinDialog), nameof(HasSeveralVaults), nameof(ShowGroupTree),
                 })
            OnPropertyChanged(name);
        NotifyTabs();
    }

    /// <summary>Chamado pela View quando a largura muda.</summary>
    public void UpdateWidth(double width) => IsExpanded = width >= ExpandedMinWidth;

    /// <summary>Voltar do sistema (Android) ou Esc. Retorna false se não há para onde voltar (o app pode sair).</summary>
    public bool GoBack()
    {
        if (IsRenamingVault)
        {
            CancelRenameVault();
            return true;
        }
        if (IsOpenFormVisible && DropboxBrowserBack()) return true;
        if (IsOpenFormVisible)
        {
            // Senha já digitada (ou nome do banco novo): não joga fora num toque de "voltar" por engano.
            if (!ConfirmDiscard(OpenPassword.Length > 0 || (IsCreatingVault && !string.IsNullOrWhiteSpace(OpenDisplayName)),
                    "O que você digitou será descartado. Toque em voltar de novo para sair.")) return true;
            CancelOpen();
            if (IsSavingFromAutofill) FinishSave(false);
            return true;
        }
        if (IsIconPickerOpen)
        {
            CloseIconPicker();
            return true;
        }
        if (IsLettersOpen)
        {
            CloseLetters();
            return true;
        }
        if (IsRecycleBinOpen)
        {
            CloseRecycleBin();
            return true;
        }
        if (IsImportOpen)
        {
            CloseImport();
            return true;
        }
        if (IsHealthOpen)
        {
            CloseHealth();
            return true;
        }
        if (IsVaultSecurityOpen)
        {
            CloseVaultSecurity();
            return true;
        }
        if (IsGroupPickerOpen)
        {
            if (CanGoBackToPickerVaults) BackToPickerVaults();
            else CloseGroupPicker();
            return true;
        }
        if (IsSettingsOpen)
        {
            IsSettingsOpen = false;
            return true;
        }
        if (IsEditing)
        {
            if (!ConfirmDiscard(IsEditDirty, "Há alterações não salvas. Toque em voltar de novo para descartá-las.")) return true;
            CancelEdit();
            return true;
        }
        if (IsSavingFromAutofill) // desistiu de desbloquear: cancela o "salvar senha"
        {
            CancelOpen();
            FinishSave(false);
            return true;
        }
        if (ShowDetailPage)
        {
            SelectedEntry = null;
            return true;
        }
        if (GroupFilter is not null && !IsVaultsPageOpen) // dentro de uma pasta: limpa a busca, depois sobe um nível
        {
            if (SearchText.Length > 0) SearchText = "";
            else NavigateUp();
            return true;
        }
        if (!IsExpanded && IsVaultsPageOpen && HasVaults)
        {
            IsVaultsPageOpen = false;
            return true;
        }
        if (IsAutofillPicking)
        {
            CancelAutofill(); // voltar sem escolher: o app de origem não recebe nada
            return true;
        }
        return BackToPasswordsTab();
    }

    [RelayCommand]
    private void Back() => GoBack();

    [RelayCommand]
    private void OpenVaultsPage() => IsVaultsPageOpen = true;

    // ---- Filtro por banco -----------------------------------------------------------------------

    public ObservableCollection<VaultFilter> VaultFilters { get; } = [];

    [ObservableProperty]
    public partial VaultFilter? SelectedVaultFilter { get; set; }

    public bool ShowVaultFilters => Vaults.Count > 1;

    partial void OnSelectedVaultFilterChanged(VaultFilter? value)
    {
        // No modo Pastas, escolher um banco nos chips vai para a raiz dele; "Todos" volta para a lista inteira.
        if (!_settingFilterFromGroup && GroupFilter is not null)
        {
            if (value?.VaultId is { } id && Vaults.FirstOrDefault(v => v.Id == id) is { } vault) BrowseVault(vault);
            else GroupFilter = null;
        }
        else RefreshEntries();
    }

    private void RebuildVaultFilters()
    {
        var keep = SelectedVaultFilter?.VaultId;
        VaultFilters.Clear();
        VaultFilters.Add(new VaultFilter(null, "Todos"));
        foreach (var v in Vaults) VaultFilters.Add(new VaultFilter(v.Id, v.DisplayName));
        _settingFilterFromGroup = true; // reconstruir os chips não é o usuário trocando de filtro
        try
        {
            SelectedVaultFilter = VaultFilters.FirstOrDefault(f => f.VaultId == keep) ?? VaultFilters[0];
        }
        finally
        {
            _settingFilterFromGroup = false;
        }
        OnPropertyChanged(nameof(ShowVaultFilters));
        RebuildGroupTree();
    }

    // ---- Detalhe da entrada ----------------------------------------------------------------------

    private const string Mask = "••••••••••";

    [ObservableProperty]
    public partial bool IsPasswordRevealed { get; set; }

    [ObservableProperty]
    public partial string DetailPassword { get; set; } = Mask;

    [ObservableProperty]
    public partial string DetailNotes { get; set; } = "";

    /// <summary>Apps e sites extras associados à entrada (campos KP2A_URL*).</summary>
    [ObservableProperty]
    public partial System.Collections.Generic.IReadOnlyList<string> DetailExtraUrls { get; set; } = [];

    public bool DetailHasExtraUrls => DetailExtraUrls.Count > 0;

    public bool DetailHasNotes => DetailNotes.Length > 0;
    public bool DetailHasUrl => SelectedEntry is { Url.Length: > 0 };
    public bool DetailHasUserName => SelectedEntry is { UserName.Length: > 0 };

    partial void OnSelectedEntryChanged(EntryRef? value)
    {
        OnPropertyChanged(nameof(SelectedFolderListItem));
        if (TryPickForAutofill(value))
        {
            SelectedEntry = null;
            return;
        }
        // Ao trocar de entrada (ou bloquear), a senha volta a ficar oculta e só é lida do banco se pedirem.
        if (IsLettersOpen) CloseLetters();
        if (value is not null && SelectedTab != MainTab.Passwords) SelectedTab = MainTab.Passwords; // abrir entrada = aba Senhas
        if (value is not null) RememberUse(value);
        IsPasswordRevealed = false;
        DetailPassword = Mask;
        RefreshDetail();
        NotifyNavigation();
    }

    /// <summary>Relê do banco os campos exibidos no detalhe (também depois de editar a mesma entrada).</summary>
    private void RefreshDetail()
    {
        var value = SelectedEntry;
        DetailNotes = value is null ? "" : _vaults.ReadField(value, "Notes");
        DetailExtraUrls = value is null ? [] : _vaults.GetExtraUrls(value);
        OnPropertyChanged(nameof(DetailHasNotes));
        OnPropertyChanged(nameof(DetailHasUrl));
        OnPropertyChanged(nameof(DetailHasUserName));
        OnPropertyChanged(nameof(DetailHasExtraUrls));
        RefreshDetailExtras();
    }

    [RelayCommand]
    private void ToggleRevealPassword()
    {
        if (SelectedEntry is null) return;
        IsPasswordRevealed = !IsPasswordRevealed;
        DetailPassword = IsPasswordRevealed ? _vaults.ReadField(SelectedEntry, "Password") : Mask;
    }

    [RelayCommand]
    private async Task CopySelectedUrl()
    {
        if (SelectedEntry is not { Url.Length: > 0 } e) return;
        await Clipboard.CopyAsync(e.Url);
        StatusMessage = "Endereço copiado.";
    }

    [RelayCommand]
    private async Task OpenSelectedUrl()
    {
        if (SelectedEntry is not { Url.Length: > 0 } e || Ui is null) return;
        var url = e.Url.Contains("://", StringComparison.Ordinal) ? e.Url : "https://" + e.Url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            await Ui.OpenBrowserAsync(uri);
    }

    // ---- Snackbar ---------------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsSnackbarVisible { get; set; }

    /// <summary>
    /// Trabalho em andamento ("Copiando “GitHub”…"): aviso com barra de progresso que fica na tela até terminar
    /// (gravar pode levar alguns segundos: derivação da chave e envio). Ao terminar, o <see cref="StatusMessage"/>
    /// com o resultado toma o lugar dele.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    public partial string? WorkingMessage { get; set; }

    public bool IsWorking => WorkingMessage is not null;

    partial void OnWorkingMessageChanged(string? value)
    {
        if (value is not null) StatusMessage = null; // o aviso antigo sai para não ficar por cima
    }

    partial void OnStatusMessageChanged(string? value)
    {
        _snackbarCts?.Cancel();
        IsSnackbarVisible = !string.IsNullOrEmpty(value);
        if (!IsSnackbarVisible) return;
        var cts = _snackbarCts = new CancellationTokenSource();
        _ = HideSnackbarLaterAsync(cts.Token);
    }

    private async Task HideSnackbarLaterAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(SnackbarDuration, _services.Time, ct);
            IsSnackbarVisible = false;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
