using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Kavra.ViewModels;

namespace Kavra.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Desktop: o evento de ativação do ciclo de vida só serve ao Android (ViewModel compartilhado); aqui é a
        // própria janela que avisa. Voltou ao foco: bloqueio automático + busca do que outro dispositivo gravou.
        Activated += (_, _) => (DataContext as MainViewModel)?.OnWindowActivated();
        Deactivated += (_, _) => (DataContext as MainViewModel)?.OnWindowDeactivated();

        // Reserva: confere os bancos de tempos em tempos mesmo sem mudança de foco.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        timer.Tick += (_, _) => (DataContext as MainViewModel)?.OnSyncTimerTick();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}
