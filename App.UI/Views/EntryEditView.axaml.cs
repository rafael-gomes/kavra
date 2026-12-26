using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Kavra.Views;

public partial class EntryEditView : UserControl
{
    public EntryEditView()
    {
        InitializeComponent();
        // Enter num campo de uma linha passa para o próximo (é o que a tecla "Próximo" do teclado virtual envia).
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Source is not TextBox { AcceptsReturn: false } box) return;
        if (TopLevel.GetTopLevel(box)?.FocusManager?.TryMoveFocus(NavigationDirection.Next) == true) e.Handled = true;
    }
}
