using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>
/// Renomear um banco: só o nome de exibição, guardado na lista de recentes do app. O arquivo .kdbx não é alterado
/// (nem o grupo raiz). Vale para um banco aberto e para um recente fechado.
/// </summary>
public partial class MainViewModel
{
    private (string ProviderId, string Path)? _renameTarget;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitRenameVaultCommand))]
    public partial string VaultRenameDraft { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRenamingVault { get; set; }

    [ObservableProperty]
    public partial string? VaultRenameError { get; set; }

    /// <summary>Pedido de foco no campo do nome (a View abre o teclado e seleciona o texto).</summary>
    public event EventHandler? VaultRenameFocusRequested;

    [RelayCommand]
    private void StartRenameVault(OpenVault vault)
    {
        var loc = vault.Location;
        BeginRename(loc.Provider.ProviderId, loc.Path, vault.DisplayName);
    }

    [RelayCommand]
    private void StartRenameRecent(RecentVault recent) =>
        BeginRename(recent.ProviderId, recent.Path, recent.DisplayName);

    private void BeginRename(string providerId, string path, string current)
    {
        _renameTarget = (providerId, path);
        VaultRenameDraft = current;
        VaultRenameError = null;
        IsRenamingVault = true;
        VaultRenameFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanCommitRenameVault() => !string.IsNullOrWhiteSpace(VaultRenameDraft);

    [RelayCommand(CanExecute = nameof(CanCommitRenameVault))]
    private void CommitRenameVault()
    {
        if (_renameTarget is not { } target) return;
        string name;
        try
        {
            name = VaultManager.NormalizeDisplayName(VaultRenameDraft);
        }
        catch (ArgumentException ex)
        {
            VaultRenameError = ex.Message.Split(" (Parameter")[0];
            return;
        }

        if (Vaults.FirstOrDefault(v => v.Location.Provider.ProviderId == target.ProviderId && v.Location.Path == target.Path)
            is { } open)
        {
            _vaults.Rename(open.Id, name);
            RebuildVaultFilters(); // chips e caminho "banco › pasta" usam o nome
            RefreshEntries();
        }
        try
        {
            ReplaceRecent(_services.Recent.Rename(target.ProviderId, target.Path, name));
        }
        catch (IOException)
        {
            // Sem gravar a lista de recentes o novo nome vale só até fechar o banco.
        }
        RefreshRecentEntries();
        CancelRenameVault();
        StatusMessage = $"Banco renomeado para “{name}”.";
    }

    [RelayCommand]
    private void CancelRenameVault()
    {
        IsRenamingVault = false;
        _renameTarget = null;
        VaultRenameDraft = "";
        VaultRenameError = null;
    }
}
