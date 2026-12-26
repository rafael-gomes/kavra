using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Kavra.Services;
using Kavra.ViewModels;
using Kavra.Views;
using Microsoft.Extensions.Time.Testing;
using Vault.Core;
using Vault.Storage.Local;

namespace App.UI.Tests;

/// <summary>
/// Gera as imagens do README com bancos fictícios. Só roda com a variável KAVRA_DEMO apontando para uma
/// pasta; use <c>tools/gerar-capturas.sh</c>. Serviços inventados de propósito: nada de logos nem nomes de marcas reais.
/// </summary>
public sealed class DemoCaptureTests : IDisposable
{
    private const string Password = "demonstracao";
    private const string TotpSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // segredo público dos vetores do RFC 6238
    private const string TotpSecret2 = "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP", TotpSecret3 = "MFRGGZDFMZTWQ2LKMFRGGZDFMZTWQ2LK";
    // Sem número aleatório no nome do arquivo: o caminho aparece nas imagens da aba Bancos.
    private readonly string _root = Directory.CreateTempSubdirectory("kavra-demo-").FullName;
    private readonly string _dir;
    private readonly string? _out = Environment.GetEnvironmentVariable("KAVRA_DEMO");
    private string PersonalPath => Path.Combine(_dir, "Pessoal.kdbx");
    private string FamilyPath => Path.Combine(_dir, "Família.kdbx");

    public DemoCaptureTests()
    {
        _dir = _root;
        if (string.IsNullOrEmpty(_out)) return;
        _dir = Path.Combine(_out, "Documentos");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (_dir != _root) Directory.Delete(_dir, recursive: true);
        Directory.Delete(_root, recursive: true);
    }

    private static EntryEdit Entry(string title, string user, string password, string host, int icon, string color,
        string? group = null, string? totp = null, string notes = "", string[]? tags = null) =>
        new(title, user, password, $"https://{host}.example", notes, GroupId: group, Totp: totp, Tags: tags,
            Icon: new EntryIcon(icon), Color: color);

    private async Task CreateVaultsAsync()
    {
        var local = new LocalFileStorageProvider();
        using var vm = new VaultManager();
        using (var c = new VaultCredentials(Password))
        {
            var v = await vm.CreateAsync(new VaultLocation(local, PersonalPath), c, "Pessoal");
            var finance = vm.CreateGroup(v.Id, "Finanças");
            var work = vm.CreateGroup(v.Id, "Trabalho");
            var shopping = vm.CreateGroup(v.Id, "Compras");
            var travel = vm.CreateGroup(v.Id, "Viagens");
            vm.CreateEntry(v.Id, Entry("Banco Aurora", "ana.demo", "T7#mQ2!vLx9$Rk4w", "banco-aurora", 37, "#1D6F5C", finance, TotpSecret,
                "Conta de demonstração.", ["banco", "importante"]));
            vm.CreateEntry(v.Id, Entry("Cartão Lumen", "ana.demo", "p8!Zr5&nWq3@Yc6u", "cartao-lumen", 66, "#B4540A", finance));
            vm.CreateEntry(v.Id, Entry("E-mail principal", "ana@correio.example", "g4Kz!8vTq#2mXr7L", "correio", 19, "#34308A", null, TotpSecret2));
            vm.CreateEntry(v.Id, Entry("Painel do servidor", "admin-demo", "Hx6^tB9!sNe2*Jf5", "painel", 3, "#7A2E8E", work, TotpSecret3));
            vm.CreateEntry(v.Id, Entry("Agenda da equipe", "ana.demo", "W3$kPd7!yUc8&Vb2", "agenda", 39, "#0B63A5", work));
            vm.CreateEntry(v.Id, Entry("Loja Horizonte", "ana@correio.example", "ana12345", "loja-horizonte", 47, "#A3324B", shopping));
            vm.CreateEntry(v.Id, Entry("Livraria Folha Azul", "ana@correio.example", "ana12345", "folha-azul", 56, "#0B63A5", shopping));
            vm.CreateEntry(v.Id, Entry("Passagens Brisa", "ana.demo", "Lq9!cM4#zTg7%Ds1", "brisa", 1, "#1D6F5C", travel));
            await vm.SaveAsync(v.Id);
        }
        using (var c = new VaultCredentials(Password))
        {
            var v = await vm.CreateAsync(new VaultLocation(local, FamilyPath), c, "Família");
            vm.CreateEntry(v.Id, Entry("Wi-Fi de casa", "casa", "Rv5!jX8#eKn3$Wt6", "roteador", 60, "#B4540A"));
            vm.CreateEntry(v.Id, Entry("Cinema em Casa", "familia@correio.example", "Bz2&uH7!oQf9@Mp4", "cinema", 17, "#A3324B"));
            vm.CreateEntry(v.Id, Entry("Escola das crianças", "familia@correio.example", "Yd6#aS3!iGw8^Lh1", "escola", 7, "#7A2E8E"));
            await vm.SaveAsync(v.Id);
        }
    }

