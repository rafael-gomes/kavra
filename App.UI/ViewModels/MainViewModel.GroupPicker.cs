using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Linha do seletor de grupo.</summary>
/// <param name="ShowPath">Mostra o caminho embaixo do nome (resultado de busca; sem recuo).</param>
public sealed record PickerItem(GroupInfo Group, bool IsCurrent, bool IsRecent, bool ShowPath, Guid VaultId = default)
{
    public string Name => Group.Depth == 0 ? Group.Path : Group.Name;
    public string Path => Group.Path;
    public double Indent => ShowPath || IsRecent ? 0 : Group.Depth * 16;
    public int EntryCount => Group.EntryCount;
}

/// <summary>Banco no 1º passo do seletor (copiar/mover com vários bancos abertos).</summary>
public sealed record PickerVault(OpenVault Vault, bool IsCurrent, string Detail)
{
    public string Name => Vault.DisplayName;
}

/// <summary>
/// Seletor de grupo com busca, usado para "mover grupo", "mover entrada" e escolher o grupo no formulário.
/// Substitui a caixa de seleção: com 100 grupos é preciso poder digitar para achar. Sem texto mostra os usados
/// há pouco e depois a árvore inteira; com texto, só o que casa (sem acento e sem diferenciar maiúsculas).
/// </summary>
public partial class MainViewModel
{
    private const int MaxRecentGroups = 5;

    /// <summary>Grupos escolhidos há pouco, o mais recente primeiro (de qualquer banco).</summary>
    private readonly List<(Guid VaultId, string GroupId)> _recentGroups = [];
    private IReadOnlyList<(Guid VaultId, GroupInfo Group)> _pickerSource = [];
    private HashSet<string> _pickerExcluded = [];
    private (Guid VaultId, string? GroupId) _pickerCurrent;
    private Action<Guid, GroupInfo>? _pickerAccepted;

    [ObservableProperty]
    public partial bool IsGroupPickerOpen { get; set; }

    [ObservableProperty]
    public partial string GroupPickerTitle { get; set; } = "";

    [ObservableProperty]
    public partial string GroupPickerQuery { get; set; } = "";

    /// <summary>Linha embaixo do título: "Escolha o banco" no 1º passo, o banco escolhido no 2º.</summary>
    [ObservableProperty]
    public partial string GroupPickerSubtitle { get; set; } = "";

    /// <summary>1º passo de copiar/mover com vários bancos: escolher o banco de destino antes da pasta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBackToPickerVaults), nameof(ShowGroupPickerEmpty))]
    public partial bool IsPickingVault { get; set; }

    /// <summary>O seletor começou pelo passo do banco (a seta volta a ele).</summary>
    private bool _pickerHasVaultStep;

    public bool CanGoBackToPickerVaults => _pickerHasVaultStep && !IsPickingVault;
    public bool HasGroupPickerSubtitle => GroupPickerSubtitle.Length > 0;

    partial void OnGroupPickerSubtitleChanged(string value) => OnPropertyChanged(nameof(HasGroupPickerSubtitle));

    public ObservableCollection<PickerVault> PickerVaults { get; } = [];
    public ObservableCollection<PickerItem> GroupPickerItems { get; } = [];
    public bool GroupPickerIsEmpty => GroupPickerItems.Count == 0;
    public bool ShowGroupPickerEmpty => GroupPickerIsEmpty && !IsPickingVault;

    public bool ShowGroupPickerPage => !IsExpanded && IsGroupPickerOpen;
    public bool ShowGroupPickerDialog => IsExpanded && IsGroupPickerOpen;

    partial void OnIsGroupPickerOpenChanged(bool value) => NotifyNavigation();
    partial void OnGroupPickerQueryChanged(string value) => RefreshGroupPicker();

