using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Kavra.Services;

namespace Kavra.Desktop.Installer;

/// <summary>
/// Instalador do Linux: o mesmo executável do Kavra, que ao ser aberto com o nome "Instalar-Kavra" (dois cliques) ou com
/// <c>--instalar</c> mostra um assistente em vez do app. Modo texto: <c>--instalar --silencioso [--atalho] [--iniciar]</c>
/// e <c>--desinstalar --silencioso</c>.
/// </summary>
internal static class LinuxInstallerEntry
{
    public static bool Wants(string[] args) =>
        OperatingSystem.IsLinux()
        && (args.Contains("--instalar") || args.Contains("--desinstalar")
            || Path.GetFileName(Environment.ProcessPath ?? "").StartsWith("instalar", StringComparison.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        if (args.Contains("--silencioso")) return RunSilent(args);
        AppBuilder.Configure<InstallerApp>().UsePlatformDetect().WithKavraFonts().LogToTrace()
            .StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static byte[] IconBytes()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Icon.png")
                      ?? throw new InvalidOperationException("Ícone não encontrado no executável.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static int RunSilent(string[] args)
    {
        var installer = LinuxInstaller.ForCurrentUser();
        try
        {
            if (args.Contains("--desinstalar"))
            {
                installer.Uninstall();
                Console.WriteLine("Kavra removido. Seus bancos e configurações foram mantidos.");
                return 0;
            }
            installer.Install(Environment.ProcessPath!, IconBytes(),
                new InstallOptions(args.Contains("--atalho"), args.Contains("--iniciar")));
            Console.WriteLine($"Kavra instalado em {installer.InstallDir}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine("Não foi possível instalar: " + ex.Message);
            return 1;
        }
    }
}

internal sealed class InstallerApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new InstallerWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>Assistente de uma tela: escolhas, instalar, concluir. Cores da marca (docs/identidade).</summary>
internal sealed class InstallerWindow : Window
{
    private static readonly IBrush Indigo = new SolidColorBrush(Color.Parse("#34308A"));
    private static readonly IBrush Noite = new SolidColorBrush(Color.Parse("#1A1847"));
    private static readonly IBrush Ambar = new SolidColorBrush(Color.Parse("#F5B83D"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#5F5D78"));

    private readonly LinuxInstaller _installer = LinuxInstaller.ForCurrentUser();
    private readonly CheckBox _shortcut = new() { Content = "Criar um atalho na área de trabalho", MinHeight = 36 };
    private readonly CheckBox _autostart = new() { Content = "Abrir o Kavra ao entrar na sessão", MinHeight = 36 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _primary = new() { MinHeight = 44, MinWidth = 140, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _remove = new() { Content = "Remover", MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _close = new() { Content = "Cancelar", MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel _options = new() { Spacing = 2 };
    private bool _done;

    public InstallerWindow()
    {
        Title = "Instalar o Kavra";
        Width = 520;
        Height = 470;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RequestedThemeVariant = ThemeVariant.Light;
        var icon = LinuxInstallerEntry.IconBytes();
        Icon = new WindowIcon(new MemoryStream(icon));

        var logo = new Image { Source = new Bitmap(new MemoryStream(icon)), Width = 64, Height = 64 };
        var header = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#34308A"), 0), new GradientStop(Color.Parse("#1A1847"), 1)],
            },
            Padding = new Thickness(24, 20),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 16,
                Children =
                {
                    logo,
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = "Kavra", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                            new TextBlock { Text = "O cofre de senhas que abre bancos KeePass.", Foreground = Ambar },
                        },
                    },
                },
            },
        };

        _options.Children.Add(new TextBlock
        {
            Text = "Será instalado só para o seu usuário, sem precisar de senha de administrador. Seus bancos e configurações não são alterados.",
            TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 0, 0, 8),
        });
        if (_installer.HasLegacyInstall)
            _options.Children.Add(new TextBlock
            {
                Text = "Encontrei uma versão antiga (MeuKeepass ou Kofre). Ela será substituída; seus dados continuam.",
                TextWrapping = TextWrapping.Wrap, Foreground = Indigo, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8),
            });
        _options.Children.Add(_shortcut);
        _options.Children.Add(_autostart);

        _primary.Content = _installer.IsInstalled ? "Atualizar" : "Instalar";
        _primary.Background = Indigo;
        _primary.Foreground = Brushes.White;
        _primary.Click += async (_, _) =>
        {
            if (_done) OpenApp(); else await InstallAsync();
        };
        _remove.IsVisible = _installer.IsInstalled;
        _remove.Click += async (_, _) => await RemoveAsync();
        _close.Click += (_, _) => Close();

        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(_remove, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(_close);
        right.Children.Add(_primary);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(_remove);
        buttons.Children.Add(right);

        var body = new DockPanel { Margin = new Thickness(24, 20, 24, 20), LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);
        var middle = new StackPanel { Spacing = 8 };
        middle.Children.Add(_options);
        middle.Children.Add(_status);
        body.Children.Add(middle);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(body);
        Content = root;
    }

    private async Task InstallAsync()
    {
        SetBusy("Instalando…");
        var options = new InstallOptions(_shortcut.IsChecked == true, _autostart.IsChecked == true);
        try
        {
            await Task.Run(() => _installer.Install(Environment.ProcessPath!, LinuxInstallerEntry.IconBytes(), options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Fail("Não foi possível instalar: " + ex.Message);
            return;
        }
        _options.IsVisible = false;
        _remove.IsVisible = false;
        _status.Foreground = Indigo;
        _status.FontWeight = FontWeight.SemiBold;
        _status.Text = "Pronto! O Kavra está no menu de aplicativos e no comando “kavra”.";
        _close.Content = "Fechar";
        _close.IsEnabled = true;
        _primary.Content = "Abrir o Kavra";
        _primary.IsEnabled = true;
        _done = true;
    }

    private void OpenApp()
    {
        try { Process.Start(new ProcessStartInfo(_installer.InstalledExe) { UseShellExecute = false }); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        Close();
    }

    private async Task RemoveAsync()
    {
        SetBusy("Removendo…");
        try
        {
            await Task.Run(_installer.Uninstall);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Não foi possível remover: " + ex.Message);
            return;
        }
        _options.IsVisible = false;
        _remove.IsVisible = false;
        _primary.IsVisible = false;
        _status.Foreground = Indigo;
        _status.Text = "Kavra removido. Seus bancos e configurações foram mantidos.";
        _close.Content = "Fechar";
        _close.IsEnabled = true;
    }

    private void SetBusy(string text)
    {
        _status.Foreground = Muted;
        _status.Text = text;
        _primary.IsEnabled = _remove.IsEnabled = _close.IsEnabled = false;
    }

    private void Fail(string text)
    {
        _status.Foreground = new SolidColorBrush(Color.Parse("#B3261E"));
        _status.Text = text;
        _primary.IsEnabled = _remove.IsEnabled = _close.IsEnabled = true;
    }
}
