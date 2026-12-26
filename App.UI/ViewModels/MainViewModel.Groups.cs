using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>
/// Um grupo na tela: linha da árvore (desktop), pasta na lista, ou o grupo atual no topo da lista. Carrega os
/// comandos de gerenciamento (novo subgrupo, renomear, mover, excluir) para funcionarem onde quer que apareça.
/// </summary>
public sealed partial class GroupNode(MainViewModel owner, OpenVault vault, GroupInfo info, bool hasChildren)
    : ObservableObject
{
    public OpenVault Vault { get; } = vault;
    public GroupInfo Info { get; } = info;
    public string Id { get; } = info.Id;
    public string Path { get; } = info.Path;
    public int Depth { get; } = info.Depth;
    public bool IsRoot => Depth == 0;
    public bool HasChildren { get; } = hasChildren;

    /// <summary>Subpastas diretas (para o "N entradas · M sub" do cartão da pasta).</summary>
    public int SubCount { get; init; }

    /// <summary>"3 entradas · 2 sub" no mini-cartão da pasta.</summary>
    public string CountsText => (EntryCount == 1 ? "1 entrada" : $"{EntryCount} entradas") + (SubCount > 0 ? $" · {SubCount} sub" : "");

    /// <summary>Lista plana (resultado do filtro): sem recuo e com o caminho embaixo do nome.</summary>
    public bool IsFlat { get; init; }
    public double Indent => IsFlat ? 0 : Depth * 20;
    public string? Subtitle => IsFlat ? Path : null;

    /// <summary>A raiz mostra o nome do banco (é o que o usuário reconhece).</summary>
    public string Display => IsRoot ? Vault.DisplayName : Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Name { get; set; } = info.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountsText))]
    public partial int EntryCount { get; set; } = info.EntryCount;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Linha trocada por um campo de texto para renomear.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisplaying))]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial string NameDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisplaying))]
    public partial bool IsConfirmingDelete { get; set; }

    /// <summary>Linha de ações (novo subgrupo, renomear, mover, excluir) aberta pelo botão ⋮.</summary>
    [ObservableProperty]
    public partial bool IsActionsOpen { get; set; }

    public bool IsDisplaying => !IsRenaming && !IsConfirmingDelete;

    /// <summary>Pasta recém-criada que ainda está recebendo o nome (a mensagem final é "criada", não "renomeada").</summary>
    public bool IsNew { get; set; }

    [RelayCommand] private void Select() => owner.SelectGroup(this);
    [RelayCommand] private void ToggleExpanded() => owner.ToggleGroupExpanded(this);
    [RelayCommand] private void ToggleActions() => IsActionsOpen = !IsActionsOpen;
    [RelayCommand] private Task NewSubgroup() => owner.NewSubgroupAsync(this);
    [RelayCommand] private void Move() => owner.StartMoveGroup(this);
    [RelayCommand] private void ChangeIcon() => owner.OpenGroupIconPicker(this);

    [RelayCommand]
    private void StartRename()
    {
        NameDraft = Name;
        IsActionsOpen = false;
        IsRenaming = true;
    }

    [RelayCommand] private Task CommitRename() => owner.CommitRenameAsync(this);
    [RelayCommand] private void CancelRename() { IsRenaming = false; IsNew = false; }

    [RelayCommand]
    private void AskDelete()
    {
        IsActionsOpen = false;
        IsConfirmingDelete = true;
    }

    [RelayCommand] private Task ConfirmDelete() => owner.DeleteGroupAsync(this);
    [RelayCommand] private void CancelDelete() => IsConfirmingDelete = false;
}

/// <summary>Grupo usado para filtrar a lista (a raiz = o banco inteiro).</summary>
public sealed record GroupFilterInfo(OpenVault Vault, string GroupId, string Path, bool IsRoot);

/// <summary>Um trecho do caminho "banco › Redes › Dev" (tocar leva até ele).</summary>
public sealed record Crumb(OpenVault Vault, string GroupId, string Name, bool IsCurrent, bool IsFirst);

/// <summary>
/// Navegação por grupos. Tocar num banco ou grupo "entra" nele: a lista mostra o caminho tocável, as subpastas
/// (com a contagem) e as entradas daquele nível — como uma pasta. Criar subgrupo, renomear, mover e excluir agem
/// no grupo em que você está ou na subpasta tocada, sem sair da lista. No desktop a árvore do painel esquerdo
/// (com filtro) aponta para o mesmo lugar. Escrever na busca procura em todos os grupos.
/// </summary>
public partial class MainViewModel
{
    // ---- Árvore (painel esquerdo do desktop) ---------------------------------------------------------

