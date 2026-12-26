using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Linha da lixeira. "Apagar de vez" pede confirmação na própria linha.</summary>
public sealed partial class RecycleBinRow(RecycleBinItem item) : ObservableObject
{
    public RecycleBinItem Item { get; } = item;
    public string Title => string.IsNullOrWhiteSpace(Item.Title) ? "(sem título)" : Item.Title;
    public string Detail => Item.Detail;
    public bool HasDetail => !string.IsNullOrWhiteSpace(Item.Detail);
    public bool IsGroup => Item.IsGroup;

    /// <summary>"Excluída em 08/12/2026 14:30 · estava em Pessoal / Trabalho".</summary>
    public string Origin =>
        $"Excluída em {Item.DeletedUtc.ToLocalTime():dd/MM/yyyy HH:mm} · estava em {Item.OriginalPath}";

    [ObservableProperty]
    public partial bool IsConfirmingDelete { get; set; }

    [RelayCommand]
    private void AskDelete() => IsConfirmingDelete = true;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;
}

/// <summary>Lixeira de um banco aberto.</summary>
public sealed partial class RecycleBinSection(OpenVault vault) : ObservableObject
{
    public OpenVault Vault { get; } = vault;
    public string Name => Vault.DisplayName;
    public ObservableCollection<RecycleBinRow> Rows { get; } = [];
    public string CountText => Rows.Count == 1 ? "1 item" : $"{Rows.Count} itens";

    [ObservableProperty]
    public partial bool IsConfirmingEmpty { get; set; }

    [RelayCommand]
    private void AskEmpty() => IsConfirmingEmpty = true;

    [RelayCommand]
    private void CancelEmpty() => IsConfirmingEmpty = false;

    internal void NotifyCount() => OnPropertyChanged(nameof(CountText));
}

/// <summary>
/// Lixeira: o que foi excluído (entradas e pastas) em cada banco aberto. Restaurar devolve à pasta de origem;
/// "Apagar de vez" e "Esvaziar" removem do arquivo e registram a exclusão para os outros aparelhos.
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty]
    public partial bool IsRecycleBinOpen { get; set; }

    public ObservableCollection<RecycleBinSection> RecycleBinSections { get; } = [];
    public bool RecycleBinIsEmpty => RecycleBinSections.Count == 0;

    public bool ShowRecycleBinPage => !IsExpanded && IsRecycleBinOpen;
    public bool ShowRecycleBinDialog => IsExpanded && IsRecycleBinOpen;

    partial void OnIsRecycleBinOpenChanged(bool value) => NotifyNavigation();

    [RelayCommand]
    private void OpenRecycleBin()
    {
        LoadRecycleBin();
        IsRecycleBinOpen = true;
    }

    [RelayCommand]
    private void CloseRecycleBin()
    {
        IsRecycleBinOpen = false;
        RecycleBinSections.Clear();
    }

    private void LoadRecycleBin()
    {
        RecycleBinSections.Clear();
        foreach (var vault in Vaults)
        {
            var items = _vaults.ListRecycleBin(vault.Id);
            if (items.Count == 0) continue;
            var section = new RecycleBinSection(vault);
            foreach (var i in items) section.Rows.Add(new RecycleBinRow(i));
            RecycleBinSections.Add(section);
        }
        OnPropertyChanged(nameof(RecycleBinIsEmpty));
    }

    [RelayCommand]
    private Task RestoreFromRecycleBin(RecycleBinRow row) =>
        RunWorkingAsync($"Restaurando “{row.Title}”…", () => RestoreFromRecycleBinCoreAsync(row));

    private async Task RestoreFromRecycleBinCoreAsync(RecycleBinRow row)
    {
        string path;
        try
        {
            path = _vaults.RestoreFromRecycleBin(row.Item.VaultId, row.Item.Id);
        }
        catch (KeyNotFoundException ex)
        {
            StatusMessage = ex.Message;
            LoadRecycleBin();
            return;
        }
        var report = await SaveVaultAsync(row.Item.VaultId);
        AfterRecycleBinChange();
        StatusMessage = $"“{row.Title}” restaurada em “{path}”.{report.Suffix}";
    }

    [RelayCommand]
    private Task DeleteFromRecycleBin(RecycleBinRow row) =>
        RunWorkingAsync($"Apagando “{row.Title}” de vez…", () => DeleteFromRecycleBinCoreAsync(row));

    private async Task DeleteFromRecycleBinCoreAsync(RecycleBinRow row)
    {
        try
        {
            _vaults.DeleteFromRecycleBin(row.Item.VaultId, row.Item.Id);
        }
        catch (KeyNotFoundException ex)
        {
            StatusMessage = ex.Message;
            LoadRecycleBin();
            return;
        }
        var report = await SaveVaultAsync(row.Item.VaultId);
        AfterRecycleBinChange();
        StatusMessage = $"“{row.Title}” apagada de vez.{report.Suffix}";
    }

    [RelayCommand]
    private Task EmptyRecycleBin(RecycleBinSection section) =>
        RunWorkingAsync($"Esvaziando a lixeira de “{section.Name}”…", () => EmptyRecycleBinCoreAsync(section));

    private async Task EmptyRecycleBinCoreAsync(RecycleBinSection section)
    {
        int n = _vaults.EmptyRecycleBin(section.Vault.Id);
        if (n == 0)
        {
            LoadRecycleBin();
            return;
        }
        var report = await SaveVaultAsync(section.Vault.Id);
        AfterRecycleBinChange();
        StatusMessage = $"Lixeira de “{section.Name}” esvaziada ({(n == 1 ? "1 item" : $"{n} itens")}).{report.Suffix}";
    }

    private void AfterRecycleBinChange()
    {
        if (IsRecycleBinOpen) LoadRecycleBin();
        RebuildGroupTree();
        RefreshEntries();
    }
}
