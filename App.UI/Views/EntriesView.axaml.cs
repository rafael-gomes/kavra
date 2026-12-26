using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Kavra.ViewModels;

namespace Kavra.Views;

public partial class EntriesView : UserControl
{
    public EntriesView()
    {
        InitializeComponent();
        FolderList.ContainerPrepared += OnFolderContainerPrepared;
        FolderList.ContainerClearing += (_, e) => e.Container.Classes.Set("plain", false);
        FolderList.SizeChanged += (_, e) => UpdateFolderColumns(e.NewSize.Width);
        // Toque longo (toque) ou clique direito (mouse) num cartão de pasta abre as ações dela.
        FolderList.AddHandler(ContextRequestedEvent, OnFolderContextRequested);
    }

    public void FocusSearch() => SearchBox.Focus();

    private void UpdateFolderColumns(double listWidth)
    {
        // Margens: 12 à esquerda e 4 à direita da linha (+ 8 de respiro de cada cartão, já contados na largura mínima).
        if (DataContext is MainViewModel vm && listWidth > 0) vm.SetFolderListWidth(listWidth - 16 + 8);
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        UpdateFolderColumns(FolderList.Bounds.Width);
    }

    // Só entradas são selecionáveis; a grade de pastas e o aviso de pasta vazia ficam sem cartão nem realce.
    private static void OnFolderContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        e.Container.Classes.Set("plain", e.Container.DataContext is not Vault.Core.EntryRef);

    private void OnFolderContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Source is not Avalonia.StyledElement { DataContext: FolderCell cell }) return;
        cell.Node.ToggleActionsCommand.Execute(null);
        e.Handled = true;
    }
}