    /// <summary>Abre o seletor para os grupos do banco. <paramref name="excluded"/> não aparecem (ex.: o próprio grupo e filhos).</summary>
    internal void OpenGroupPicker(string title, Guid vaultId, string? currentId, IEnumerable<string>? excluded,
        Action<GroupInfo> accepted) =>
        OpenPicker(title, vaultId, (vaultId, currentId), excluded, (_, g) => accepted(g));

    /// <summary>
    /// Copiar/mover: com vários bancos abertos, primeiro escolhe o banco de destino (o atual vem primeiro) e depois
    /// a pasta dele; com um banco só, vai direto às pastas.
    /// </summary>
    internal void OpenVaultThenGroupPicker(string title, Guid currentVaultId, string? currentId,
        Action<Guid, GroupInfo> accepted)
    {
        if (Vaults.Count <= 1)
        {
            OpenPicker(title, currentVaultId, (currentVaultId, currentId), null, accepted);
            return;
        }
        PickerVaults.Clear();
        foreach (var v in Vaults.OrderByDescending(v => v.Id == currentVaultId))
        {
            int folders = Math.Max(0, _vaults.GetGroups(v.Id).Count - 1);
            var detail = folders == 0 ? "Sem pastas" : folders == 1 ? "1 pasta" : $"{folders} pastas";
            PickerVaults.Add(new PickerVault(v, v.Id == currentVaultId,
                v.Id == currentVaultId ? $"Banco atual · {detail}" : detail));
        }
        _pickerSource = [];
        _pickerExcluded = [];
        _pickerCurrent = (currentVaultId, currentId);
        _pickerAccepted = accepted;
        _pickerHasVaultStep = true;
        GroupPickerTitle = title;
        GroupPickerSubtitle = "Escolha o banco";
        GroupPickerQuery = "";
        GroupPickerItems.Clear();
        IsPickingVault = true;
        IsGroupPickerOpen = true;
    }

    private void OpenPicker(string title, Guid vaultId, (Guid, string?) current,
        IEnumerable<string>? excluded, Action<Guid, GroupInfo> accepted)
    {
        _pickerHasVaultStep = false;
        IsPickingVault = false;
        _pickerSource = _vaults.GetGroups(vaultId).Select(g => (vaultId, g)).ToList();
        _pickerExcluded = excluded?.ToHashSet() ?? [];
        _pickerCurrent = current;
        _pickerAccepted = accepted;
        GroupPickerTitle = title;
        GroupPickerSubtitle = "";
        GroupPickerQuery = "";
        OnPropertyChanged(nameof(CanGoBackToPickerVaults));
        RefreshGroupPicker();
        IsGroupPickerOpen = true;
    }

    /// <summary>1º passo → 2º: mostra as pastas do banco escolhido.</summary>
    [RelayCommand]
    private void PickVault(PickerVault item)
    {
        _pickerSource = _vaults.GetGroups(item.Vault.Id).Select(g => (item.Vault.Id, g)).ToList();
        GroupPickerSubtitle = item.IsCurrent ? $"{item.Name} (banco atual)" : item.Name;
        GroupPickerQuery = "";
        IsPickingVault = false;
        RefreshGroupPicker();
    }

    /// <summary>Seta do 2º passo: volta à lista de bancos sem cancelar.</summary>
    [RelayCommand]
    private void BackToPickerVaults()
    {
        if (!_pickerHasVaultStep) return;
        GroupPickerQuery = "";
        GroupPickerItems.Clear();
        GroupPickerSubtitle = "Escolha o banco";
        IsPickingVault = true;
    }