    public ObservableCollection<GroupNode> GroupRows { get; } = [];

    /// <summary>A árvore só aparece no layout expandido; no celular a navegação é pela própria lista.</summary>
    public bool ShowGroupTree => HasVaults && IsExpanded;

    /// <summary>Texto para achar um grupo na árvore (com 100 grupos, rolar não basta).</summary>
    [ObservableProperty]
    public partial string GroupTreeFilter { get; set; } = "";

    partial void OnGroupTreeFilterChanged(string value) => RebuildGroupTree();

    private readonly HashSet<(Guid Vault, string Group)> _expandedGroups = [];
    private readonly HashSet<Guid> _vaultsSeenInTree = [];
    private bool _settingFilterFromGroup;

    // ---- Local atual (pasta) -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupFilter), nameof(GroupFilterText), nameof(ShowFolderBar), nameof(ShowFlatList))]
    public partial GroupFilterInfo? GroupFilter { get; set; }

    /// <summary>Entradas dos subgrupos também (visão achatada do grupo). Desligado = só o que está direto na pasta.</summary>
    [ObservableProperty]
    public partial bool GroupIncludeSub { get; set; }

    partial void OnGroupIncludeSubChanged(bool value) => RefreshEntries();

    /// <summary>Estamos dentro de um banco/grupo (modo pastas).</summary>
    public bool HasGroupFilter => GroupFilter is not null;

    public string GroupFilterText => GroupFilter?.Path ?? "";

    /// <summary>Caminho, subpastas e ações do grupo atual: escondidos enquanto há texto na busca (a busca é global).</summary>
    public bool ShowFolderBar => GroupFilter is not null && string.IsNullOrEmpty(SearchText);

    /// <summary>Lista normal (todas as entradas); no modo pastas ela mostra só as entradas do nível atual.</summary>
    public bool ShowFlatList => !ShowFolderBar;

    public ObservableCollection<Crumb> Crumbs { get; } = [];
    public ObservableCollection<GroupNode> FolderRows { get; } = [];
    public bool HasFolderRows => FolderRows.Count > 0;

    /// <summary>O grupo em que estamos, com os comandos de gerenciamento (⋮ no topo da lista).</summary>
    [ObservableProperty]
    public partial GroupNode? CurrentGroup { get; set; }

    /// <summary>Texto "3 pastas · 12 entradas" sob o caminho.</summary>
    [ObservableProperty]
    public partial string FolderSummary { get; set; } = "";

    /// <summary>Lista no modo "Pastas" (navegando por grupos) em vez de "Todas".</summary>
    public bool IsFolderMode => GroupFilter is not null;

    partial void OnGroupFilterChanged(GroupFilterInfo? value)
    {
        OnPropertyChanged(nameof(IsFolderMode));
        foreach (var row in GroupRows)
            row.IsSelected = value is not null && row.Vault.Id == value.Vault.Id && row.Id == value.GroupId;
        RebuildFolderRows();
        RefreshEntries();
    }

    private void NotifyFolderUi()
    {
        OnPropertyChanged(nameof(ShowFolderBar));
        OnPropertyChanged(nameof(ShowFlatList));
        OnPropertyChanged(nameof(ShowNoResults));
        OnPropertyChanged(nameof(ShowFolderEmpty));
    }

