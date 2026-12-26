using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kavra.Services;
using Kavra.Services.AutoType;
using Kavra.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Vault.Core;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace App.UI.Tests;

public sealed class AutoTypeViewTests : IDisposable
{
    private const string Password = "teste-A";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-at-ui-").FullName;
    private readonly string _path;

    public AutoTypeViewTests()
    {
        _path = Path.Combine(_dir, "pessoal.kdbx");
        Task.Run(async () =>
        {
            using var vm = new VaultManager();
            using var c = new VaultCredentials(Password);
            var v = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), _path), c, "Pessoal");
            vm.AddEntry(v.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
            vm.AddEntry(v.Id, "E-mail", "rafael@example.com", "mail-senha-falsa", "https://mail.example.com");
            await vm.SaveAsync(v.Id);
        }).GetAwaiter().GetResult();
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(MainViewModel Vm, FakeKeyInjector Keys, FakeTimeProvider Time, FakeUiServices Ui)> NewAsync(bool withAutoType = true)
    {
        var time = new FakeTimeProvider();
        var keys = new FakeKeyInjector();
        var services = new AppServices(new VaultManager(), new LocalFileStorageProvider(), null,
            new RecentVaultsStore(Path.Combine(_dir, "recent.json")), time,
            (_, _) => Task.FromException<Uri>(new NotSupportedException()), true,
            SettingsStore: new UserSettingsStore(Path.Combine(_dir, "settings.json")),
            AutoType: withAutoType ? new AutoTypePlatform(keys, keys, keys) : null);
        var vm = new MainViewModel(services) { Ui = new FakeUiServices() };
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = _path;
        vm.OpenPassword = Password;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        await vm.StartAutoTypeHotkeyAsync();
        return (vm, keys, time, (FakeUiServices)vm.Ui!);
    }

    /// <summary>Avança o relógio falso até a tarefa terminar (esperas e pausas entre teclas).</summary>
    private static async Task FinishAsync(Task task, FakeTimeProvider time)
    {
        for (int i = 0; i < 400 && !task.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2);
            Dispatcher.UIThread.RunJobs();
        }
        await task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [AvaloniaFact]
    public async Task Botao_digitar_espera_a_contagem_e_digita_usuario_tab_senha_enter()
    {
        var (vm, keys, time, _) = await NewAsync();
        Assert.True(vm.AutoTypeAvailable);
        vm.SelectedEntry = vm.Entries.First(e => e.Title == "GitHub");

        var task = vm.AutoTypeSelectedCommand.ExecuteAsync(null);
        await Task.Delay(30);
        Assert.Empty(keys.Events);                    // ainda na contagem: nada digitado
        Assert.Contains("clique no campo", vm.StatusMessage);

        await FinishAsync(task, time);
        Assert.Equal("rafael-teste<Tab>gh-senha-falsa<Enter>", keys.Typed);
        Assert.DoesNotContain("senha-falsa", vm.StatusMessage); // mensagem nunca mostra segredos
    }

    [AvaloniaFact]
    public async Task Sequencia_invalida_mostra_erro_e_nao_digita()
    {
        var (vm, keys, time, _) = await NewAsync();
        vm.SelectedEntry = vm.Entries.First(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditAutoTypeSequence = "{USERNAME}{NADA}";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.StartsWith("Auto-type:", vm.EditError);   // recusado ao salvar, não ao digitar
        Assert.True(vm.IsEditing);
        Assert.Empty(keys.Events);
    }

    [AvaloniaFact]
    public async Task Sequencia_propria_salva_no_formulario_e_usada_na_digitacao()
    {
        var (vm, keys, time, _) = await NewAsync();
        vm.SelectedEntry = vm.Entries.First(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditAutoTypeSequence = "{PASSWORD}{ENTER}";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.False(vm.IsEditing);

        vm.SelectedEntry = vm.Entries.First(e => e.Title == "GitHub");
        await FinishAsync(vm.AutoTypeSelectedCommand.ExecuteAsync(null), time);
        Assert.Equal("gh-senha-falsa<Enter>", keys.Typed);
    }

    [AvaloniaFact]
    public async Task Atalho_com_uma_entrada_combinando_com_a_janela_digita_direto()
    {
        var (vm, keys, time, ui) = await NewAsync();
        keys.WindowTitle = "Sign in to GitHub - Mozilla Firefox";
        keys.Press();
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsAutofillPicking);
        await FinishAsync(Task.Run(async () => { while (!keys.Typed.EndsWith("<Enter>")) await Task.Delay(5); }), time);
        Assert.Equal("rafael-teste<Tab>gh-senha-falsa<Enter>", keys.Typed);
    }

    [AvaloniaFact]
    public async Task Atalho_sem_correspondencia_deixa_escolher_esconde_o_app_e_digita()
    {
        var (vm, keys, time, ui) = await NewAsync();
        keys.WindowTitle = "Janela qualquer";
        keys.Press();
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsAutofillPicking);
        Assert.Empty(keys.Events);

        vm.SelectedEntry = vm.Entries.First(e => e.Title == "E-mail");
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsAutofillPicking);
        await FinishAsync(Task.Run(async () => { while (!keys.Typed.EndsWith("<Enter>")) await Task.Delay(5); }), time);
        Assert.StartsWith("rafael@example.com<Tab>mail-senha-falsa", keys.Typed);
    }

    [AvaloniaFact]
    public async Task Sem_plataforma_o_auto_type_nao_existe()
    {
        var (vm, keys, _, _) = await NewAsync(withAutoType: false);
        Assert.False(vm.AutoTypeAvailable);
        vm.SelectedEntry = vm.Entries.First();
        await vm.AutoTypeSelectedCommand.ExecuteAsync(null);
        Assert.Empty(keys.Events);
    }
}