    private void RefreshGroupPicker()
    {
        GroupPickerItems.Clear();
        if (IsPickingVault) return;
        var candidates = _pickerSource.Where(c => !_pickerExcluded.Contains(c.Group.Id)).ToList();
        bool IsCurrent((Guid VaultId, GroupInfo Group) c) =>
            c.VaultId == _pickerCurrent.VaultId && c.Group.Id == _pickerCurrent.GroupId;
        PickerItem Item((Guid VaultId, GroupInfo Group) c, bool recent, bool showPath) =>
            new(c.Group, IsCurrent(c), recent, showPath, c.VaultId);

        var q = GroupPickerQuery.Trim();
        if (q.Length > 0)
        {
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            // Primeiro os que têm o texto no NOME; depois os que só têm no caminho (filhos do grupo digitado).
            bool NameMatches(GroupInfo g) => cmp.IndexOf(g.Depth == 0 ? g.Path : g.Name, q, loose) >= 0;
            foreach (var c in candidates.Where(c => NameMatches(c.Group)).Concat(candidates.Where(c =>
                         !NameMatches(c.Group) && cmp.IndexOf(c.Group.Path, q, loose) >= 0)))
                GroupPickerItems.Add(Item(c, false, showPath: true));
        }
        else
        {
            int shown = 0;
            foreach (var (vaultId, groupId) in _recentGroups)
            {
                if (shown == MaxRecentGroups) break;
                if (candidates.FirstOrDefault(c => c.VaultId == vaultId && c.Group.Id == groupId) is { Group: not null } r)
                {
                    GroupPickerItems.Add(Item(r, true, showPath: true));
                    shown++;
                }
            }
            foreach (var c in candidates)
                GroupPickerItems.Add(Item(c, false, showPath: false));
        }
        OnPropertyChanged(nameof(GroupPickerIsEmpty));
        OnPropertyChanged(nameof(ShowGroupPickerEmpty));
    }

    [RelayCommand]
    private void PickGroup(PickerItem item)
    {
        var accepted = _pickerAccepted;
        var key = (item.VaultId, item.Group.Id);
        _recentGroups.Remove(key);
        _recentGroups.Insert(0, key);
        if (_recentGroups.Count > 4 * MaxRecentGroups) _recentGroups.RemoveRange(4 * MaxRecentGroups, _recentGroups.Count - 4 * MaxRecentGroups);
        CloseGroupPicker();
        accepted?.Invoke(item.VaultId, item.Group);
    }

    [RelayCommand]
    private void CloseGroupPicker()
    {
        IsGroupPickerOpen = false;
        _pickerAccepted = null;
        _pickerHasVaultStep = false;
        IsPickingVault = false;
        OnPropertyChanged(nameof(CanGoBackToPickerVaults));
        PickerVaults.Clear();
        GroupPickerQuery = "";
    }

    // ---- Quem usa o seletor ------------------------------------------------------------------------

    /// <summary>Formulário da entrada: o campo "Grupo" abre o seletor.</summary>
    [RelayCommand]
    private void ChooseEditGroup()
    {
        if (EditVault is null) return;
        OpenGroupPicker("Grupo da entrada", EditVault.Id, EditGroup?.Id, null,
            g => EditGroup = EditGroups.FirstOrDefault(x => x.Id == g.Id) ?? EditGroup);
    }

    /// <summary>
    /// Detalhe da entrada: "Mover" leva a entrada para outro grupo sem abrir o formulário. O seletor mostra os
    /// bancos abertos e depois as pastas do escolhido: em outro banco, a entrada é copiada (sem histórico) e a original vai
    /// para a lixeira do banco de origem.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveSelectedEntry()
    {
        if (SelectedEntry is not { } entry) return;
        var current = _vaults.GetDetails(entry).GroupId;
        OpenVaultThenGroupPicker($"Mover “{entry.Title}” para…", entry.VaultId, current,
            (vaultId, g) => _ = RunWorkingAsync($"Movendo “{entry.Title}” para “{g.Path}”…",
                () => MoveEntryToGroupAsync(entry, vaultId, g)));
    }

    /// <summary>Detalhe da entrada: cria uma cópia (sem histórico) em qualquer grupo de qualquer banco aberto.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopySelectedEntryTo()
    {
        if (SelectedEntry is not { } entry) return;
        var current = _vaults.GetDetails(entry).GroupId;
        OpenVaultThenGroupPicker($"Copiar “{entry.Title}” para…", entry.VaultId, current,
            (vaultId, g) => _ = RunWorkingAsync($"Copiando “{entry.Title}” para “{g.Path}”…",
                () => CopyEntryToGroupAsync(entry, vaultId, g)));
    }