    /// <summary>Refaz as linhas da árvore e as pastas da lista (mantém expansão e local; some o que foi excluído).</summary>
    private void RebuildGroupTree()
    {
        GroupRows.Clear();
        var validFilter = false;
        var filter = GroupTreeFilter.Trim();
        foreach (var vault in Vaults)
        {
            var infos = _vaults.GetGroups(vault.Id);
            if (_vaultsSeenInTree.Add(vault.Id) && infos.Count > 0) _expandedGroups.Add((vault.Id, infos[0].Id));

            var skipDeeperThan = int.MaxValue;
            for (int i = 0; i < infos.Count; i++)
            {
                var info = infos[i];
                if (GroupFilter is { } f && f.Vault.Id == vault.Id && f.GroupId == info.Id)
                {
                    validFilter = true;
                    if (f.Path != info.Path) GroupFilter = f with { Path = info.Path }; // renomeado/movido
                }

                if (filter.Length > 0)
                {
                    // Com filtro: lista plana só dos grupos cujo nome casa, cada um com o caminho embaixo.
                    var shown = vault.DisplayName.Contains(filter, StringComparison.CurrentCultureIgnoreCase) && info.Depth == 0
                                || info.Depth > 0 && info.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
                    if (!shown) continue;
                    GroupRows.Add(new GroupNode(this, vault, info, false)
                    {
                        IsFlat = true,
                        IsSelected = GroupFilter is { } gf && gf.Vault.Id == vault.Id && gf.GroupId == info.Id,
                    });
                    continue;
                }

                if (info.Depth > skipDeeperThan) continue; // dentro de um grupo recolhido
                skipDeeperThan = int.MaxValue;

                var hasChildren = i + 1 < infos.Count && infos[i + 1].Depth > info.Depth;
                var expanded = hasChildren && _expandedGroups.Contains((vault.Id, info.Id));
                if (hasChildren && !expanded) skipDeeperThan = info.Depth;
                GroupRows.Add(new GroupNode(this, vault, info, hasChildren)
                {
                    IsExpanded = expanded,
                    IsSelected = GroupFilter is { } g && g.Vault.Id == vault.Id && g.GroupId == info.Id,
                });
            }
        }
        if (GroupFilter is not null && !validFilter) GroupFilter = null; // grupo excluído ou banco fechado
        else RebuildFolderRows();
        OnPropertyChanged(nameof(ShowGroupTree));
    }

    /// <summary>
    /// <see cref="RebuildGroupTree"/> para quando a mudança não veio do usuário (sincronização): mantém o nome que ele está
    /// digitando e a confirmação de exclusão que ele abriu.
    /// </summary>
    private void RebuildGroupTreeKeepingEdits()
    {
        // No desktop a mesma pasta aparece na lista e na árvore, cada uma com o seu campo: guarda cada lugar separadamente.
        IEnumerable<(string Place, GroupNode Node)> Nodes() => FolderRows.Select(n => ("lista", n))
            .Concat(GroupRows.Select(n => ("árvore", n)))
            .Concat(CurrentGroup is { } c ? [("atual", c)] : []);
        var editing = Nodes().Where(x => !x.Node.IsDisplaying).ToList();
        RebuildGroupTree();
        foreach (var (place, old) in editing)
        {
            var node = Nodes().FirstOrDefault(x => x.Place == place && x.Node.Vault.Id == old.Vault.Id && x.Node.Id == old.Id).Node;
            if (node is null) continue; // a pasta foi excluída no outro aparelho
            node.NameDraft = old.NameDraft;
            node.IsNew = old.IsNew;
            node.IsRenaming = old.IsRenaming;
            node.IsConfirmingDelete = old.IsConfirmingDelete;
        }
    }

    /// <summary>Monta caminho, subpastas e o grupo atual a partir do local escolhido.</summary>
    private void RebuildFolderRows()
    {
        Crumbs.Clear();
        FolderRows.Clear();
        CurrentGroup = null;
        FolderSummary = "";
        if (GroupFilter is { } f && Vaults.FirstOrDefault(v => v.Id == f.Vault.Id) is { } vault)
        {
            var infos = _vaults.GetGroups(vault.Id);
            var idx = infos.ToList().FindIndex(g => g.Id == f.GroupId);
            if (idx >= 0)
            {
                var cur = infos[idx];
                // Caminho: sobe pelos ancestrais (o "pai" é o item anterior mais próximo com um nível a menos).
                var chain = new List<GroupInfo> { cur };
                for (int i = idx - 1, want = cur.Depth - 1; i >= 0 && want >= 0; i--)
                {
                    if (infos[i].Depth != want) continue;
                    chain.Insert(0, infos[i]);
                    want--;
                }
                foreach (var g in chain)
                    Crumbs.Add(new Crumb(vault, g.Id, g.Depth == 0 ? vault.DisplayName : g.Name, g.Id == cur.Id, g.Depth == 0));

                // Subpastas diretas: itens de nível+1 dentro da subárvore do grupo atual.
                for (int i = idx + 1; i < infos.Count && infos[i].Depth > cur.Depth; i++)
                {
                    if (infos[i].Depth != cur.Depth + 1) continue;
                    var hasChildren = i + 1 < infos.Count && infos[i + 1].Depth > infos[i].Depth;
                    var sub = 0;
                    for (int j = i + 1; j < infos.Count && infos[j].Depth > infos[i].Depth; j++)
                        if (infos[j].Depth == infos[i].Depth + 1) sub++;
                    FolderRows.Add(new GroupNode(this, vault, infos[i], hasChildren) { SubCount = sub });
                }
                CurrentGroup = new GroupNode(this, vault, cur, FolderRows.Count > 0) { IsSelected = true };
                FolderSummary = FolderRows.Count == 0 ? "" : FolderRows.Count == 1 ? "1 pasta" : $"{FolderRows.Count} pastas";
            }
        }
        OnPropertyChanged(nameof(HasFolderRows));
        OnPropertyChanged(nameof(ShowFolderEmpty));
        RebuildFolderList();
    }

