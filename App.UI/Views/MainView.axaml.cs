using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Kavra.Services;
using Kavra.ViewModels;

namespace Kavra.Views;

public partial class MainView : UserControl
{
    private TopLevel? _topLevel;

    public MainView()
    {
        InitializeComponent();
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.F, KeyModifiers.Control),
            Command = new ActionCommand(FocusSearch),
        });
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (Vm is { } vm && _topLevel is not null)
        {
            vm.Ui = new AvaloniaUiServices(_topLevel);
            // Botão/gesto voltar do Android: navega dentro do app antes de sair.
            _topLevel.BackRequested += OnBackRequested;
        }
        if (Vm is { } renameVm)
            renameVm.VaultRenameFocusRequested += OnVaultRenameFocusRequested;
        if (Vm is { } resumeVm)
        {
            _resumeVm = resumeVm;
            resumeVm.ResumedFromBackground += OnResumedFromBackground;
        }
        // Android 15+ (edge-to-edge): o teclado não encolhe mais a janela; o app reserva o espaço.
        if (_topLevel?.InputPane is { } pane)
        {
            pane.StateChanged += OnInputPaneChanged;
        }
    }

    // Renomear banco: foco no nome (abre o teclado no celular) com o texto todo selecionado.
    private void OnVaultRenameFocusRequested(object? sender, System.EventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            VaultRenameBox.Focus();
            VaultRenameBox.SelectAll();
        }, Avalonia.Threading.DispatcherPriority.Background);

    private void OnInputPaneChanged(object? sender, Avalonia.Controls.Platform.InputPaneStateEventArgs e)
    {
        var open = e.NewState == Avalonia.Controls.Platform.InputPaneState.Open;
        _keyboardOpen = open;
        // A área segura já inclui a barra de gestos, que fica por baixo do teclado: desconta para não sobrar espaço.
        var safeBottom = _topLevel?.InsetsManager?.SafeAreaPadding.Bottom ?? 0;
        Root.Margin = new Thickness(0, 0, 0, open ? System.Math.Max(0, e.EndRect.Height - safeBottom) : 0);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_resumeVm is not null) _resumeVm.ResumedFromBackground -= OnResumedFromBackground;
        if (Vm is { } renameVm) renameVm.VaultRenameFocusRequested -= OnVaultRenameFocusRequested;
        _resumeVm = null;
        if (_topLevel?.InputPane is { } pane) pane.StateChanged -= OnInputPaneChanged;
        if (_topLevel is not null) _topLevel.BackRequested -= OnBackRequested;
        base.OnDetachedFromVisualTree(e);
    }

    private bool _keyboardOpen;
    private MainViewModel? _resumeVm;

    /// <summary>
    /// Voltou do segundo plano: invalida medida e desenho de toda a árvore, duas vezes (a superfície do Android pode
    /// ainda não estar pronta na primeira). Sem isso a lista virtualizada podia ficar com itens sobrepostos.
    /// </summary>
    private void OnResumedFromBackground(object? sender, System.EventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(Relayout, Avalonia.Threading.DispatcherPriority.Background);
        Avalonia.Threading.DispatcherTimer.RunOnce(Relayout, System.TimeSpan.FromMilliseconds(250));
    }

    private void Relayout()
    {
        foreach (var v in this.GetVisualDescendants().Prepend(this))
        {
            if (v is Avalonia.Layout.Layoutable l)
            {
                l.InvalidateMeasure();
                l.InvalidateArrange();
            }
            if (v is Visual vis) vis.InvalidateVisual();
        }
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        // Teclado aberto: "voltar" só o fecha (tirando o foco do campo), como em qualquer app, sem sair da tela.
        if (_keyboardOpen)
        {
            Root.Focusable = true;
            Root.Focus(); // tira o foco do campo de texto: o teclado virtual fecha
            e.Handled = true;
            return;
        }
        if (Vm?.GoBack() == true) e.Handled = true;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Vm?.UpdateWidth(e.NewSize.Width);
    }

    private void FocusSearch()
    {
        var search = this.GetVisualDescendants().OfType<EntriesView>().FirstOrDefault(v => v.IsEffectivelyVisible);
        search?.FocusSearch();
    }

    private sealed class ActionCommand(System.Action action) : System.Windows.Input.ICommand
    {
        public event System.EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
