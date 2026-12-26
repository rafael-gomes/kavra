using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kavra.Services;
using Kavra.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Vault.Core;
using Vault.Storage.Local;

namespace App.UI.Tests;

public sealed class ResumeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-resume-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [AvaloniaFact]
    public void Voltar_do_segundo_plano_refaz_o_layout_sem_quebrar_a_tela()
    {
        var services = new AppServices(new VaultManager(), new LocalFileStorageProvider(), null,
            new RecentVaultsStore(Path.Combine(_dir, "recent.json")), new FakeTimeProvider(),
            (_, _) => Task.FromException<Uri>(new NotSupportedException()), true,
            SettingsStore: new UserSettingsStore(Path.Combine(_dir, "settings.json")));
        var vm = new MainViewModel(services) { Ui = new FakeUiServices() };
        var window = new Kavra.Views.MainWindow { DataContext = vm, Width = 412, Height = 915 };
        window.Show();

        int raised = 0;
        vm.ResumedFromBackground += (_, _) => raised++;
        vm.NotifyResumedFromBackground();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, raised);
        Assert.False(vm.IsExpanded); // a largura continua a mesma depois do novo layout
        window.Close();
    }
}