    // ---- Entrar, subir, sair -----------------------------------------------------------------------

    private void SetLocation(OpenVault vault, GroupInfo info)
    {
        _settingFilterFromGroup = true;
        try
        {
            SelectedVaultFilter = VaultFilters.FirstOrDefault(f => f.VaultId == vault.Id) ?? SelectedVaultFilter;
        }
        finally
        {
            _settingFilterFromGroup = false;
        }
        SearchText = ""; // entrar numa pasta sai da busca
        GroupFilter = new GroupFilterInfo(vault, info.Id, info.Path, info.Depth == 0);
        IsVaultsPageOpen = false; // no celular, volta para a lista já na pasta
    }

    internal void SelectGroup(GroupNode node) =>
        SetLocation(node.Vault, _vaults.GetGroups(node.Vault.Id).First(g => g.Id == node.Id));

    /// <summary>Toque num banco aberto: entra na raiz dele (modo pastas).</summary>
    [RelayCommand]
    private void BrowseVault(OpenVault vault) =>
        SetLocation(vault, _vaults.GetGroups(vault.Id)[0]);

    /// <summary>Botão de pastas da lista: entra no banco do filtro atual (ou no primeiro aberto).</summary>
    [RelayCommand]
    private void BrowseFolders()
    {
        var vault = Vaults.FirstOrDefault(v => v.Id == SelectedVaultFilter?.VaultId) ?? Vaults.FirstOrDefault();
        if (vault is not null) BrowseVault(vault);
    }

    [RelayCommand]
    private void GoToCrumb(Crumb crumb) =>
        SetLocation(crumb.Vault, _vaults.GetGroups(crumb.Vault.Id).First(g => g.Id == crumb.GroupId));

    /// <summary>Sobe um nível; na raiz do banco, sai do modo pastas. false = não estava em nenhuma pasta.</summary>
    internal bool NavigateUp()
    {
        if (GroupFilter is not { } f) return false;
        var infos = _vaults.GetGroups(f.Vault.Id);
        var idx = infos.ToList().FindIndex(g => g.Id == f.GroupId);
        if (idx <= 0) { GroupFilter = null; return true; } // raiz (ou sumiu): sai
        for (int i = idx - 1; i >= 0; i--)
        {
            if (infos[i].Depth != infos[idx].Depth - 1) continue;
            SetLocation(f.Vault, infos[i]);
            return true;
        }
        GroupFilter = null;
        return true;
    }

    [RelayCommand]
    private void FolderUp() => NavigateUp();

    /// <summary>F2: renomear o grupo em que estamos (não vale para a raiz, que leva o nome do banco).</summary>
    [RelayCommand]
    private void RenameCurrentGroup()
    {
        if (CurrentGroup is { IsRoot: false } g && ShowFolderBar) g.StartRenameCommand.Execute(null);
    }

    [RelayCommand]
    private void ClearGroupFilter() => GroupFilter = null;

    /// <summary>Botão "Todas": sai das pastas e volta o filtro de banco para "Todos".</summary>
    [RelayCommand]
    private void ShowAllEntries()
    {
        GroupFilter = null;
        if (VaultFilters.Count > 0 && SelectedVaultFilter?.VaultId is not null) SelectedVaultFilter = VaultFilters[0];
    }

    internal void ToggleGroupExpanded(GroupNode node)
    {
        var key = (node.Vault.Id, node.Id);
        if (!_expandedGroups.Add(key)) _expandedGroups.Remove(key);
        RebuildGroupTree();
    }

    // ---- Gerenciar -----------------------------------------------------------------------------------

    internal async Task NewSubgroupAsync(GroupNode parent)
    {
        parent.IsActionsOpen = false;
        var id = _vaults.CreateGroup(parent.Vault.Id, "Novo grupo", parent.Id);
        _expandedGroups.Add((parent.Vault.Id, parent.Id));
        RebuildGroupTree();
        // Já abre o campo para dar o nome — na linha que está visível (pasta na lista e/ou árvore).
        foreach (var created in FolderRows.Concat(GroupRows).Where(r => r.Vault.Id == parent.Vault.Id && r.Id == id))
        {
            created.NameDraft = created.Name;
            created.IsNew = true;
            created.IsRenaming = true;
        }
        await SaveGroupChangeAsync(parent.Vault.Id, null, "Criando a pasta…");
    }

