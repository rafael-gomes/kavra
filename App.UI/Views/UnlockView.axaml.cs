using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Kavra.ViewModels;

namespace Kavra.Views;

public partial class UnlockView : UserControl
{
    private MainViewModel? _vm;

    public UnlockView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PasswordFocusRequested -= OnFocusRequested;
        _vm = DataContext as MainViewModel;
        if (_vm is not null) _vm.PasswordFocusRequested += OnFocusRequested;
    }

    // Foco na senha quando o ViewModel pede (no celular isso abre o teclado). Espera a tela ficar visível.
    private void OnFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEffectivelyVisible) PasswordBox.Focus();
        }, DispatcherPriority.Background);
}
