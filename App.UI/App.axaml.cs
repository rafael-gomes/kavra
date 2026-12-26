using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Kavra.ViewModels;
using Kavra.Views;

namespace Kavra;

public partial class App : Application
{
#if DEBUG
    private static bool s_devToolsAttached;
#endif

    private static MainViewModel? s_sharedViewModel;

    /// <summary>ViewModel único do processo nas plataformas de "view única" (Android).</summary>
    public static MainViewModel SharedViewModel => s_sharedViewModel ??= new MainViewModel();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        // Só uma vez por processo (os testes headless inicializam o App várias vezes).
        if (!s_devToolsAttached)
        {
            s_devToolsAttached = true;
            this.AttachDeveloperTools();
        }
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Kavra.Controls.PrimarySelectionGuard.Install(); // selecionar com o mouse não copia (Linux)
        Kavra.Controls.Motion.Apply(); // animações: conforme a opção salva e o "remover animações" do sistema
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel();
            desktop.MainWindow = new MainWindow { DataContext = vm };

            _ = vm.StartAutoTypeHotkeyAsync(); // atalho global do auto-type (se a plataforma tiver)
            vm.ApplyBrowserIntegration(); // servidor local da extensão do navegador (se estiver ligado)

            // Ao sair: fecha os bancos e limpa a área de transferência se ela tiver algo nosso.
            var cleaned = false;
            desktop.ShutdownRequested += async (_, e) =>
            {
                if (cleaned) return;
                e.Cancel = true;
                cleaned = true;
                vm.DisposeAutoType();
                vm.DisposeBrowserIntegration();
                await vm.LockAllCommand.ExecuteAsync(null);
                desktop.Shutdown();
            };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            // Android recria a Activity (girar a tela, voltar do navegador...): o ViewModel — com os
            // bancos abertos — precisa sobreviver, então é um só por processo.
            singleViewFactoryApplicationLifetime.MainViewFactory = () => new MainView { DataContext = SharedViewModel };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView { DataContext = SharedViewModel };
        }

        // App voltou ao primeiro plano (ex.: depois de autorizar o Dropbox no navegador).
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
        {
            activatable.Activated += async (_, _) =>
            {
                if (s_sharedViewModel is not { } vm) return;
                vm.OnAppActivatedForeground(); // ficou tempo demais em segundo plano: bloqueia
                vm.NotifyResumedFromBackground(); // as Views refazem o layout (evita lista quebrada no Android)
                await vm.OnAppActivatedAsync();
            };
            activatable.Deactivated += (_, _) => s_sharedViewModel?.OnAppDeactivated();
        }

        base.OnFrameworkInitializationCompleted();
    }
}