    internal async Task CommitRenameAsync(GroupNode node)
    {
        try
        {
            _vaults.RenameGroup(node.Vault.Id, node.Id, node.NameDraft);
        }
        catch (ArgumentException)
        {
            node.IsRenaming = false; // nome vazio: mantém o atual
            return;
        }
        node.IsRenaming = false;
        var wasNew = node.IsNew;
        node.IsNew = false;
        RebuildGroupTree();
        RefreshEntries();
        await SaveGroupChangeAsync(node.Vault.Id, wasNew
            ? $"Pasta “{node.NameDraft.Trim()}” criada."
            : $"Grupo renomeado para “{node.NameDraft.Trim()}”.",
            wasNew ? $"Criando “{node.NameDraft.Trim()}”…" : $"Renomeando para “{node.NameDraft.Trim()}”…");
    }

    internal async Task DeleteGroupAsync(GroupNode node)
    {
        node.IsConfirmingDelete = false;
        var name = node.Name;
        var infos = _vaults.GetGroups(node.Vault.Id);
        var subtree = SubtreeIds(infos, node.Id);
        // Se estamos dentro do grupo excluído, ficamos no pai dele (em vez de sair do modo pastas).
        string? fallback = GroupFilter is { } f && f.Vault.Id == node.Vault.Id && subtree.Contains(f.GroupId)
            ? ParentIdOf(infos, node.Id)
            : null;

        _vaults.DeleteGroup(node.Vault.Id, node.Id);
        if (fallback is not null) GroupFilter = null;
        RebuildGroupTree();
        if (fallback is not null && _vaults.GetGroups(node.Vault.Id).FirstOrDefault(g => g.Id == fallback) is { } parent)
            SetLocation(node.Vault, parent);
        RefreshEntries();
        await SaveGroupChangeAsync(node.Vault.Id, $"Grupo “{name}” movido para a lixeira.", $"Excluindo “{name}”…");
    }

    /// <summary>Escolher o novo "pai" do grupo num seletor com busca (sem os descendentes dele).</summary>
    internal void StartMoveGroup(GroupNode node)
    {
        node.IsActionsOpen = false;
        if (node.IsRoot) return;
        var infos = _vaults.GetGroups(node.Vault.Id);
        OpenGroupPicker($"Mover “{node.Name}” para…", node.Vault.Id, ParentIdOf(infos, node.Id),
            SubtreeIds(infos, node.Id), target => _ = MoveGroupAsync(node, target));
    }

    /// <summary>Para testes: abre o seletor de "mover grupo" para o nó.</summary>
    public void StartMoveGroupForTest(GroupNode node) => StartMoveGroup(node);

    private async Task MoveGroupAsync(GroupNode node, GroupInfo target)
    {
        try
        {
            _vaults.MoveGroup(node.Vault.Id, node.Id, target.Id);
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = ex.Message;
            return;
        }
        RebuildGroupTree(); // o filtro, se estava neste grupo, acompanha (o id é o mesmo; o caminho muda)
        RefreshEntries();
        await SaveGroupChangeAsync(node.Vault.Id, $"Grupo “{node.Name}” movido para “{target.Name}”.",
            $"Movendo “{node.Name}” para “{target.Name}”…");
    }

    private static HashSet<string> SubtreeIds(IReadOnlyList<GroupInfo> infos, string groupId)
    {
        var set = new HashSet<string>();
        var idx = infos.ToList().FindIndex(g => g.Id == groupId);
        if (idx < 0) return set;
        set.Add(groupId);
        for (int i = idx + 1; i < infos.Count && infos[i].Depth > infos[idx].Depth; i++) set.Add(infos[i].Id);
        return set;
    }

    private static string? ParentIdOf(IReadOnlyList<GroupInfo> infos, string groupId)
    {
        var idx = infos.ToList().FindIndex(g => g.Id == groupId);
        if (idx <= 0) return null;
        for (int i = idx - 1; i >= 0; i--)
            if (infos[i].Depth == infos[idx].Depth - 1) return infos[i].Id;
        return null;
    }

    private async Task SaveGroupChangeAsync(Guid vaultId, string? message, string working)
    {
        var report = await SaveVaultWithProgressAsync(vaultId, working);
        if (report.Failed) StatusMessage = $"Alterado.{report.Suffix}";
        else if (message is not null) StatusMessage = message + report.Suffix;
    }
}
