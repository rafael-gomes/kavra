using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Uma pasta na grade do modo Pastas, com a decisão de mostrar ou não a linha de contagem.</summary>
public sealed record FolderCell(GroupNode Node, bool ShowCounts);

/// <summary>Uma linha da grade de pastas: N cartões lado a lado (a linha tem a altura do maior cartão).</summary>
public sealed record FolderGridRow(IReadOnlyList<FolderCell> Cells, int Columns);

/// <summary>Aviso de pasta vazia, como último item da lista.</summary>
public sealed record FolderEmptyItem
{
    public static FolderEmptyItem Instance { get; } = new();
}

/// <summary>
/// Lista única do modo Pastas: linhas da grade de pastas, depois as entradas do nível (e o aviso de pasta vazia).
/// Fica numa só lista virtualizada para que uma pasta com centenas de entradas não monte todas as linhas.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Largura mínima de um mini-cartão de pasta; abaixo de 2 × isso a grade cai para 1 coluna.</summary>
    public const double FolderCardMinWidth = 170;

    private const int MaxFolderColumns = 4;

    /// <summary>Itens do modo Pastas: <see cref="FolderGridRow"/>, <see cref="EntryRef"/> e <see cref="FolderEmptyItem"/>.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> FolderListItems { get; set; } = [];

    /// <summary>Colunas da grade de pastas (a view calcula pela largura útil; 2 por padrão).</summary>
    public int FolderColumns { get; private set; } = 2;

    /// <summary>A view informa a largura útil da lista (já sem as margens) para escolher o número de colunas.</summary>
    public void SetFolderListWidth(double width)
    {
        var columns = Math.Clamp((int)(width / FolderCardMinWidth), 1, MaxFolderColumns);
        if (columns == FolderColumns) return;
        FolderColumns = columns;
        RebuildFolderList();
    }

    /// <summary>
    /// Seleção da lista do modo Pastas. Só entradas podem ser selecionadas: tocar numa linha da grade não muda nada
    /// (a pasta abre pelo botão do cartão) e a seleção volta para a entrada atual.
    /// </summary>
    public object? SelectedFolderListItem
    {
        get => SelectedEntry;
        set
        {
            if (value is EntryRef entry) SelectedEntry = entry;
            else if (value is null && !_rebuildingFolderList) SelectedEntry = null;
            OnPropertyChanged(nameof(SelectedFolderListItem));
        }
    }

    // Trocar os itens faz o ListBox escrever "nada selecionado" por um instante; isso não é o usuário fechando a entrada
    // (zeraria o detalhe: senha revelada e código HOTP já gasto).
    private bool _rebuildingFolderList;

    private void RebuildFolderList()
    {
        if (GroupFilter is null)
        {
            FolderListItems = [];
            return;
        }

        var items = new List<object>(FolderRows.Count + Entries.Count + 1);
        var columns = FolderColumns;
        // Nome muito longo: a linha "N entradas · M sub" sai e o nome aparece inteiro (nunca é cortado).
        var longName = columns == 1 ? 60 : 30;
        for (int i = 0; i < FolderRows.Count; i += columns)
        {
            var cells = FolderRows.Skip(i).Take(columns)
                .Select(n => new FolderCell(n, n.Name.Length <= longName)).ToList();
            items.Add(new FolderGridRow(cells, columns));
        }
        items.AddRange(Entries);
        if (Entries.Count == 0 && FolderRows.Count == 0) items.Add(FolderEmptyItem.Instance);
        _rebuildingFolderList = true;
        try { FolderListItems = items; }
        finally { _rebuildingFolderList = false; }
        OnPropertyChanged(nameof(SelectedFolderListItem));
    }
}
