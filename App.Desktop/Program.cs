using System;
using System.Linq;
using Avalonia;
using Kavra.Desktop.Installer;
using Kavra.Desktop.AutoType;
using Kavra.Desktop.MacOS;
using Kavra.Services;

namespace Kavra.Desktop;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // "Instalar-Kavra" (dois cliques) ou --instalar: assistente de instalação do Linux no lugar do app.
        if (LinuxInstallerEntry.Wants(args)) return LinuxInstallerEntry.Run(args);

        // Host nativo da extensão do navegador: o navegador abre o Kavra com --native-host e fala por stdin/stdout.
        if (args.Contains("--native-host")) return NativeHostEntry.Run();

        PlatformHooks.Current = new PlatformHooks
        {
            CreateAutoType = DesktopAutoType.Create,
            CreateBrowserHost = () => NativeHostRegistration.ForCurrentUser().AsRegistrar(),
            CreateQuickUnlock = MacQuickUnlock.Create,
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithKavraFonts()
            .LogToTrace();
}