    private async Task MoveEntryToGroupAsync(EntryRef entry, Guid vaultId, GroupInfo target)
    {
        if (vaultId != entry.VaultId)
        {
            await MoveEntryToOtherVaultAsync(entry, vaultId, target);
            return;
        }
        try
        {
            if (_vaults.MoveEntries([entry], target.Id) == 0) return; // já estava lá
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = ex.Message;
            return;
        }
        var report = await SaveVaultAsync(entry.VaultId);
        AfterEntryTransfer(entry.VaultId, entry.EntryId);
        StatusMessage = $"“{entry.Title}” movida para “{target.Name}”.{report.Suffix}";
    }

    private async Task CopyEntryToGroupAsync(EntryRef entry, Guid vaultId, GroupInfo target)
    {
        EntryRef copy;
        try
        {
            copy = _vaults.CopyEntry(entry, vaultId, target.Id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            StatusMessage = ex.Message;
            return;
        }
        var report = await SaveVaultAsync(vaultId);
        AfterEntryTransfer(copy.VaultId, copy.EntryId);
        StatusMessage = $"Cópia de “{entry.Title}” criada em “{target.Path}”.{report.Suffix}";
    }

    /// <summary>
    /// Mover entre bancos: copia, grava o DESTINO e só então manda a original para a lixeira da origem e grava a
    /// origem. Se o destino não puder ser gravado, a original fica onde estava (nunca se perde a entrada).
    /// </summary>
    private async Task MoveEntryToOtherVaultAsync(EntryRef entry, Guid vaultId, GroupInfo target)
    {
        EntryRef copy;
        try
        {
            copy = _vaults.CopyEntry(entry, vaultId, target.Id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            StatusMessage = ex.Message;
            return;
        }
        WorkingMessage = $"Gravando “{entry.Title}” em “{target.Path}”…";
        var saved = await SaveVaultAsync(vaultId);
        if (saved.Failed)
        {
            AfterEntryTransfer(entry.VaultId, entry.EntryId);
            StatusMessage = $"Não foi possível gravar “{target.Path}”: {saved.Error} A cópia ficou só na memória " +
                            $"e a original continua em “{entry.VaultName}”.";
            return;
        }
        try
        {
            _vaults.DeleteEntry(entry);
        }
        catch (KeyNotFoundException)
        {
            // A original sumiu enquanto isso (sincronização): a cópia já está gravada no destino.
        }
        WorkingMessage = $"Tirando “{entry.Title}” de “{entry.VaultName}” (vai para a lixeira)…";
        var source = await SaveVaultAsync(entry.VaultId);
        AfterEntryTransfer(copy.VaultId, copy.EntryId);
        StatusMessage = $"“{entry.Title}” movida para “{target.Path}”; a original foi para a lixeira de " +
                        $"“{entry.VaultName}”.{saved.Suffix}{source.Suffix}";
    }

    /// <summary>
    /// Roda um trabalho que grava banco mostrando o aviso com barra de progresso até terminar. Ignora um segundo
    /// pedido enquanto o primeiro não acaba (toque duplo).
    /// </summary>
    private async Task RunWorkingAsync(string message, Func<Task> work)
    {
        if (IsWorking) return;
        WorkingMessage = message;
        try
        {
            await work();
        }
        finally
        {
            WorkingMessage = null;
        }
    }

    /// <summary>Depois de mover/copiar: refaz a lista e seleciona a entrada indicada, se ela ainda aparece.</summary>
    private void AfterEntryTransfer(Guid vaultId, string entryId)
    {
        RebuildGroupTree();
        RefreshEntries();
        SelectedEntry = Entries.FirstOrDefault(e => e.VaultId == vaultId && e.EntryId == entryId);
        RefreshDetail();
    }
}
