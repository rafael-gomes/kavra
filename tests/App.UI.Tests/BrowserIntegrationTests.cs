using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kavra.Services;
using Kavra.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Vault.Core;
using Vault.Core.Browser;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace App.UI.Tests;

public sealed class BrowserIntegrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kb-ui-").FullName;
    private string Socket => Path.Combine(_dir, "b.sock");
    private int _registered, _unregistered;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static void Shot(Avalonia.Controls.Window window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("KAVRA_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    private MainViewModel NewVm(BrowserHostRegistrar? host = null)
    {
        var services = new AppServices(new VaultManager(), new LocalFileStorageProvider(), null,
            new RecentVaultsStore(Path.Combine(_dir, "recent.json")), new FakeTimeProvider(),
            (_, _) => Task.FromException<Uri>(new NotSupportedException()), true,
            SettingsStore: new UserSettingsStore(Path.Combine(_dir, "settings.json")),
            Paired: new PairedClients(new InMemorySecretStore()),
            BrowserHost: host ?? new BrowserHostRegistrar(() => _registered++, () => _unregistered++),
            BrowserSocketPath: Socket);
        return new MainViewModel(services) { Ui = new FakeUiServices() };
    }

    private static async Task<JsonObject> CallAsync(SecureChannel ch, JsonObject req)
    {
        await ch.SendAsync(JsonSerializer.SerializeToUtf8Bytes(req));
        return (JsonObject)JsonNode.Parse((await ch.ReceiveAsync())!)!;
    }

    private static async Task WaitAsync(Func<bool> cond)
    {
        for (int i = 0; i < 200 && !cond(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Assert.True(cond());
    }

    [AvaloniaFact]
    public async Task Desligada_por_padrao_e_ligar_registra_e_escuta()
    {
        var vm = NewVm();
        Assert.True(vm.BrowserIntegrationAvailable);
        Assert.False(vm.BrowserIntegrationEnabled);
        vm.ApplyBrowserIntegration();
        Assert.False(File.Exists(Socket));
        Assert.Equal(1, _unregistered); // garante que nada fica registrado enquanto desligada

        vm.BrowserIntegrationEnabled = true;
        Assert.Equal(1, _registered);
        Assert.True(File.Exists(Socket));

        vm.BrowserIntegrationEnabled = false;
        Assert.False(File.Exists(Socket));
        vm.DisposeBrowserIntegration();
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Pareamento_pede_aprovacao_na_tela_e_lista_a_extensao()
    {
        var vm = NewVm();
        var window = new Kavra.Views.MainWindow { DataContext = vm, Width = 1000, Height = 640 };
        window.Show();
        vm.BrowserIntegrationEnabled = true;

        using var ch = await SecureChannel.ConnectAsync(await BrowserListener.ConnectAsync(Socket));
        var pending = CallAsync(ch, new JsonObject { ["action"] = "pair", ["name"] = "Firefox" });
        await WaitAsync(() => vm.IsPairingRequestVisible);
        Shot(window, "navegador-pareamento");
        Assert.Equal("Firefox", vm.PairingClientName);
        Assert.Equal(BrowserServer.PairingCode(ch.Transcript), vm.PairingCode);

        vm.ApprovePairingCommand.Execute(null);
        var reply = await pending;
        Assert.True(reply["ok"]!.GetValue<bool>());
        await WaitAsync(() => !vm.IsPairingRequestVisible && vm.PairedBrowsers.Count == 1);
        Assert.Equal("Firefox", vm.PairedBrowsers[0].Name);
        vm.OpenSettingsCommand.Execute(null);
        Shot(window, "navegador-configuracoes");
        window.Width = 412; window.Height = 915;
        Shot(window, "navegador-configuracoes-celular");

        await vm.RemovePairedBrowserCommand.ExecuteAsync(vm.PairedBrowsers[0]);
        Assert.Empty(vm.PairedBrowsers);
        vm.DisposeBrowserIntegration();
    }

    [AvaloniaFact]
    public async Task Recusar_nao_entrega_chave()
    {
        var vm = NewVm();
        vm.BrowserIntegrationEnabled = true;
        using var ch = await SecureChannel.ConnectAsync(await BrowserListener.ConnectAsync(Socket));
        var pending = CallAsync(ch, new JsonObject { ["action"] = "pair", ["name"] = "Chrome" });
        await WaitAsync(() => vm.IsPairingRequestVisible);
        vm.DenyPairingCommand.Execute(null);
        var reply = await pending;
        Assert.Equal(BrowserProtocol.ErrDenied, reply["error"]!.GetValue<string>());
        Assert.Null(reply["key"]);
        vm.DisposeBrowserIntegration();
    }

    [AvaloniaFact]
    public async Task Salvar_login_do_navegador_abre_o_formulario_de_nova_entrada_preenchido()
    {
        var vm = NewVm();
        var path = Path.Combine(_dir, "b.kdbx");
        using (var setup = new VaultManager())
        {
            using var c = new VaultCredentials("teste-A");
            var v = await setup.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), path), c, "Pessoal");
            await setup.SaveAsync(v.Id);
        }
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = path;
        vm.OpenPassword = "teste-A";
        await vm.OpenVaultCommand.ExecuteAsync(null);
        vm.BrowserIntegrationEnabled = true;

        using var ch = await SecureChannel.ConnectAsync(await BrowserListener.ConnectAsync(Socket));
        var pairing = CallAsync(ch, new JsonObject { ["action"] = "pair", ["name"] = "Chrome" });
        await WaitAsync(() => vm.IsPairingRequestVisible);
        vm.ApprovePairingCommand.Execute(null);
        await pairing;

        var r = await CallAsync(ch, new JsonObject
        {
            ["action"] = "save-login", ["url"] = "https://novo.example/entrar", ["userName"] = "rafael", ["password"] = "senha-falsa",
        });
        Assert.True(r["ok"]!.GetValue<bool>());
        await WaitAsync(() => vm.IsEditing);
        Assert.True(vm.IsNewEntry);
        Assert.Equal("novo.example", vm.EditTitle);
        Assert.Equal("rafael", vm.EditUserName);
        Assert.Equal("https://novo.example", vm.EditUrl);

        // Outra tentativa com o formulário aberto não atropela a edição.
        var busy = await CallAsync(ch, new JsonObject { ["action"] = "save-login", ["url"] = "https://b.example", ["password"] = "x" });
        Assert.Equal(BrowserProtocol.ErrBusy, busy["error"]!.GetValue<string>());
        vm.DisposeBrowserIntegration();
    }

    [Theory]
    [InlineData("/home/ana/Kavra.AppImage", "/tmp/.mount_KavraX", "/tmp/.mount_KavraX/usr/lib/kavra/Kavra", "/home/ana/Kavra.AppImage")]
    [InlineData("/home/ana/Terminal.AppImage", "/tmp/.mount_Term", "/opt/kavra/Kavra", null)] // variáveis herdadas de outro AppImage
    [InlineData("/home/ana/Kavra.AppImage", "/tmp/.mount_Kav", "/tmp/.mount_KavraX/Kavra", null)]
    [InlineData(null, null, "/opt/kavra/Kavra", null)]
    public void AppImage_so_vale_se_o_processo_esta_dentro_dele(string? appImage, string? appDir, string process, string? expected)
        => Assert.Equal(expected, AppImage.Resolve(appImage, appDir, process));

    [Fact]
    public void Registro_no_AppImage_copia_a_extensao_para_a_pasta_de_dados_e_a_atualiza()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "AppImage só existe no Linux.");
        var home = Path.Combine(_dir, "home");
        var data = Path.Combine(home, ".config", "Kavra");
        var source = Path.Combine(_dir, "mount", "extensao-navegador");
        Directory.CreateDirectory(Path.Combine(source, "icons"));
        File.WriteAllText(Path.Combine(source, "manifest.json"), "v1");
        File.WriteAllText(Path.Combine(source, "icons", "16.png"), "png");
        File.SetUnixFileMode(Path.Combine(source, "manifest.json"), UnixFileMode.UserRead);
        var reg = new NativeHostRegistration(home, data, "/home/ana/Kavra.AppImage", windows: false, extensionSource: source);

        reg.Register();
        var copy = NativeHostRegistration.ExtensionCopy(data);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(copy, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(copy, "icons", "16.png")));
        Assert.Contains("'/home/ana/Kavra.AppImage' --native-host", File.ReadAllText(Path.Combine(data, "native-host.sh")));

        File.Delete(Path.Combine(source, "manifest.json"));
        File.WriteAllText(Path.Combine(source, "manifest.json"), "v2");
        reg.Register(); // versão nova do AppImage
        Assert.Equal("v2", File.ReadAllText(Path.Combine(copy, "manifest.json")));

        reg.Unregister();
        Assert.True(File.Exists(Path.Combine(copy, "manifest.json"))); // o navegador ainda pode estar usando
    }

    [Fact]
    public void Registro_no_Linux_grava_so_onde_ha_navegador_e_remove_tudo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Registro do Linux e do macOS: usa permissões Unix.");
        var home = Path.Combine(_dir, "home");
        var data = Path.Combine(home, ".config", "Kavra");
        Directory.CreateDirectory(Path.Combine(home, ".config", "google-chrome"));
        Directory.CreateDirectory(Path.Combine(home, ".mozilla"));
        var reg = new NativeHostRegistration(home, data, "/opt/Kavra app/Kavra", windows: false);

        reg.Register();

        var chrome = Path.Combine(home, ".config/google-chrome/NativeMessagingHosts", BrowserExtensionInfo.HostName + ".json");
        var firefox = Path.Combine(home, ".mozilla/native-messaging-hosts", BrowserExtensionInfo.HostName + ".json");
        Assert.True(File.Exists(chrome));
        Assert.True(File.Exists(firefox));
        Assert.False(Directory.Exists(Path.Combine(home, ".config/chromium/NativeMessagingHosts"))); // navegador ausente

        var c = JsonNode.Parse(File.ReadAllText(chrome))!;
        Assert.Equal(BrowserExtensionInfo.HostName, c["name"]!.GetValue<string>());
        Assert.Equal($"chrome-extension://{BrowserExtensionInfo.ChromeExtensionId}/", c["allowed_origins"]![0]!.GetValue<string>());
        var f = JsonNode.Parse(File.ReadAllText(firefox))!;
        Assert.Equal(BrowserExtensionInfo.FirefoxExtensionId, f["allowed_extensions"]![0]!.GetValue<string>());

        var script = c["path"]!.GetValue<string>();
        Assert.Contains("'/opt/Kavra app/Kavra' --native-host", File.ReadAllText(script));
        Assert.True(File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute));

        reg.Unregister();
        Assert.False(File.Exists(chrome));
        Assert.False(File.Exists(firefox));
        Assert.False(File.Exists(script));
    }

    [Fact]
    public void Firefox_que_guarda_o_perfil_em_config_tambem_e_registrado()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Só no Linux.");
        var home = Path.Combine(_dir, "home");
        Directory.CreateDirectory(Path.Combine(home, ".config", "mozilla", "firefox"));
        var reg = new NativeHostRegistration(home, Path.Combine(home, ".config", "Kavra"), "/opt/kavra/Kavra", windows: false);

        reg.Register();
        Assert.True(File.Exists(Path.Combine(home, ".mozilla/native-messaging-hosts", BrowserExtensionInfo.HostName + ".json")));
        Assert.False(Directory.Exists(Path.Combine(home, ".mozilla/firefox"))); // ela faria o Firefox voltar ao perfil antigo
        reg.Unregister();
        Assert.False(File.Exists(Path.Combine(home, ".mozilla/native-messaging-hosts", BrowserExtensionInfo.HostName + ".json")));
    }

    private (NativeHostRegistration Reg, string Home, string App) FlatpakSetup()
    {
        var home = Path.Combine(_dir, "h");
        var app = Path.Combine(home, ".var/app/com.google.Chrome");
        Directory.CreateDirectory(Path.Combine(app, "config/google-chrome"));
        var ext = Path.Combine(_dir, "ext");
        Directory.CreateDirectory(Path.Combine(ext, "icons"));
        File.WriteAllText(Path.Combine(ext, "manifest.json"), "v1");
        File.WriteAllText(Path.Combine(ext, "icons/16.png"), "png");
        return (new NativeHostRegistration(home, Path.Combine(home, ".config/Kavra"), "/opt/kavra/Kavra", windows: false, extensionDir: ext), home, app);
    }

    [Fact]
    public void Flatpak_tudo_fica_na_pasta_do_navegador_e_sai_ao_desligar()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Flatpak só existe no Linux.");
        var (reg, home, app) = FlatpakSetup();
        Assert.Empty(reg.Sandboxed());
        reg.Register();
        reg.Register(); // a cada abertura do app

        var b = Assert.Single(reg.Sandboxed());
        Assert.Equal("Chrome", b.Name);
        Assert.StartsWith(app + "/", b.SocketPath);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(b.ExtensionFolder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(b.ExtensionFolder, "icons/16.png")));
        var manifest = Path.Combine(app, "config/google-chrome/NativeMessagingHosts", BrowserExtensionInfo.HostName + ".json");
        var script = JsonNode.Parse(File.ReadAllText(manifest))!["path"]!.GetValue<string>();
        Assert.StartsWith(app + "/", script);
        Assert.StartsWith("#!/usr/bin/python3 -I\n", File.ReadAllText(script));
        Assert.True(File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(script)!, ".*")); // sem temporários
        Assert.False(Directory.Exists(Path.Combine(home, ".var/app/com.brave.Browser"))); // navegador ausente

        reg.Unregister();
        Assert.False(File.Exists(manifest));
        Assert.False(File.Exists(script));
        Assert.Empty(reg.Sandboxed());
    }

    [Fact]
    public void Flatpak_link_plantado_pelo_navegador_nao_leva_o_Kavra_a_gravar_fora()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Flatpak só existe no Linux.");
        var (reg, home, app) = FlatpakSetup();
        var victim = Path.Combine(home, ".bashrc");
        File.WriteAllText(victim, "meu");
        Directory.CreateDirectory(Path.Combine(app, "data/Kavra"));
        File.CreateSymbolicLink(Path.Combine(app, "data/Kavra/native-host.py"), victim);
        reg.Register();
        Assert.Equal("meu", File.ReadAllText(victim)); // o link foi trocado, não seguido
        Assert.Single(reg.Sandboxed());

        var outside = Directory.CreateDirectory(Path.Combine(home, "Documentos")).FullName;
        Directory.Delete(Path.Combine(app, "data/Kavra"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(app, "data/Kavra"), outside);
        reg.Register();
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [AvaloniaFact]
    public async Task Flatpak_a_ponte_do_navegador_isolado_fala_com_o_app()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists("/usr/bin/python3"), "Precisa de Linux com Python.");
        var (reg, _, app) = FlatpakSetup();
        var vm = NewVm(reg.AsRegistrar());
        var window = new Kavra.Views.MainWindow { DataContext = vm, Width = 1000, Height = 640 };
        window.Show();
        vm.BrowserIntegrationEnabled = true;
        Assert.Null(vm.BrowserIntegrationInfo);
        Assert.Contains(Path.Combine(app, "data/Kavra/extensao-navegador"), vm.SandboxedExtensionFolders);
        vm.OpenSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<Avalonia.Controls.SelectableTextBlock>().First(t => t.Text == vm.SandboxedExtensionFolders).BringIntoView();
        Shot(window, "navegador-flatpak");

        using var relay = StartRelay(app);
        await SendAsync(relay, new JsonObject { ["action"] = "pair", ["name"] = "Chrome", ["reqId"] = 1 });
        Assert.Equal("pairing-code", (await ReadAsync(relay))["event"]!.GetValue<string>());
        await WaitAsync(() => vm.IsPairingRequestVisible);
        vm.ApprovePairingCommand.Execute(null);
        var paired = await ReadAsync(relay);
        Assert.True(paired["ok"]!.GetValue<bool>());

        // Outra ponte (o navegador reabriu): autentica com a chave guardada pela extensão.
        using var again = StartRelay(app);
        await SendAsync(again, new JsonObject
        {
            ["action"] = "auth", ["clientId"] = paired["clientId"]!.DeepClone(), ["key"] = paired["key"]!.DeepClone(), ["reqId"] = 2,
        });
        Assert.True((await ReadAsync(again))["ok"]!.GetValue<bool>());

        // App fechado: a ponte termina, e a próxima avisa a extensão.
        vm.DisposeBrowserIntegration();
        await again.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        using var closed = StartRelay(app);
        await SendAsync(closed, new JsonObject { ["action"] = "status", ["reqId"] = 3 });
        var reply = await ReadAsync(closed);
        Assert.Equal("app-closed", reply["error"]!.GetValue<string>());
        Assert.Equal(3, reply["reqId"]!.GetValue<int>());
    }

    private static System.Diagnostics.Process StartRelay(string app) => System.Diagnostics.Process.Start(
        new System.Diagnostics.ProcessStartInfo(Path.Combine(app, "data/Kavra/native-host.py"))
        { RedirectStandardInput = true, RedirectStandardOutput = true })!;

    private static async Task SendAsync(System.Diagnostics.Process p, JsonObject msg)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(msg);
        await p.StandardInput.BaseStream.WriteAsync((byte[])[.. BitConverter.GetBytes(data.Length), .. data]);
        await p.StandardInput.BaseStream.FlushAsync();
    }

    private static async Task<JsonObject> ReadAsync(System.Diagnostics.Process p)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var size = new byte[4];
        await p.StandardOutput.BaseStream.ReadExactlyAsync(size, timeout.Token);
        var data = new byte[BitConverter.ToInt32(size)];
        await p.StandardOutput.BaseStream.ReadExactlyAsync(data, timeout.Token);
        return (JsonObject)JsonNode.Parse(data)!;
    }

    [Fact]
    public void NativeHostRegistration_no_macOS_grava_nas_pastas_de_Library()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Registro do Linux e do macOS: usa permissões Unix.");
        var home = Path.Combine(Path.GetTempPath(), "kavra-mac-" + Guid.NewGuid().ToString("N"));
        var support = Path.Combine(home, "Library", "Application Support");
        Directory.CreateDirectory(Path.Combine(support, "Google", "Chrome"));
        Directory.CreateDirectory(Path.Combine(support, "Firefox"));
        var reg = new NativeHostRegistration(home, Path.Combine(support, "Kavra"), "/Applications/Kavra.app/Contents/MacOS/Kavra", windows: false, mac: true);

        reg.Register();

        var chrome = Path.Combine(support, "Google/Chrome/NativeMessagingHosts", BrowserExtensionInfo.HostName + ".json");
        var firefox = Path.Combine(support, "Mozilla/NativeMessagingHosts", BrowserExtensionInfo.HostName + ".json");
        Assert.True(File.Exists(chrome));
        Assert.True(File.Exists(firefox));
        Assert.False(Directory.Exists(Path.Combine(support, "Chromium", "NativeMessagingHosts"))); // navegador ausente
        Assert.Contains("--native-host", File.ReadAllText(JsonNode.Parse(File.ReadAllText(chrome))!["path"]!.GetValue<string>()));

        reg.Unregister();
        Assert.False(File.Exists(chrome));
        Assert.False(File.Exists(firefox));
        Directory.Delete(home, true);
    }
}