    private (MainWindow Window, MainViewModel Vm) Show(double width, double height, string theme)
    {
        // Pasta de estado própria por cena: nada do Kavra instalado no computador entra na imagem.
        var state = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        var settings = new UserSettingsStore(Path.Combine(state, "user-settings.json"));
        settings.Save(new UserSettings { Theme = theme });
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 15, 12, 0, 7, TimeSpan.Zero));
        var services = new AppServices(new VaultManager(), new LocalFileStorageProvider(), null,
            new RecentVaultsStore(Path.Combine(state, "recent-vaults.json")), time, null!,
            SecretsArePersistent: true, SettingsStore: settings);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, MinWidth = 0, Width = width, Height = height };
        window.Show();
        window.SetRenderScaling(2);
        vm.Ui = new FakeUiServices();
        return (window, vm);
    }

    private static async Task OpenAsync(MainViewModel vm, string path)
    {
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = path;
        vm.OpenPassword = Password;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
    }

    private void Save(Window window, string name)
    {
        for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs();
        var path = Path.Combine(_out!, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        window.CaptureRenderedFrame()!.Save(path, PngBitmapEncoderOptions.Default);
    }

    /// <summary>Quadros de um GIF e a lista de durações que o ffmpeg lê (concat).</summary>
    private sealed class Film(DemoCaptureTests owner, Window window, string name)
    {
        private readonly List<string> _lines = ["ffconcat version 1.0"];
        private int _n;

        public void Frame(double seconds)
        {
            var file = $"{_n++:000}";
            owner.Save(window, Path.Combine(name, file));
            _lines.Add($"file '{file}.png'");
            _lines.Add(FormattableString.Invariant($"duration {seconds}"));
        }

        public void Finish() => File.WriteAllLines(Path.Combine(owner._out!, name, "quadros.txt"), _lines);
    }

    private static EntryRef Find(MainViewModel vm, string title) => vm.Entries.First(e => e.Title == title);

    [AvaloniaTheory]
    [InlineData("light", "")]
    [InlineData("dark", "-escuro")]
    public async Task Capturas_do_readme(string theme, string suffix)
    {
        Assert.SkipWhen(string.IsNullOrEmpty(_out), "Defina KAVRA_DEMO (ver tools/gerar-capturas.sh).");
        await Task.Run(CreateVaultsAsync, TestContext.Current.CancellationToken);
        try
        {
            foreach (var (device, width, height) in new[] { ("desktop", 1200.0, 760.0), ("celular", 412.0, 860.0) })
            {
                var (window, vm) = Show(width, height, theme);
                await OpenAsync(vm, PersonalPath);
                await OpenAsync(vm, FamilyPath);
                vm.ShowAllEntriesCommand.Execute(null);
                vm.StatusMessage = null;
                if (device == "celular") Save(window, $"{device}-lista{suffix}");
                vm.SelectedEntry = Find(vm, "Banco Aurora");
                vm.ToggleRevealPasswordCommand.Execute(null);
                Save(window, $"{device}-detalhe{suffix}");
                vm.SelectedEntry = null;
                vm.SelectTabCommand.Execute(MainTab.Codes);
                Save(window, $"{device}-codigos{suffix}");
                vm.SelectTabCommand.Execute(MainTab.Generator);
                Save(window, $"{device}-gerador{suffix}");
                vm.SelectTabCommand.Execute(MainTab.Vaults);
                Save(window, $"{device}-bancos{suffix}");
                if (device == "desktop")
                {
                    vm.SelectTabCommand.Execute(MainTab.Health);
                    await Task.Delay(300, TestContext.Current.CancellationToken);
                    Save(window, $"{device}-saude{suffix}");
                }
                vm.SelectTabCommand.Execute(MainTab.Passwords);
                vm.BrowseVaultCommand.Execute(vm.Vaults.First());
                Save(window, $"{device}-pastas{suffix}");
                window.Close();
            }
        }
        finally { Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light; }
    }

    [AvaloniaTheory]
    [InlineData("filme-desktop", 1200, 760)]
    [InlineData("filme-celular", 412, 860)]
    public async Task Quadros_dos_gifs(string name, double width, double height)
    {
        Assert.SkipWhen(string.IsNullOrEmpty(_out), "Defina KAVRA_DEMO (ver tools/gerar-capturas.sh).");
        await Task.Run(CreateVaultsAsync, TestContext.Current.CancellationToken);
        var (window, vm) = Show(width, height, "light");
        var film = new Film(this, window, name);

        film.Frame(1.2);
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = PersonalPath;
        vm.OpenPassword = Password[..5];
        film.Frame(0.4);
        vm.OpenPassword = Password;
        film.Frame(1.0);
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        await OpenAsync(vm, FamilyPath);
        vm.ShowAllEntriesCommand.Execute(null);
        film.Frame(1.8);
        vm.StatusMessage = null;
        foreach (var length in Enumerable.Range(1, "aurora".Length))
        {
            vm.SearchText = "aurora"[..length];
            film.Frame(0.18);
        }
        film.Frame(0.8);
        vm.SelectedEntry = Find(vm, "Banco Aurora");
        film.Frame(1.4);
        vm.ToggleRevealPasswordCommand.Execute(null);
        film.Frame(1.6);
        await vm.CopyPasswordCommand.ExecuteAsync(vm.SelectedEntry);
        film.Frame(1.8);
        vm.StatusMessage = null;
        vm.SelectedEntry = null;
        vm.SearchText = "";
        vm.SelectTabCommand.Execute(MainTab.Codes);
        film.Frame(1.8);
        vm.SelectTabCommand.Execute(MainTab.Generator);
        film.Frame(0.9);
        foreach (var length in new[] { 24, 28, 32 })
        {
            vm.GenLength = length;
            film.Frame(0.5);
        }
        film.Frame(1.0);
        vm.SelectTabCommand.Execute(MainTab.Vaults);
        film.Frame(1.8);
        vm.SelectTabCommand.Execute(MainTab.Passwords);
        film.Frame(1.2);
        film.Finish();
        window.Close();
    }
}
