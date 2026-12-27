using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeePassLib.Keys;
using Kavra.Services;
using Kavra.ViewModels;
using Kavra.Views;
using Microsoft.Extensions.Time.Testing;
using Vault.Core;
using Vault.Core.Tests;
using Vault.Storage.Dropbox;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace App.UI.Tests;

/// <summary>
/// Exercita a tela mínima com dois bancos de mentira. Se a variável KAVRA_SCREENSHOTS
/// apontar para uma pasta, salva capturas PNG de cada estado da tela.
/// </summary>
public sealed class MainViewTests : IDisposable
{
    private const string PasswordA = "teste-A";
    private const string PasswordB = "teste-B";

    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-ui-").FullName;
    private readonly string _pathA, _pathB, _keyFile;

    public MainViewTests()
    {
        _pathA = Path.Combine(_dir, "pessoal.kdbx");
        _pathB = Path.Combine(_dir, "compartilhado.kdbx");
        _keyFile = Path.Combine(_dir, "compartilhado.keyx");
        KcpKeyFile.Create(_keyFile, null);
        // Task.Run: sem o SynchronizationContext do Avalonia, para não travar o dispatcher.
        Task.Run(CreateTestVaultsAsync).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        // No Windows, um arquivo que o app ainda está fechando em segundo plano não pode ser apagado: espera um pouco.
        for (int i = 0; ; i++)
        {
            try { Directory.Delete(_dir, recursive: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < 40) { Thread.Sleep(50); }
        }
    }

    private async Task CreateTestVaultsAsync()
    {
        var local = new LocalFileStorageProvider();
        using var vm = new VaultManager();
        using (var c = new VaultCredentials(PasswordA))
        {
            var a = await vm.CreateAsync(new VaultLocation(local, _pathA), c, "Pessoal");
            vm.AddEntry(a.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
            vm.AddEntry(a.Id, "E-mail", "rafael@example.com", "mail-senha-falsa", "https://mail.example.com");
            await vm.SaveAsync(a.Id);
        }
        using (var c = new VaultCredentials(PasswordB, _keyFile))
        {
            var b = await vm.CreateAsync(new VaultLocation(local, _pathB), c, "Compartilhado");
            vm.AddEntry(b.Id, "Netflix da casa", "casa@example.com", "nf-senha-falsa", "https://www.netflix.com");
            vm.AddEntry(b.Id, "GitHub da org", "org-teste", "org-senha-falsa", "https://github.com");
            await vm.SaveAsync(b.Id);
        }
    }

    /// <summary>Tamanho de um celular comum em pé (dp), para o layout compacto.</summary>
    private const double PhoneWidth = 412, PhoneHeight = 915;

    private (MainWindow Window, MainViewModel Vm, FakeUiServices Ui, FakeTimeProvider Time) Show(
        FakeDropboxServer? dropboxServer = null, double width = 1000, double height = 640, bool pasteCodeFlow = false,
        Vault.Storage.IStorageProvider? documents = null, IQuickUnlock? quickUnlock = null,
        IOfflineCache? offlineCache = null, UserSettingsStore? settings = null, IPwnedRangeSource? pwned = null,
        Func<Task<string?>>? scanQr = null, KeyFileCache? keyFiles = null, Vault.Core.Icons.IFaviconSource? favicons = null)
    {
        var time = new FakeTimeProvider();
        var ui = new FakeUiServices();

        DropboxStorageProvider? dropbox = null;
        if (dropboxServer is not null)
        {
            var http = DropboxHttp.CreateClient(dropboxServer);
            dropbox = new DropboxStorageProvider(new DropboxAuth(
                new DropboxOptions("app-key-teste", pasteCodeFlow ? null : DropboxOptions.DefaultLoopbackRedirect),
                http, _secrets, time), http);
        }

        // Simula o navegador: quando o app abre a URL de autorização, "o Dropbox" redireciona de volta.
        async Task<Uri> FakeCallback(Uri redirect, CancellationToken ct)
        {
            var authorizeUri = await ui.BrowserOpened.Task.WaitAsync(ct);
            var state = System.Web.HttpUtility.ParseQueryString(authorizeUri.Query)["state"];
            return new Uri($"{redirect}?code=codigo-falso&state={state}");
        }

        var services = new AppServices(new VaultManager(offlineCache), new LocalFileStorageProvider(), dropbox,
            new RecentVaultsStore(Path.Combine(_dir, "recent-vaults.json")), time, FakeCallback,
            SecretsArePersistent: true, Documents: documents, QuickUnlock: quickUnlock,
            SettingsStore: settings ?? new UserSettingsStore(Path.Combine(_dir, "user-settings.json")), Pwned: pwned, ScanQr: scanQr, KeyFiles: keyFiles, Favicons: favicons);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        vm.Ui = ui; // substitui o serviço real que a View instalou
        return (window, vm, ui, time);
    }

    private readonly InMemorySecretStore _secrets = new();

    private static async Task OpenAsync(MainViewModel vm, string path, string password, string? keyFile = null)
    {
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = path;
        vm.OpenPassword = password;
        vm.OpenKeyFile = keyFile ?? "";
        await vm.OpenVaultCommand.ExecuteAsync(null);
    }

    private static void Snapshot(Window window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("KAVRA_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    /// <summary>Botão visível pelo nome de acessibilidade (os botões de ação são só ícones).</summary>
    private static Button FindButton(Control root, string name, object? dataContext = null)
    {
        Dispatcher.UIThread.RunJobs();
        return root.GetVisualDescendants().OfType<Button>()
            .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible
                        && (dataContext is null || Equals(b.DataContext, dataContext)));
    }

    [AvaloniaFact]
    public async Task Abre_dois_bancos_busca_e_copia_com_limpeza()
    {
        var (window, vm, ui, time) = Show();
        Snapshot(window, "1-vazio");
        Assert.True(vm.ShowEmptyState);

        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = _pathA;
        Snapshot(window, "2-formulario");

        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);

        Assert.Equal(2, vm.Vaults.Count);
        Assert.Equal(4, vm.Entries.Count);
        Assert.False(vm.IsOpenFormVisible);
        Assert.Equal("", vm.OpenPassword); // senha não fica no formulário
        Snapshot(window, "3-dois-bancos");

        vm.SearchText = "github";
        Assert.Equal(["GitHub", "GitHub da org"], vm.Entries.Select(e => e.Title));
        Snapshot(window, "4-busca");

        // Clica (via comando ligado no XAML) no botão "Copiar senha" da entrada do banco compartilhado.
        var org = vm.Entries.Single(e => e.VaultName == "compartilhado");
        Dispatcher.UIThread.RunJobs();
        var copyPassword = FindButton(window, "Copiar senha", org);
        copyPassword.Command!.Execute(copyPassword.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("org-senha-falsa", ui.Clipboard);

        // Copiar usuário fica no painel de detalhe (à direita no layout largo).
        vm.SelectedEntry = org;
        var copyUser = FindButton(window, "Copiar usuário", vm); // o do detalhe (a lista também tem um por linha)
        copyUser.Command!.Execute(copyUser.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("org-teste", ui.Clipboard);

        // E o da linha da lista copia o usuário daquela entrada.
        var gh = vm.Entries.First(e => e.Title == "GitHub");
        var rowUser = FindButton(window, "Copiar usuário", gh);
        rowUser.Command!.Execute(rowUser.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(gh.UserName, ui.Clipboard);
        Snapshot(window, "5-detalhe-copiado");

        // Depois do tempo configurado, a área de transferência é limpa.
        time.Advance(TimeSpan.FromSeconds(19));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(gh.UserName, ui.Clipboard);
        time.Advance(TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => ui.Clipboard is null, "a área de transferência devia ser limpa");
    }

    [AvaloniaFact]
    public async Task Limpeza_nao_apaga_o_que_o_usuario_copiou_depois()
    {
        var (_, vm, ui, time) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await vm.CopyPasswordCommand.ExecuteAsync(vm.Entries.First());
        ui.Clipboard = "texto do usuário";

        time.Advance(TimeSpan.FromSeconds(30));
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("texto do usuário", ui.Clipboard);
    }

    [AvaloniaFact]
    public async Task Senha_errada_mostra_erro_e_bloquear_fecha_tudo()
    {
        var (window, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, "errada");
        Assert.Equal("Senha ou keyfile incorretos.", vm.OpenError);
        Assert.Empty(vm.Vaults);
        Snapshot(window, "6-senha-errada");

        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        await vm.CopyPasswordCommand.ExecuteAsync(vm.Entries.First());
        Assert.NotNull(ui.Clipboard);

        await vm.LockAllCommand.ExecuteAsync(null);
        Assert.Empty(vm.Vaults);
        Assert.Empty(vm.Entries);
        Assert.Null(ui.Clipboard);
        Assert.True(vm.ShowEmptyState);
    }

    [AvaloniaFact]
    public async Task Fechar_um_banco_remove_so_as_entradas_dele()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);

        await vm.CloseVaultCommand.ExecuteAsync(vm.Vaults.Single(v => v.DisplayName == "pessoal"));
        Assert.All(vm.Entries, e => Assert.Equal("compartilhado", e.VaultName));
        Assert.Equal(2, vm.Entries.Count);
    }

    [AvaloniaFact]
    public async Task Bancos_recentes_sobrevivem_ao_reinicio_e_so_pedem_a_senha()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        Assert.Single(vm.RecentVaults);

        // "Reinício": novo ViewModel lendo o mesmo arquivo de recentes.
        var (window2, vm2, _, _) = Show();
        var recent = Assert.Single(vm2.RecentVaults);
        Assert.Equal(_keyFile, recent.KeyFilePath);
        Snapshot(window2, "7-recentes");

        vm2.OpenRecentCommand.Execute(recent);
        Assert.Equal(_pathB, vm2.OpenPath);
        Assert.Equal(_keyFile, vm2.OpenKeyFile);
        vm2.OpenPassword = PasswordB;
        await vm2.OpenVaultCommand.ExecuteAsync(null);
        Assert.Equal(2, vm2.Entries.Count);
        Assert.Null(vm2.OpenError);
    }

    private static async Task Tap(MainViewModel vm, string name)
    {
        vm.BrowserSelection = vm.DropboxFiles.Single(f => f.Name == name);
        await WaitUntilAsync(() => !vm.IsLoadingDropbox, "a pasta devia carregar");
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Dropbox_navegador_escolhe_banco_e_keyfile_e_recente_reabre_tudo()
    {
        var server = new FakeDropboxServer();
        server.Put("/Senhas/familia.kdbx", await File.ReadAllBytesAsync(_pathA));
        server.Put("/Senhas/compartilhado.kdbx", await File.ReadAllBytesAsync(_pathB));
        server.Put("/Senhas/leia-me.txt", [1]);
        server.Put("/Chaves/compartilhado.keyx", await File.ReadAllBytesAsync(_keyFile));
        server.Put("/Chaves/copia.kdbx", [1]);
        server.Put("/Fotos/x/foto.kdbx", [1]);

        var (window, vm, ui, _) = Show(server, PhoneWidth, PhoneHeight);
        vm.ShowOpenFormCommand.Execute(null);
        vm.IsDropboxSource = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.ShowDropboxConnect);
        Snapshot(window, "b1-dropbox-conectar");

        // Conectar abre o navegador de tela inteira, na raiz, para escolher o banco.
        await vm.ConnectDropboxCommand.ExecuteAsync(null);
        Assert.True(vm.DropboxConnected);
        Assert.Contains("code_challenge_method=S256", Assert.Single(ui.OpenedUris).Query);
        Assert.True(vm.ShowDropboxBrowserPage);
        Assert.Equal(["Chaves", "Fotos", "Senhas"], vm.DropboxFiles.Select(f => f.Name));
        Snapshot(window, "b2-navegador-raiz");

        await Tap(vm, "Senhas");
        Assert.Equal("/Senhas", vm.DropboxFolder);
        Assert.Equal(["compartilhado.kdbx", "familia.kdbx"], vm.DropboxFiles.Select(f => f.Name)); // .txt escondido
        Snapshot(window, "b3-navegador-pasta");

        // Voltar do sistema dentro do navegador sobe uma pasta; na raiz, fecha o navegador.
        Assert.True(vm.GoBack());
        await WaitUntilAsync(() => !vm.IsLoadingDropbox && vm.DropboxFolder == "", "devia subir para a raiz");
        Assert.Equal("", vm.DropboxFolder);
        await Tap(vm, "Senhas");

        await Tap(vm, "familia.kdbx");
        Assert.False(vm.IsDropboxBrowserOpen);
        Assert.True(vm.ShowUnlockPage);
        Assert.Equal("/Senhas/familia.kdbx", vm.SelectedDropboxFile?.Path);
        Snapshot(window, "b4-formulario-com-arquivo");
        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);

        // Segundo banco, com keyfile também no Dropbox.
        vm.ShowOpenFormCommand.Execute(null);
        vm.IsDropboxSource = true;
        await vm.OpenDropboxBrowserCommand.ExecuteAsync(null);
        Assert.Equal("/Senhas", vm.DropboxFolder); // lembra a última pasta
        await Tap(vm, "compartilhado.kdbx");

        await vm.BrowseKeyFileInDropboxCommand.ExecuteAsync(null);
        Assert.Equal("Escolher keyfile", vm.DropboxBrowserTitle);
        await vm.DropboxUpCommand.ExecuteAsync(null);
        await Tap(vm, "Chaves");
        Assert.Equal(["compartilhado.keyx"], vm.DropboxFiles.Select(f => f.Name)); // .kdbx não aparece como keyfile
        await Tap(vm, "compartilhado.keyx");
        Assert.True(vm.KeyFileIsRemote);
        Assert.Equal("Dropbox/Chaves/compartilhado.keyx", vm.OpenKeyFile);
        Snapshot(window, "b5-keyfile-do-dropbox");

        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.Equal(2, vm.Vaults.Count);
        Assert.Equal(4, vm.Entries.Count);

        // Recente guarda keyfile e origem: depois de bloquear, só falta a senha.
        var recent = vm.RecentVaults.Single(r => r.Path == "/Senhas/compartilhado.kdbx");
        Assert.Equal("dropbox", recent.KeyFileProviderId);
        await vm.LockAllCommand.ExecuteAsync(null);
        vm.OpenRecentCommand.Execute(recent);
        await Task.Delay(50);
        Assert.True(vm.KeyFileIsRemote);
        Assert.Equal("/Senhas/compartilhado.kdbx", vm.SelectedDropboxFile?.Path);
        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.Equal(2, vm.Entries.Count);

        await vm.DisconnectDropboxCommand.ExecuteAsync(null);
        Assert.False(vm.DropboxConnected);
        Assert.Null(await _secrets.GetAsync("dropbox/refresh-token"));
    }

    [AvaloniaFact]
    public async Task Seletor_do_sistema_abre_banco_e_keyfile_por_URI_de_documento()
    {
        // Simula o Android: o seletor devolve URIs content:// (podem ser do Google Drive, por exemplo).
        var docs = new FakeDocumentProvider();
        docs.Add("content://drive/doc/1", "compartilhado.kdbx", await File.ReadAllBytesAsync(_pathB));
        docs.Add("content://drive/doc/2", "compartilhado.keyx", await File.ReadAllBytesAsync(_keyFile));

        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight, documents: docs);
        vm.ShowOpenFormCommand.Execute(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/1"), "compartilhado.kdbx"));
        await vm.BrowseVaultFileCommand.ExecuteAsync(null);
        Assert.Equal("compartilhado.kdbx", vm.OpenPath);

        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/2"), "compartilhado.keyx"));
        await vm.BrowseKeyFileCommand.ExecuteAsync(null);
        Assert.True(vm.KeyFileIsRemote);
        Assert.Equal("compartilhado.keyx", vm.OpenKeyFile);
        Snapshot(window, "c1-documento");

        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.Equal("documento:compartilhado.kdbx", vm.Vaults.Single().Location.ToString());

        var recent = Assert.Single(vm.RecentVaults);
        Assert.Equal("compartilhado.kdbx", recent.ShownPath); // nome legível, não a URI
        await vm.LockAllCommand.ExecuteAsync(null);
        vm.OpenRecentCommand.Execute(recent);
        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.Equal(2, vm.Entries.Count);
    }

    [AvaloniaFact]
    public async Task Keyfile_online_sem_internet_explica_em_vez_de_falha_generica()
    {
        var docs = new FakeDocumentProvider();
        docs.Add("content://drive/doc/1", "compartilhado.kdbx", await File.ReadAllBytesAsync(_pathB));
        docs.Add("content://drive/doc/2", "compartilhado.keyx", await File.ReadAllBytesAsync(_keyFile));
        var (_, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight, documents: docs);
        vm.ShowOpenFormCommand.Execute(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/1"), "compartilhado.kdbx"));
        await vm.BrowseVaultFileCommand.ExecuteAsync(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/2"), "compartilhado.keyx"));
        await vm.BrowseKeyFileCommand.ExecuteAsync(null);

        docs.Online = false;
        docs.OfflineError = new System.Net.WebException("Connection failure");
        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);

        Assert.Empty(vm.Vaults);
        Assert.Contains("keyfile está num serviço online", vm.OpenError);
        Assert.DoesNotContain("Falha ao abrir o banco", vm.OpenError);
    }

    private sealed class PersistentSecrets : Vault.Storage.Secrets.ISecretStore
    {
        public Dictionary<string, string> Items { get; } = [];
        public bool IsPersistent => true;
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Items.GetValueOrDefault(key));
        public Task SetAsync(string key, string secret, CancellationToken ct = default) { Items[key] = secret; return Task.CompletedTask; }
        public Task DeleteAsync(string key, CancellationToken ct = default) { Items.Remove(key); return Task.CompletedTask; }
    }

    [AvaloniaFact]
    public async Task Keyfile_online_abre_offline_com_a_copia_do_cofre_e_some_ao_esquecer_o_recente()
    {
        var secrets = new PersistentSecrets();
        var keyFiles = new KeyFileCache(secrets);
        var docs = new FakeDocumentProvider();
        docs.Add("content://drive/doc/1", "compartilhado.kdbx", await File.ReadAllBytesAsync(_pathB));
        docs.Add("content://drive/doc/2", "compartilhado.keyx", await File.ReadAllBytesAsync(_keyFile));
        var cache = new FileOfflineCache(Path.Combine(_dir, "offline"));
        var (_, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight, documents: docs, offlineCache: cache, keyFiles: keyFiles);
        vm.ShowOpenFormCommand.Execute(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/1"), "compartilhado.kdbx"));
        await vm.BrowseVaultFileCommand.ExecuteAsync(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/2"), "compartilhado.keyx"));
        await vm.BrowseKeyFileCommand.ExecuteAsync(null);

        // Com internet: abre e guarda a cópia do keyfile no cofre.
        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.NotEmpty(secrets.Items);

        // Sem internet (erro cru do Android): bloqueia e abre de novo; keyfile e banco vêm das cópias.
        await vm.LockAllCommand.ExecuteAsync(null);
        docs.Online = false;
        docs.OfflineError = new System.Net.WebException("Connection failure");
        vm.OpenRecentCommand.Execute(Assert.Single(vm.RecentVaults));
        vm.OpenPassword = PasswordB;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.True(vm.Vaults.Single().IsOffline);
        Assert.Equal(2, vm.Entries.Count);

        // Esquecer o recente apaga a cópia do keyfile e a do banco.
        var offline = Path.Combine(_dir, "offline");
        Assert.NotEmpty(Directory.EnumerateFiles(offline));
        vm.ForgetRecentCommand.Execute(vm.RecentVaults.Single());
        await WaitUntilAsync(() => secrets.Items.Count == 0, "a cópia do keyfile devia ser apagada");
        await WaitUntilAsync(() => !Directory.EnumerateFiles(offline).Any(), "a cópia offline do banco devia ser apagada");
    }

    [AvaloniaFact]
    public async Task Desligar_as_copias_offline_apaga_a_copia_do_keyfile()
    {
        var secrets = new PersistentSecrets();
        var keyFiles = new KeyFileCache(secrets);
        await keyFiles.StoreAsync("documento", "content://x", [1, 2, 3]);
        var (_, vm, _, _) = Show(keyFiles: keyFiles, offlineCache: new FileOfflineCache(Path.Combine(_dir, "offline")));
        Assert.NotEmpty(secrets.Items);

        vm.OfflineCacheEnabled = false;
        await WaitUntilAsync(() => secrets.Items.Count == 0, "a cópia do keyfile devia ser apagada");
    }

    [AvaloniaFact]
    public void Sem_app_key_o_Dropbox_mostra_como_configurar()
    {
        var (window, vm, _, _) = Show(dropboxServer: null);
        vm.ShowOpenFormCommand.Execute(null);
        vm.IsDropboxSource = true;
        Assert.False(vm.DropboxAvailable);
        Assert.False(vm.ShowDropboxConnect);
        Assert.False(vm.OpenVaultCommand.CanExecute(null));
        Snapshot(window, "11-dropbox-sem-config");
    }

    [AvaloniaFact]
    public async Task Celular_navega_bancos_lista_detalhe_e_volta()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        Assert.False(vm.IsExpanded);
        Assert.True(vm.ShowVaultsPage);
        Snapshot(window, "m1-inicio");

        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = _pathB;
        vm.OpenKeyFile = _keyFile;
        Assert.True(vm.ShowUnlockPage);
        Snapshot(window, "m2-desbloquear");

        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        Assert.True(vm.ShowEntriesPage);
        Assert.True(vm.ShowVaultFilters);
        Snapshot(window, "m3-lista");

        // Filtro por banco.
        vm.SelectedVaultFilter = vm.VaultFilters.Single(f => f.Name == "compartilhado");
        Assert.All(vm.Entries, e => Assert.Equal("compartilhado", e.VaultName));
        Snapshot(window, "m4-filtro");
        vm.SelectedVaultFilter = vm.VaultFilters[0];
        Assert.Equal(4, vm.Entries.Count);

        // Copiar senha direto da lista (um toque).
        var gh = vm.Entries.Single(e => e.Title == "GitHub");
        var copy = FindButton(window, "Copiar senha", gh);
        copy.Command!.Execute(copy.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("gh-senha-falsa", ui.Clipboard);
        Assert.True(vm.IsSnackbarVisible);

        // Tocar na linha abre o detalhe; a senha só aparece quando pedida.
        vm.SelectedEntry = gh;
        Assert.True(vm.ShowDetailPage);
        Assert.DoesNotContain("gh-senha-falsa", vm.DetailPassword);
        vm.ToggleRevealPasswordCommand.Execute(null);
        Assert.Equal("gh-senha-falsa", vm.DetailPassword);
        Snapshot(window, "m5-detalhe");

        // Voltar: detalhe → lista (senha volta a ficar oculta) → sai do app (false).
        Assert.True(vm.GoBack());
        Assert.True(vm.ShowEntriesPage);
        Assert.False(vm.IsPasswordRevealed);
        vm.OpenVaultsPageCommand.Execute(null);
        Assert.True(vm.ShowVaultsPage);
        Snapshot(window, "m6-bancos");
        Assert.True(vm.GoBack());
        Assert.False(vm.GoBack());
    }

    [AvaloniaFact]
    public async Task Girar_para_largo_preserva_a_entrada_aberta()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.First();
        Assert.True(vm.ShowDetailPage);

        window.Width = 1000;
        window.Height = 640;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsExpanded);
        Assert.True(vm.ShowExpandedPanes);
        Assert.NotNull(vm.SelectedEntry); // continua selecionada, agora no painel de detalhe
    }

    [AvaloniaFact]
    public async Task Dropbox_sem_redirect_usa_codigo_detectado_ao_voltar_ao_app()
    {
        var server = new FakeDropboxServer();
        server.Put("/familia.kdbx", await File.ReadAllBytesAsync(_pathA));
        var (window, vm, ui, _) = Show(server, PhoneWidth, PhoneHeight, pasteCodeFlow: true);

        vm.ShowOpenFormCommand.Execute(null);
        vm.IsDropboxSource = true;
        await vm.ConnectDropboxCommand.ExecuteAsync(null);
        var authorize = Assert.Single(ui.OpenedUris);
        Assert.DoesNotContain("redirect_uri", authorize.Query); // o Dropbox mostra o código na página
        Assert.True(vm.ShowDropboxCodeEntry);
        Snapshot(window, "m7-dropbox-codigo");

        // Texto qualquer na área de transferência: ignorado.
        ui.Clipboard = "não é um código";
        await vm.OnAppActivatedAsync();
        Assert.False(vm.DropboxConnected);

        // Usuário copiou o código no navegador e voltou: conecta sozinho e limpa a área de transferência.
        ui.Clipboard = "AbCdEf0123456789_xyz-QWERTY";
        await vm.OnAppActivatedAsync();
        Assert.True(vm.DropboxConnected);
        Assert.Null(ui.Clipboard);
        Assert.True(vm.ShowDropboxBrowserPage);
        Assert.Equal(["familia.kdbx"], vm.DropboxFiles.Select(f => f.Name));
        Snapshot(window, "m8-dropbox-arquivos");
    }

    [AvaloniaFact]
    public async Task Detalhe_com_titulo_longo_nao_fica_coberto_pelos_botoes()
    {
        var path = Path.Combine(_dir, "titulo-longo.kdbx");
        await Task.Run(async () =>
        {
            using var vm0 = new VaultManager();
            using var c = new VaultCredentials(PasswordA);
            var v = await vm0.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), path), c, "Pessoal");
            vm0.AddEntry(v.Id, "Conta corrente do banco com um nome bem comprido para testar a quebra de linha", "u", "s", "https://x.com");
            await vm0.SaveAsync(v.Id);
        });
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, path, PasswordA);
        vm.SelectedEntry = vm.Entries.First();
        Dispatcher.UIThread.RunJobs();
        Snapshot(window, "detalhe-titulo-longo-celular");

        var title = window.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("title") && t.Text!.StartsWith("Conta corrente") && t.IsEffectivelyVisible);
        var mover = FindButton(window, "Mover entrada");
        var editar = FindButton(window, "Editar entrada");
        Avalonia.Rect Box(Control c) => new(Avalonia.VisualExtensions.TranslatePoint(c, new Avalonia.Point(0, 0), window) ?? default, c.Bounds.Size);

        Assert.False(Box(title).Intersects(Box(mover)), "o botão Mover não pode cobrir o título");
        Assert.False(Box(title).Intersects(Box(editar)), "o botão Editar não pode cobrir o título");
        Assert.True(Box(title).Right <= window.Bounds.Width, "o título não pode passar da tela");
        Assert.True(Box(editar).Right <= window.Bounds.Width, "os botões não podem passar da tela");
    }

    [AvaloniaFact]
    public async Task Tema_escuro_renderiza_lista_e_detalhe()
    {
        var app = Avalonia.Application.Current!;
        app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        try
        {
            // O app relê o tema das configurações ao iniciar; sem isto "seguir o sistema" sobrescreve o Dark acima.
            var store = new UserSettingsStore(Path.Combine(_dir, "settings-escuro.json"));
            store.Save(new UserSettings { Theme = "dark" });
            var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, settings: store);
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, app.RequestedThemeVariant);
            await OpenAsync(vm, _pathA, PasswordA);
            await OpenAsync(vm, _pathB, PasswordB, _keyFile);
            Snapshot(window, "d1-lista-escuro");
            vm.SelectedEntry = vm.Entries.First();
            Snapshot(window, "d2-detalhe-escuro");
            vm.SelectedEntry = null;
            vm.ShowOpenFormCommand.Execute(null);
            Snapshot(window, "d3-desbloquear-escuro");
            Assert.True(vm.ShowUnlockPage);
        }
        finally
        {
            app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Biometria, autofill e bloqueio automático

    private string KeyA => MainViewModel.VaultKey("local", _pathA);
    private string KeyB => MainViewModel.VaultKey("local", _pathB);

    [AvaloniaFact]
    public async Task Abrir_com_senha_cadastra_biometria_e_recente_abre_so_com_biometria()
    {
        var bio = new FakeQuickUnlock();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, quickUnlock: bio);

        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPath = _pathA;
        Assert.True(vm.ShowRememberBiometrics);
        Snapshot(window, "f1-lembrar-biometria");
        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.True(bio.IsEnrolled(KeyA));
        Assert.Equal(PasswordA, bio.StoredPassword(KeyA));
        Assert.False(bio.IsStrong(KeyA)); // padrão: digital ou rosto

        await vm.LockAllCommand.ExecuteAsync(null);
        Assert.True(vm.CanUnlockAllWithBiometrics);
        Snapshot(window, "f2-inicio-com-biometria");

        // Tocar no recente já pede a biometria e abre, sem digitar nada.
        var prompts = bio.Prompts;
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single());
        await WaitUntilAsync(() => vm.Vaults.Count == 1 && !vm.IsOpenFormVisible, "a biometria devia abrir o banco");
        Assert.Equal(prompts + 1, bio.Prompts);
        Assert.Single(vm.Vaults);
        Assert.False(vm.IsOpenFormVisible);
    }

    [AvaloniaFact]
    public async Task Um_unico_prompt_desbloqueia_todos_os_bancos()
    {
        var bio = new FakeQuickUnlock();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, quickUnlock: bio);
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        await vm.LockAllCommand.ExecuteAsync(null);
        Assert.Equal("Desbloquear 2 bancos com biometria", vm.UnlockAllWithBiometricsLabel);

        var prompts = bio.Prompts;
        await vm.UnlockAllWithBiometricsCommand.ExecuteAsync(null);
        Assert.Equal(prompts + 1, bio.Prompts);
        Assert.Equal(2, vm.Vaults.Count); // o B usa keyfile: o recente lembra do keyfile
        Assert.Equal(4, vm.Entries.Count);
        Assert.False(vm.CanUnlockAllWithBiometrics);
    }

    [AvaloniaFact]
    public async Task Nova_digital_ou_senha_trocada_descarta_a_biometria_guardada()
    {
        var bio = new FakeQuickUnlock();
        var (_, vm, _, _) = Show(quickUnlock: bio);
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        await vm.LockAllCommand.ExecuteAsync(null);

        // Biometria do aparelho mudou: a chave do A foi invalidada.
        bio.InvalidateOnNextUnlock.Add(KeyA);
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single(r => r.Path == _pathA));
        await WaitUntilAsync(() => vm.OpenError is not null, "devia avisar que a biometria mudou");
        Assert.False(bio.IsEnrolled(KeyA));
        Assert.Contains("biometria do aparelho mudou", vm.OpenError);

        // Senha do B trocada em outro dispositivo: a guardada falha e é descartada.
        bio.SetPassword(KeyB, "senha-antiga");
        vm.CancelOpenCommand.Execute(null);
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single(r => r.Path == _pathB));
        await WaitUntilAsync(() => vm.OpenError?.Contains("mudou") == true, "devia avisar que a senha mudou");
        Assert.False(bio.IsEnrolled(KeyB));
        Assert.Contains("senha deste banco mudou", vm.OpenError);
    }

    [AvaloniaFact]
    public async Task Cancelar_a_biometria_deixa_digitar_a_senha()
    {
        var bio = new FakeQuickUnlock();
        var (_, vm, _, _) = Show(quickUnlock: bio);
        await OpenAsync(vm, _pathA, PasswordA);
        await vm.LockAllCommand.ExecuteAsync(null);

        bio.UserCancels = true;
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single());
        await Task.Delay(100);
        Assert.Empty(vm.Vaults);
        Assert.True(vm.IsOpenFormVisible);
        Assert.Null(vm.OpenError);
        Assert.True(bio.IsEnrolled(KeyA)); // cancelar não apaga nada
    }

    [AvaloniaFact]
    public async Task Autofill_bloqueado_pede_biometria_busca_pelo_site_e_devolve_a_conta()
    {
        var bio = new FakeQuickUnlock();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, quickUnlock: bio);
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        await vm.LockAllCommand.ExecuteAsync(null);

        EntryRef? picked = null;
        var cancelled = false;
        vm.BeginAutofillPicking(new AutofillTarget("github.com", "github.com"), e => picked = e, () => cancelled = true);
        await WaitUntilAsync(() => vm.Vaults.Count == 2 && vm.Entries.Count == 2 && vm.ShowEntriesPage, "a biometria devia abrir os dois bancos");
        Assert.Equal(2, vm.Vaults.Count); // biometria abriu os dois
        Assert.Equal(["GitHub", "GitHub da org"], vm.Entries.Select(e => e.Title)); // dos dois bancos
        Assert.True(vm.ShowEntriesPage);
        Snapshot(window, "f3-autofill-escolher");

        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub da org");
        Assert.Equal("org-teste", picked?.UserName);
        Assert.False(vm.IsAutofillPicking);
        Assert.False(vm.ShowDetailPage); // escolher não abre o detalhe
        Assert.False(cancelled);

        // Voltar sem escolher cancela.
        vm.BeginAutofillPicking(new AutofillTarget("x.com", "x.com"), _ => { }, () => cancelled = true);
        Assert.True(vm.GoBack());
        Assert.True(cancelled);
        Assert.Equal("", vm.SearchText);
    }

    [AvaloniaFact]
    public async Task Bloqueia_sozinho_depois_de_5_minutos_em_segundo_plano()
    {
        var (_, vm, ui, time) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await vm.CopyPasswordCommand.ExecuteAsync(vm.Entries.First());

        vm.OnAppDeactivated();
        time.Advance(TimeSpan.FromMinutes(4));
        vm.OnAppActivatedForeground();
        Assert.Single(vm.Vaults); // 4 min: continua aberto

        vm.OnAppDeactivated();
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.True(vm.EnforceAutoLock()); // ex.: o serviço de autofill consultando em segundo plano
        await WaitUntilAsync(() => vm.Vaults.Count == 0 && ui.Clipboard is null, "devia bloquear e limpar a área de transferência");
    }

    [AvaloniaFact]
    public async Task Cria_entrada_nova_no_banco_escolhido_e_grava_no_arquivo()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);

        vm.NewEntryCommand.Execute(null);
        Assert.True(vm.IsEditing);
        Assert.True(vm.ShowVaultPicker);
        vm.EditVault = vm.Vaults.Single(v => v.Location.Path == _pathB);

        // Título vazio não grava.
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vm.IsEditing);
        Assert.NotNull(vm.EditError);

        vm.EditTitle = "Spotify";
        vm.EditUserName = "casa@example.com";
        vm.EditPassword = "spotify-senha-falsa";
        vm.EditUrl = "https://spotify.com";
        Snapshot(window, "edicao-nova-desktop");
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.False(vm.IsEditing);
        Assert.Equal("Spotify", vm.SelectedEntry?.Title);
        Assert.Equal("", vm.EditPassword); // não deixa a senha pendurada

        // Gravou de verdade: outro gerenciador abre o arquivo e acha a entrada.
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordB, _keyFile);
            await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathB), cred);
            var e = check.Search("Spotify").Single();
            Assert.Equal("spotify-senha-falsa", check.ReadField(e));
        });
    }

    [AvaloniaFact]
    public async Task Edita_entrada_e_cancelar_nao_altera_nada()
    {
        var (window, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");

        vm.EditSelectedCommand.Execute(null);
        Assert.Equal("gh-senha-falsa", vm.EditPassword);
        vm.EditTitle = "Mudou e desistiu";
        Snapshot(window, "edicao-editar-desktop");
        vm.CancelEditCommand.Execute(null);
        Assert.Equal("GitHub", vm.SelectedEntry!.Title);

        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "GitHub Pessoal";
        vm.EditPassword = "gh-senha-nova";
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.Equal("GitHub Pessoal", vm.SelectedEntry!.Title);
        await vm.CopySelectedPasswordCommand.ExecuteAsync(null);
        Assert.Equal("gh-senha-nova", ui.Clipboard);
    }

    [AvaloniaFact]
    public async Task Aviso_de_progresso_enquanto_grava_entrada_sincroniza_e_mexe_em_pasta()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        var a = vm.Vaults.Single();
        // Registra os avisos em vez de olhar logo depois de começar: a operação pode terminar antes da linha seguinte.
        var shown = new List<string>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.WorkingMessage) && vm.WorkingMessage is { } m) shown.Add(m); };

        // Salvar entrada: o aviso aparece durante a gravação e sai quando ela termina.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "GitHub Pessoal";
        var save = vm.SaveEditCommand.ExecuteAsync(null);
        await save;
        Assert.Contains("Salvando “GitHub Pessoal”…", shown);
        Assert.False(vm.IsWorking);
        Assert.Equal("“GitHub Pessoal” salva.", vm.StatusMessage);

        // Sincronizar agora.
        var sync = vm.SyncVaultCommand.ExecuteAsync(a);
        await sync;
        Assert.Contains("Sincronizando “pessoal”…", shown);
        Assert.False(vm.IsWorking);

        // Pasta: criar e renomear.
        vm.BrowseVaultCommand.Execute(a);
        var create = vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        await create;
        Assert.Contains("Criando a pasta…", shown);
        var n = vm.FolderRows.Single(r => r.IsRenaming);
        n.NameDraft = "Trabalho";
        var rename = n.CommitRenameCommand.ExecuteAsync(null);
        await rename;
        Assert.Contains("Criando “Trabalho”…", shown);
        Assert.False(vm.IsWorking);
        Assert.Equal("Pasta “Trabalho” criada.", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Sincronizacao_de_fundo_nao_confunde_a_propria_gravacao_com_novidade_nem_derruba_o_nome_sendo_digitado()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());
        await vm.SyncPendingAsync();

        // A janela ganha o foco enquanto o próprio usuário grava: não é novidade de outro aparelho.
        var create = vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        var background = vm.SyncPendingAsync();
        await create;
        await background;
        Assert.DoesNotContain("outro dispositivo", vm.StatusMessage);
        vm.FolderRows.Single(r => r.IsRenaming).NameDraft = "Traba"; // ainda digitando

        // Agora outro aparelho grava de verdade: a lista é remontada e o que estava sendo digitado continua lá.
        await Task.Run(async () =>
        {
            using var outro = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await outro.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            outro.AddEntry(v.Id, "Gravada no celular", "u", "p");
            await outro.SaveAsync(v.Id);
        });
        await vm.SyncPendingAsync();
        await WaitUntilAsync(() => vm.Entries.Any(e => e.Title == "Gravada no celular"), "a entrada gravada no outro aparelho devia chegar");
        Assert.Contains("outro dispositivo", vm.StatusMessage);
        var row = vm.FolderRows.Single(r => r.IsRenaming);
        Assert.Equal("Traba", row.NameDraft);
        row.NameDraft = "Trabalho";
        await row.CommitRenameCommand.ExecuteAsync(null);
        Assert.Equal("Pasta “Trabalho” criada.", vm.StatusMessage);
        Assert.DoesNotContain(vm.FolderRows, r => r.IsRenaming);
    }

    [AvaloniaFact]
    public async Task Lixeira_restaura_apaga_de_vez_e_esvazia()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenRecycleBinCommand.Execute(null);
        Assert.True(vm.ShowRecycleBinPage);
        Assert.True(vm.RecycleBinIsEmpty);
        Snapshot(window, "lixeira-vazia-celular");
        Assert.True(vm.GoBack());
        Assert.False(vm.IsRecycleBinOpen);

        async Task DeleteAsync(string title)
        {
            vm.SelectedEntry = vm.Entries.Single(e => e.Title == title);
            vm.EditSelectedCommand.Execute(null);
            await vm.DeleteEntryCommand.ExecuteAsync(null);
            await vm.DeleteEntryCommand.ExecuteAsync(null);
        }
        await DeleteAsync("E-mail");
        await DeleteAsync("GitHub");
        Assert.Empty(vm.Entries);

        vm.OpenRecycleBinCommand.Execute(null);
        var section = Assert.Single(vm.RecycleBinSections);
        Assert.Equal(["GitHub", "E-mail"], section.Rows.Select(r => r.Title)); // a excluída por último primeiro
        Assert.Contains("estava em pessoal", section.Rows[0].Origin);
        Snapshot(window, "lixeira-celular");

        // Restaurar: volta para a lista e sai da lixeira.
        await vm.RestoreFromRecycleBinCommand.ExecuteAsync(section.Rows.Single(r => r.Title == "E-mail"));
        Assert.Contains("restaurada", vm.StatusMessage);
        Assert.Equal(["E-mail"], vm.Entries.Select(e => e.Title));
        Assert.Equal(["GitHub"], vm.RecycleBinSections.Single().Rows.Select(r => r.Title));

        // Apagar de vez: pede confirmação na linha.
        var row = vm.RecycleBinSections.Single().Rows.Single();
        row.AskDeleteCommand.Execute(null);
        Assert.True(row.IsConfirmingDelete);
        Snapshot(window, "lixeira-confirmar-celular");
        await vm.DeleteFromRecycleBinCommand.ExecuteAsync(row);
        Assert.True(vm.RecycleBinIsEmpty);

        // Esvaziar a lixeira inteira do banco.
        await DeleteAsync("E-mail");
        vm.OpenRecycleBinCommand.Execute(null);
        await vm.EmptyRecycleBinCommand.ExecuteAsync(vm.RecycleBinSections.Single());
        Assert.Contains("esvaziada", vm.StatusMessage);
        Assert.True(vm.RecycleBinIsEmpty);

        // No arquivo: nada sobrou, nem na lixeira.
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            Assert.Empty(check.Search(""));
            Assert.Empty(check.ListRecycleBin(v.Id));
        });

        // No desktop a lixeira é um diálogo.
        window.Width = 1000;
        vm.UpdateWidth(1000);
        Assert.True(vm.ShowRecycleBinDialog);
        Snapshot(window, "lixeira-vazia-desktop");
    }

    [AvaloniaFact]
    public async Task Excluir_pede_confirmacao_e_a_entrada_some_da_lista()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "E-mail");
        vm.EditSelectedCommand.Execute(null);

        await vm.DeleteEntryCommand.ExecuteAsync(null);
        Assert.True(vm.IsConfirmingDelete);
        Assert.Equal(2, vm.Entries.Count); // ainda não excluiu

        await vm.DeleteEntryCommand.ExecuteAsync(null);
        Assert.False(vm.IsEditing);
        Assert.Null(vm.SelectedEntry);
        Assert.Equal(["GitHub"], vm.Entries.Select(e => e.Title));
    }

    [AvaloniaFact]
    public async Task Edicao_no_celular_ocupa_a_tela_e_voltar_cancela()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);

        FindButton(window, "Nova entrada").Command!.Execute(null);
        Assert.True(vm.ShowEditPage);
        Assert.False(vm.ShowEntriesPage);
        vm.EditTitle = "Teste no celular";
        Snapshot(window, "edicao-nova-celular");

        // Com alterações, o primeiro "voltar" só avisa (ninguém perde o que digitou por um toque sem querer)...
        Assert.True(vm.GoBack());
        Assert.True(vm.IsEditing);
        Assert.Contains("não salvas", vm.StatusMessage);
        // ...e o segundo descarta.
        Assert.True(vm.GoBack());
        Assert.False(vm.IsEditing);
        Assert.True(vm.ShowEntriesPage);
        Assert.Equal(2, vm.Entries.Count);
    }

    [AvaloniaFact]
    public async Task Voltar_sem_alteracoes_sai_direto_e_o_aviso_vence_depois_de_cinco_segundos()
    {
        var (_, vm, _, time) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);

        vm.NewEntryCommand.Execute(null);
        Assert.True(vm.GoBack());          // nada digitado: sai na hora
        Assert.False(vm.IsEditing);

        vm.NewEntryCommand.Execute(null);
        vm.EditTitle = "Rascunho";
        Assert.True(vm.GoBack());          // avisa
        Assert.True(vm.IsEditing);
        time.Advance(TimeSpan.FromSeconds(6));
        Assert.True(vm.GoBack());          // o aviso venceu: avisa de novo em vez de descartar
        Assert.True(vm.IsEditing);
        Assert.True(vm.GoBack());          // confirmado dentro da janela
        Assert.False(vm.IsEditing);

        // Desfazer a alteração também zera o "sujo": sai direto.
        vm.NewEntryCommand.Execute(null);
        vm.EditTitle = "A";
        vm.EditTitle = "";
        Assert.True(vm.GoBack());
        Assert.False(vm.IsEditing);
    }

    [AvaloniaFact]
    public async Task Voltar_no_formulario_de_abrir_banco_com_senha_digitada_pede_confirmacao()
    {
        var (_, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        vm.ShowOpenFormCommand.Execute(null);
        vm.OpenPassword = "segredo-de-teste";
        Assert.True(vm.GoBack());
        Assert.True(vm.IsOpenFormVisible);
        Assert.Contains("descartado", vm.StatusMessage);
        Assert.True(vm.GoBack());
        Assert.False(vm.IsOpenFormVisible);
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Nova_pasta_diz_criada_e_renomear_continua_dizendo_renomeado()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());

        await vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        var nova = vm.FolderRows.Single(r => r.IsRenaming);
        nova.NameDraft = "Trabalho";
        await nova.CommitRenameCommand.ExecuteAsync(null);
        Assert.Contains("criada", vm.StatusMessage);

        var existente = vm.FolderRows.Single();
        existente.StartRenameCommand.Execute(null);
        existente.NameDraft = "Projetos";
        await existente.CommitRenameCommand.ExecuteAsync(null);
        Assert.Contains("renomeado", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Gerador_preenche_a_senha_e_respeita_as_opcoes()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.NewEntryCommand.Execute(null);

        FindButton(window, "Gerador de senhas").Command!.Execute(null);
        Assert.True(vm.IsGeneratorOpen);
        vm.GenLength = 24;
        vm.GenSymbols = false;
        FindButton(window, "Gerar senha").Command!.Execute(null);
        Snapshot(window, "edicao-gerador-celular");

        Assert.Equal(24, vm.EditPassword.Length);
        Assert.All(vm.EditPassword, c => Assert.True(char.IsAsciiLetterOrDigit(c)));
        Assert.True(vm.IsEditPasswordVisible);

        // Sem nenhum tipo marcado: avisa e não troca a senha.
        var antes = vm.EditPassword;
        vm.GenLower = vm.GenUpper = vm.GenDigits = false;
        vm.GeneratePasswordCommand.Execute(null);
        Assert.NotNull(vm.EditError);
        Assert.Equal(antes, vm.EditPassword);
    }

    [AvaloniaFact]
    public async Task Salvar_senha_do_autofill_cria_entrada_nova_e_avisa_quem_chamou()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        bool? result = null;

        vm.BeginSaveFromAutofill(new SaveCandidate("https://loja.example.com", "loja.example.com", "ana@example.com",
            "loja-senha-falsa"), saved => result = saved);
        Assert.True(vm.IsEditing);
        Assert.True(vm.IsNewEntry);
        Assert.Equal("loja.example.com", vm.EditTitle);
        Assert.Equal("ana@example.com", vm.EditUserName);
        Assert.Equal("https://loja.example.com", vm.EditUrl);
        Snapshot(window, "autofill-salvar-celular");

        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(result);
        Assert.False(vm.IsSavingFromAutofill);
        var entry = vm.Entries.Single(e => e.Title == "loja.example.com");
        await vm.CopyPasswordCommand.ExecuteAsync(entry);
        Assert.Equal("loja-senha-falsa", ui.Clipboard);
    }

    [AvaloniaFact]
    public async Task Salvar_senha_do_autofill_atualiza_entrada_existente_do_mesmo_usuario()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        bool? result = null;

        vm.BeginSaveFromAutofill(new SaveCandidate("https://github.com", "github.com", "rafael-teste", "gh-senha-trocada"),
            saved => result = saved);
        Assert.True(vm.IsEditing);
        Assert.False(vm.IsNewEntry); // atualização, não duplicata
        Assert.Equal("GitHub", vm.EditTitle);
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.True(result);
        Assert.Equal(2, vm.Entries.Count);
        await vm.CopyPasswordCommand.ExecuteAsync(vm.Entries.Single(e => e.Title == "GitHub"));
        Assert.Equal("gh-senha-trocada", ui.Clipboard);
    }

    [AvaloniaFact]
    public async Task Salvar_senha_do_autofill_ignora_senha_igual_e_cancelar_nao_grava()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        bool? result = null;

        vm.BeginSaveFromAutofill(new SaveCandidate("https://github.com", "github.com", "rafael-teste", "gh-senha-falsa"),
            saved => result = saved);
        Assert.False(vm.IsEditing); // nada mudou: não incomoda o usuário
        Assert.False(result);

        result = null;
        vm.BeginSaveFromAutofill(new SaveCandidate("https://novo.example", "novo.example", "x", "y-senha-falsa"),
            saved => result = saved);
        Assert.True(vm.IsEditing);
        Assert.True(vm.GoBack());
        Assert.False(result);
        Assert.DoesNotContain(vm.Entries, e => e.Title == "novo.example");
    }

    [AvaloniaFact]
    public async Task Salvar_senha_do_autofill_com_bancos_bloqueados_espera_o_desbloqueio()
    {
        var (_, vm, _, _) = Show();
        bool? result = null;
        vm.BeginSaveFromAutofill(new SaveCandidate("https://novo.example", "novo.example", "x", "y-senha-falsa"),
            saved => result = saved);
        Assert.False(vm.IsEditing);

        await OpenAsync(vm, _pathA, PasswordA);
        Assert.True(vm.IsEditing); // abriu o banco: o formulário aparece pré-preenchido
        Assert.Null(result);
    }

    [AvaloniaFact]
    public async Task Cria_banco_novo_local_valida_campos_grava_e_deixa_aberto()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        var novo = Path.Combine(_dir, "novo.kdbx");

        FindButton(window, "Criar banco").Command!.Execute(null);
        Assert.True(vm.IsCreatingVault);
        Assert.True(vm.ShowUnlockPage);
        Assert.Equal("Criar banco", vm.OpenFormTitle);
        Snapshot(window, "criar-banco-celular");

        // Validações, uma por vez.
        await vm.CreateVaultCommand.ExecuteAsync(null);
        Assert.Equal("Dê um nome ao banco.", vm.OpenError);
        vm.OpenDisplayName = "Novo banco";
        await vm.CreateVaultCommand.ExecuteAsync(null);
        Assert.Equal("Escolha onde salvar o arquivo do banco.", vm.OpenError);

        ui.NextCreates.Enqueue(new PickedFile(novo, null, "novo.kdbx"));
        await vm.ChooseCreateTargetCommand.ExecuteAsync(null);
        Assert.Equal("novo.kdbx", vm.CreateTargetDisplay);
        await vm.CreateVaultCommand.ExecuteAsync(null);
        Assert.Equal("Informe a senha mestra.", vm.OpenError);
        vm.OpenPassword = "senha-nova-falsa";
        vm.CreatePasswordConfirm = "outra-coisa";
        await vm.CreateVaultCommand.ExecuteAsync(null);
        Assert.Equal("As senhas não conferem.", vm.OpenError);
        Assert.False(File.Exists(novo));

        vm.CreatePasswordConfirm = "senha-nova-falsa";
        await vm.CreateVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.False(vm.IsCreatingVault);
        Assert.Equal("Novo banco", Assert.Single(vm.Vaults).DisplayName);
        Assert.Equal("", vm.OpenPassword);
        Assert.Contains(vm.RecentVaults, r => r.Path == novo);

        // Dá para usar de imediato: cria uma entrada e grava.
        vm.NewEntryCommand.Execute(null);
        vm.EditTitle = "Primeira";
        vm.EditPassword = "x-senha-falsa";
        await vm.SaveEditCommand.ExecuteAsync(null);

        // O arquivo é um KDBX válido que abre com a senha escolhida.
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials("senha-nova-falsa");
            await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), novo), cred);
            Assert.Equal("x-senha-falsa", check.ReadField(check.Search("Primeira").Single()));
        });
    }

    [AvaloniaFact]
    public async Task Criar_banco_nao_sobrescreve_arquivo_existente_com_conteudo()
    {
        var (_, vm, ui, _) = Show();
        var antes = await File.ReadAllBytesAsync(_pathA);

        vm.ShowCreateFormCommand.Execute(null);
        vm.OpenDisplayName = "Tentativa";
        vm.OpenPassword = "s";
        vm.CreatePasswordConfirm = "s";
        ui.NextCreates.Enqueue(new PickedFile(_pathA, null, "pessoal.kdbx"));
        await vm.ChooseCreateTargetCommand.ExecuteAsync(null);
        await vm.CreateVaultCommand.ExecuteAsync(null);

        Assert.Contains("Já existe um arquivo", vm.OpenError);
        Assert.Empty(vm.Vaults);
        Assert.Equal(antes, await File.ReadAllBytesAsync(_pathA));
    }

    [AvaloniaFact]
    public async Task Cria_banco_novo_no_dropbox_escolhendo_a_pasta()
    {
        var server = new FakeDropboxServer();
        server.Put("/Senhas/familia.kdbx", await File.ReadAllBytesAsync(_pathA));
        var (window, vm, _, _) = Show(server, PhoneWidth, PhoneHeight);

        vm.ShowCreateFormCommand.Execute(null);
        vm.IsDropboxSource = true;
        await vm.ConnectDropboxCommand.ExecuteAsync(null);
        Assert.True(vm.DropboxConnected);
        Assert.False(vm.IsDropboxBrowserOpen); // criando: não abre o navegador de arquivos sozinho
        Assert.True(vm.ShowDropboxCreateFolder);
        Snapshot(window, "criar-banco-dropbox");

        await vm.ChooseCreateDropboxFolderCommand.ExecuteAsync(null);
        Assert.Equal("Escolher pasta", vm.DropboxBrowserTitle);
        Assert.Equal(["Senhas"], vm.DropboxFiles.Select(f => f.Name));
        await Tap(vm, "Senhas");
        Assert.Equal([], vm.DropboxFiles.Select(f => f.Name)); // só pastas: o .kdbx não aparece
        Snapshot(window, "criar-banco-dropbox-pasta");
        vm.UseDropboxFolderCommand.Execute(null);
        Assert.Equal("Dropbox/Senhas", vm.CreateDropboxFolderDisplay);

        vm.OpenDisplayName = "Trabalho";
        vm.OpenPassword = vm.CreatePasswordConfirm = "senha-trabalho-falsa";
        await vm.CreateVaultCommand.ExecuteAsync(null);

        Assert.Null(vm.OpenError);
        Assert.Equal("/Senhas/Trabalho.kdbx", Assert.Single(vm.Vaults).Location.Path);
        Assert.NotEmpty(server.Get("/Senhas/Trabalho.kdbx"));
    }

    [AvaloniaFact]
    public async Task Autofill_lembra_a_conta_escolhida_para_o_app()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        const string App = "androidapp://br.exemplo.app";
        Assert.Empty(vm.FindForAutofill(App, null));

        EntryRef? picked = null;
        vm.BeginAutofillPicking(new AutofillTarget("Exemplo", "Exemplo", App), e => picked = e, () => { });
        vm.SearchText = ""; // o modo autofill começa buscando pelo nome do app; aqui listamos tudo
        Assert.True(vm.CanRememberAutofillChoice);
        Assert.True(vm.AutofillRememberChoice); // vem marcado
        Snapshot(window, "autofill-lembrar-conta");
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");

        Assert.Equal("GitHub", picked?.Title);
        Assert.Equal("GitHub", Assert.Single(vm.FindForAutofill(App, null)).Title); // agora sugere direto
        Assert.Contains("associada a Exemplo", vm.StatusMessage);

        // A gravação roda em segundo plano: o arquivo passa a conter a associação.
        for (int i = 0; i < 50; i++)
        {
            await Task.Delay(100);
            var found = await Task.Run(async () =>
            {
                using var check = new VaultManager();
                using var cred = new VaultCredentials(PasswordA);
                await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
                return check.FindByUrl(App).Count;
            });
            if (found == 1) return;
        }
        Assert.Fail("A associação não foi gravada no arquivo.");
    }

    [AvaloniaFact]
    public async Task Autofill_sem_marcar_lembrar_nao_associa_nada()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        const string App = "androidapp://br.exemplo.app";

        vm.BeginAutofillPicking(new AutofillTarget("Exemplo", "Exemplo", App), _ => { }, () => { });
        vm.SearchText = "";
        vm.AutofillRememberChoice = false;
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.Empty(vm.FindForAutofill(App, null));
    }

    [AvaloniaFact]
    public async Task Formulario_adiciona_e_remove_apps_associados_e_o_detalhe_mostra()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.False(vm.DetailHasExtraUrls);

        vm.EditSelectedCommand.Execute(null);
        vm.NewExtraUrl = "com.github.android"; // nome de pacote: vira androidapp://
        vm.AddExtraUrlCommand.Execute(null);
        vm.NewExtraUrl = "gist.example.org";   // domínio fica como está
        vm.AddExtraUrlCommand.Execute(null);
        Assert.Equal(["androidapp://com.github.android", "gist.example.org"], vm.EditExtraUrls);
        Snapshot(window, "edicao-associados-desktop");
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.True(vm.DetailHasExtraUrls); // mesma entrada: o detalhe foi relido
        Assert.Equal(2, vm.DetailExtraUrls.Count);
        Assert.Single(vm.FindForAutofill("androidapp://com.github.android", null));

        vm.EditSelectedCommand.Execute(null);
        vm.RemoveExtraUrlCommand.Execute("androidapp://com.github.android");
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Equal(["gist.example.org"], vm.DetailExtraUrls);
        Assert.Empty(vm.FindForAutofill("androidapp://com.github.android", null));
    }

    private const string RfcSecret = "otpauth://totp/GitHub?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8&period=30";

    [AvaloniaFact]
    public async Task Detalhe_completo_grupo_tags_validade_campos_personalizados_e_anexo()
    {
        var (window, vm, ui, time) = Show(width: 1000, height: 1100);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.GroupFilter = null; // o banco abre na raiz; aqui interessa ver a entrada mesmo depois de mudá-la de grupo
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        // Grupo novo e escolhido; tags; validade em 10 dias; campos; anexo; TOTP.
        vm.NewGroupName = "Redes";
        vm.CreateGroupCommand.Execute(null);
        Assert.Equal("Redes", vm.EditGroup?.Name);
        vm.EditTags = "trabalho, dev ; trabalho";
        vm.EditExpires = true;
        vm.EditExpiryDate = time.GetUtcNow().Date.AddDays(10);
        vm.AddCustomFieldCommand.Execute(null);
        vm.AddCustomFieldCommand.Execute(null);
        vm.EditCustomFields[0].Name = "Servidor";
        vm.EditCustomFields[0].Value = "srv.example.com";
        vm.EditCustomFields[1].Name = "PIN";
        vm.EditCustomFields[1].Value = "4321";
        vm.EditCustomFields[1].IsProtected = true;
        var anexo = Path.Combine(_dir, "chave.txt");
        await File.WriteAllBytesAsync(anexo, [1, 2, 3, 4, 5, 6]);
        ui.NextPicks.Enqueue(new PickedFile(anexo, null, "chave.txt"));
        await vm.AddAttachmentCommand.ExecuteAsync(null);
        vm.EditTotp = RfcSecret;
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Null(vm.EditError);

        Assert.Equal("pessoal / Redes", vm.DetailGroupPath);
        Assert.Equal(["dev", "trabalho"], vm.DetailTags);
        Assert.True(vm.DetailExpiryWarn);
        Assert.Contains("dias", vm.DetailExpiryText);
        Assert.Equal(["Servidor", "PIN"], vm.DetailCustomFields.Select(f => f.Name).Order().Reverse());
        var pin = vm.DetailCustomFields.Single(f => f.Name == "PIN");
        Assert.NotEqual("4321", pin.Display); // protegido: oculto
        vm.ToggleRevealFieldCommand.Execute(pin);
        Assert.Equal("4321", pin.Display);
        await vm.CopyFieldCommand.ExecuteAsync(vm.DetailCustomFields.Single(f => f.Name == "Servidor"));
        Assert.Equal("srv.example.com", ui.Clipboard);
        var a = Assert.Single(vm.DetailAttachments);
        Assert.Equal(("chave.txt", 6L), (a.Name, a.Size));
        Assert.True(vm.DetailHasTotp);
        Assert.Equal(1, vm.DetailHistory.Count); // a edição guardou a versão anterior
        Snapshot(window, "detalhe-completo-desktop");

        // Exportar o anexo ("salvar como").
        var saida = Path.Combine(_dir, "saida.txt");
        ui.NextCreates.Enqueue(new PickedFile(saida, null, "saida.txt"));
        await vm.SaveAttachmentCommand.ExecuteAsync(a);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, await File.ReadAllBytesAsync(saida));

        // Formulário de novo: tudo volta preenchido, e editar sem mexer não gera nova versão.
        vm.EditSelectedCommand.Execute(null);
        Assert.Equal("Redes", vm.EditGroup?.Name);
        Assert.Equal("dev, trabalho", vm.EditTags);
        Assert.True(vm.EditExpires);
        Assert.Equal(2, vm.EditCustomFields.Count);
        Assert.Equal("4321", vm.EditCustomFields.Single(f => f.Name == "PIN").Value);
        Assert.Equal(RfcSecret.Length > 0, vm.EditTotp.Length > 0);
        Snapshot(window, "edicao-completa-desktop");
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Equal(1, vm.DetailHistory.Count);
    }

    [AvaloniaFact]
    public async Task Totp_mostra_o_codigo_e_renova_com_o_relogio()
    {
        var (window, vm, ui, time) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTotp = RfcSecret;
        await vm.SaveEditCommand.ExecuteAsync(null);

        vm.SelectedEntry = null; // para o timer antes de pular o relógio falso (senão ele dispara milhões de vezes)
        time.SetUtcNow(DateTimeOffset.FromUnixTimeSeconds(1111111109)); // vetor do RFC 6238: 07081804
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.True(vm.DetailHasTotp);
        Assert.Equal("0708 1804", vm.TotpDisplay);
        Assert.Equal("1 s", vm.TotpSecondsText);
        Snapshot(window, "detalhe-totp-celular");

        await vm.CopyTotpCommand.ExecuteAsync(null);
        Assert.Equal("07081804", ui.Clipboard);

        time.Advance(TimeSpan.FromSeconds(2)); // virou o período (vetor 14050471): o timer atualiza sozinho
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("1405 0471", vm.TotpDisplay);
        Assert.Equal("29 s", vm.TotpSecondsText);

        vm.SelectedEntry = null; // sai do detalhe: o relógio para
        Assert.False(vm.DetailHasTotp);
        Assert.Equal("", vm.TotpDisplay);
    }

    [AvaloniaFact]
    public async Task Senha_revelada_colore_numeros_e_simbolos_e_abre_letra_por_letra()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditPassword = "Il1|O0o-8#zq";
        await vm.SaveEditCommand.ExecuteAsync(null);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");

        // Oculta: a máscara não é colorida.
        Dispatcher.UIThread.RunJobs();
        var text = window.GetVisualDescendants().OfType<Kavra.Controls.SecretText>().First(t => t.Name == "DetailPasswordText");
        Assert.Null(text.Inlines);

        // Revelada: trechos letra/número/símbolo, na fonte de senhas.
        vm.ToggleRevealPasswordCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Il", "1", "|", "O", "0", "o", "-", "8", "#", "zq"], text.Inlines!.OfType<Run>().Select(r => r.Text));
        Assert.Contains("Atkinson Hyperlegible Mono", text.FontFamily.ToString());
        Snapshot(window, "detalhe-senha-colorida-celular");

        // Desligar a opção nas configurações tira as cores.
        vm.ColorizePasswords = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(text.Inlines);
        Assert.Equal("Il1|O0o-8#zq", text.Text);
        vm.ColorizePasswords = true;

        // Letra por letra: uma casa por caractere, com tipo; voltar fecha e descarta.
        FindButton(window, "Ver a senha letra por letra").Command!.Execute(null);
        Assert.True(vm.ShowLettersPage);
        Assert.Equal(12, vm.LetterCells.Count);
        Assert.Equal(new LetterCell("I", 1, "maiúscula", false, false), vm.LetterCells[0]);
        Assert.Equal(new LetterCell("l", 2, "minúscula", false, false), vm.LetterCells[1]);
        Assert.Equal(new LetterCell("1", 3, "número", true, false), vm.LetterCells[2]);
        Assert.Equal(new LetterCell("|", 4, "símbolo", false, true), vm.LetterCells[3]);
        Snapshot(window, "letra-por-letra-celular");
        Assert.True(vm.GoBack());
        Assert.False(vm.IsLettersOpen);
        Assert.Empty(vm.LetterCells);

        // Trocar de entrada (ou bloquear) também fecha.
        vm.OpenLettersCommand.Execute(null);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "E-mail");
        Assert.False(vm.IsLettersOpen);
        Assert.Empty(vm.LetterCells);
    }

    [AvaloniaFact]
    public void Todos_os_icones_do_KeePass_e_logos_existem_e_desenham()
    {
        var app = Avalonia.Application.Current!;
        foreach (var i in Kavra.Controls.KeePassIcons.All)
            Assert.True(app.TryGetResource(i.ResourceKey, null, out var g) && g is Avalonia.Media.Geometry, i.ResourceKey);
        Assert.Equal(Kavra.Controls.KeePassIcons.Count, Kavra.Controls.KeePassIcons.All.Count);
        foreach (var b in Vault.Core.Icons.BrandCatalog.All)
            Assert.True(app.TryGetResource("Brand_" + b.Slug, null, out var g) && g is Avalonia.Media.Geometry geo
                        && geo.Bounds.Width > 0, b.Slug);
    }

    [AvaloniaFact]
    public async Task Icone_da_entrada_segue_a_configuracao()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        Kavra.Controls.ItemIcon Icon(string title)
        {
            Dispatcher.UIThread.RunJobs();
            return window.GetVisualDescendants().OfType<Kavra.Controls.ItemIcon>().First(i => i.Entry?.Title == title && i.IsEffectivelyVisible);
        }

        // Logos (padrão): GitHub ganha o logo; E-mail (site desconhecido) fica com a chave.
        Assert.Equal(0, vm.SelectedIconMode.Value);
        Assert.Equal(Avalonia.Media.Color.Parse("#181717"), ((Avalonia.Media.ISolidColorBrush)Icon("GitHub").Background!).Color);
        Assert.IsType<PathIcon>(Icon("E-mail").Child);

        // Ícone escolhido vence o logo.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        var edited = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.Equal(0, edited.IconId);

        // Letra: a inicial, como antes.
        vm.SelectedIconMode = vm.IconModeChoices[2];
        Assert.Equal("G", Assert.IsType<TextBlock>(Icon("GitHub").Child).Text);
        vm.SelectedIconMode = vm.IconModeChoices[0];
        Snapshot(window, "icones-lista-desktop");
    }

    [AvaloniaFact]
    public async Task Escolher_icone_da_entrada_e_da_pasta()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        // Abre pelo ícone do formulário; busca filtra; escolhe "Banco" e a cor verde.
        FindButton(window, "Trocar o ícone da entrada").Command!.Execute(null);
        Assert.True(vm.ShowIconPickerPage);
        Assert.Equal(69, vm.IconPickerItems.Count);
        Assert.Equal("GitHub", vm.IconPickerBrand);
        vm.IconPickerSearch = "banco";
        var banco = Assert.Single(vm.IconPickerItems);
        vm.PickIconCommand.Execute(banco);
        Assert.True(banco.IsSelected);
        vm.PickIconColorCommand.Execute(vm.IconColors.Single(c => c.Name == "Verde"));
        vm.IconPickerSearch = "";
        Snapshot(window, "escolher-icone-celular");
        await vm.ApplyIconPickerCommand.ExecuteAsync(null);
        Assert.False(vm.IsIconPickerOpen);
        Assert.Equal(37, vm.EditIconPreview!.IconId);
        Snapshot(window, "edicao-com-icone-celular");

        await vm.SaveEditCommand.ExecuteAsync(null);
        var gh = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.Equal(37, gh.IconId);
        Assert.Equal("#2E7D32", gh.Color);

        // "Automático" volta para a chave: o logo do site reaparece.
        vm.SelectedEntry = gh;
        vm.EditSelectedCommand.Execute(null);
        vm.OpenEntryIconPickerCommand.Execute(null);
        vm.UseAutomaticIconCommand.Execute(null);
        vm.PickIconColorCommand.Execute(vm.IconColors[0]);
        await vm.ApplyIconPickerCommand.ExecuteAsync(null);
        await vm.SaveEditCommand.ExecuteAsync(null);
        gh = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.Equal(0, gh.IconId);
        Assert.Null(gh.Color);

        // Pasta: pelo menu da pasta; grava o ícone no grupo.
        var raiz = vm.GroupRows.First(g => g.IsRoot);
        raiz.ChangeIconCommand.Execute(null);
        Assert.True(vm.IconPickerForGroup);
        Assert.True(vm.IconPickerShowColor);
        vm.PickIconCommand.Execute(vm.IconPickerItems.Single(i => i.Item.Id == 66));
        await vm.ApplyIconPickerCommand.ExecuteAsync(null);
        Assert.Equal(66, vm.GroupRows.First(g => g.IsRoot).Info.IconId);
        Snapshot(window, "pasta-com-icone-celular");

        // Voltar fecha sem aplicar.
        vm.GroupRows.First(g => g.IsRoot).ChangeIconCommand.Execute(null);
        Assert.True(vm.GoBack());
        Assert.False(vm.IsIconPickerOpen);
    }

    [AvaloniaFact]
    public void Imagem_propria_vira_png_de_ate_64_sem_distorcer()
    {
        var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(200, 100));
        using var ms = new MemoryStream();
        rtb.Save(ms);
        var png = MainViewModel.ToIconPng(ms.ToArray());
        using var back = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png));
        Assert.Equal(new Avalonia.PixelSize(64, 32), back.PixelSize);
        Assert.Equal(0x89, png[0]);
    }

    // ---------------------------------------------------------------------------------------------
    // Ícone do site (favicon): só por toque, com aviso na primeira vez

    private sealed class FakeFavicons(Func<string, Vault.Core.Icons.FaviconImage> result) : Vault.Core.Icons.IFaviconSource
    {
        public List<string> Urls { get; } = [];
        public Task<Vault.Core.Icons.FaviconImage> FetchAsync(string entryUrl, CancellationToken ct = default)
        {
            Urls.Add(entryUrl);
            return Task.FromResult(result(entryUrl));
        }
    }

    /// <summary>Rola o seletor de ícones até o fim (a seção do ícone do site fica embaixo) antes da captura.</summary>
    private static void SnapshotPickerEnd(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<IconPickerView>().First()
            .GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
        Snapshot(window, name);
    }

    private static void SnapshotPickerTop(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<IconPickerView>().First()
            .GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToHome();
        Snapshot(window, name);
    }

    private static byte[] RenderPng(int width, int height, Avalonia.Media.Color color)
    {
        var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(width, height));
        using (var ctx = rtb.CreateDrawingContext())
            ctx.DrawRectangle(new Avalonia.Media.SolidColorBrush(color), null, new Avalonia.Rect(0, 0, width, height));
        using var ms = new MemoryStream();
        rtb.Save(ms);
        return ms.ToArray();
    }

    [AvaloniaFact]
    public async Task Baixar_icone_do_site_avisa_uma_vez_mostra_previa_e_so_grava_ao_salvar()
    {
        var png = RenderPng(128, 128, Avalonia.Media.Colors.OrangeRed);
        var favicons = new FakeFavicons(_ => new Vault.Core.Icons.FaviconImage(png, "png"));
        var settingsPath = Path.Combine(_dir, "settings-favicon.json");
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, favicons: favicons,
            settings: new UserSettingsStore(settingsPath));
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        // Nada é baixado ao abrir a lista, a entrada nem o seletor.
        Assert.Empty(favicons.Urls);
        vm.OpenEntryIconPickerCommand.Execute(null);
        Assert.Empty(favicons.Urls);
        Assert.True(vm.FaviconAvailable);
        Assert.True(vm.ShowFaviconButton);
        SnapshotPickerEnd(window, "icone-site-botao-celular");

        // Primeira vez: pede ciência; cancelar não baixa.
        await vm.AskFaviconCommand.ExecuteAsync(null);
        Assert.True(vm.IsConfirmingFavicon);
        Assert.False(vm.ShowFaviconButton);
        Assert.Empty(favicons.Urls);
        SnapshotPickerEnd(window, "icone-site-aviso-celular");
        vm.CancelFaviconCommand.Execute(null);
        Assert.False(vm.IsConfirmingFavicon);
        Assert.Empty(favicons.Urls);
        Assert.False(new UserSettingsStore(settingsPath).Load().FaviconNoticeAccepted);

        // Continuar: baixa, guarda a ciência e mostra a prévia (ainda sem salvar a entrada).
        await vm.AskFaviconCommand.ExecuteAsync(null);
        await vm.ConfirmFaviconCommand.ExecuteAsync(null);
        Assert.Equal(["https://github.com"], favicons.Urls);
        Assert.NotNull(vm.IconPickerCustomId);
        Assert.Null(vm.IconPickerError);
        Assert.StartsWith("Ícone do site baixado", vm.IconPickerNotice);
        Assert.True(new UserSettingsStore(settingsPath).Load().FaviconNoticeAccepted);
        Assert.Equal(vm.IconPickerCustomId, vm.IconPickerPreviewEntry!.CustomIconId);
        // A tela estava rolada até o botão; ao chegar o ícone ela volta sozinha ao topo, onde está a prévia.
        Dispatcher.UIThread.RunJobs();
        var scroller = window.GetVisualDescendants().OfType<IconPickerView>().First()
            .GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.Equal(0, scroller.Offset.Y);
        Snapshot(window, "icone-site-previa-topo-celular");
        SnapshotPickerEnd(window, "icone-site-previa-celular");
        await vm.ApplyIconPickerCommand.ExecuteAsync(null);
        await vm.SaveEditCommand.ExecuteAsync(null);

        var gh = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.NotNull(gh.CustomIconId);

        // O ícone continua depois de reabrir o banco (e é um PNG de no máximo 64×64).
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            var e = check.Search("GitHub").Single();
            var saved = check.GetCustomIcon(e.VaultId, e.CustomIconId!)!;
            Assert.Equal(0x89, saved[0]);
            return saved;
        }).ContinueWith(t =>
        {
            using var bmp = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(t.Result));
            Assert.Equal(new Avalonia.PixelSize(64, 64), bmp.PixelSize);
        }, TaskScheduler.FromCurrentSynchronizationContext());

        // Com a ciência registrada, o próximo toque baixa direto.
        vm.SelectedEntry = gh;
        vm.EditSelectedCommand.Execute(null);
        vm.OpenEntryIconPickerCommand.Execute(null);
        await vm.AskFaviconCommand.ExecuteAsync(null);
        Assert.False(vm.IsConfirmingFavicon);
        Assert.Equal(2, favicons.Urls.Count);
    }

    [AvaloniaFact]
    public async Task Icone_do_site_so_aparece_com_url_http_e_nunca_em_pasta()
    {
        var favicons = new FakeFavicons(_ => throw new InvalidOperationException("não devia baixar"));
        var (_, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, favicons: favicons);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        foreach (var url in new[] { "", "github.com", "androidapp://com.exemplo", "ftp://x.com" })
        {
            vm.EditUrl = url;
            vm.OpenEntryIconPickerCommand.Execute(null);
            Assert.False(vm.FaviconAvailable, url);
            await vm.AskFaviconCommand.ExecuteAsync(null);
            Assert.False(vm.IsConfirmingFavicon);
            vm.CloseIconPickerCommand.Execute(null);
        }
        vm.EditUrl = "http://exemplo.com";
        vm.OpenEntryIconPickerCommand.Execute(null);
        Assert.True(vm.FaviconAvailable);
        vm.CloseIconPickerCommand.Execute(null);
        Assert.Empty(favicons.Urls);

        // Pasta: não há site.
        vm.CancelEditCommand.Execute(null);
        vm.GroupRows.First(g => g.IsRoot).ChangeIconCommand.Execute(null);
        Assert.False(vm.FaviconAvailable);
    }

    [AvaloniaFact]
    public async Task Icone_do_site_mostra_erro_curto_sem_a_url_e_aceita_ico()
    {
        var calls = 0;
        var favicons = new FakeFavicons(url =>
        {
            calls++;
            return calls switch
            {
                1 => throw new Vault.Core.Icons.FaviconException(Vault.Core.Icons.FaviconProblem.NoConnection, "Sem conexão"),
                2 => new Vault.Core.Icons.FaviconImage([1, 2, 3, 4], "png"), // lixo: o decodificador recusa
                3 => new Vault.Core.Icons.FaviconImage(IcoWithPng(RenderPng(48, 48, Avalonia.Media.Colors.SeaGreen)), "ico"),
                _ => new Vault.Core.Icons.FaviconImage(IcoWithBmp(16, 0xFF3366CC), "ico"),
            };
        });
        var store = new UserSettingsStore(Path.Combine(_dir, "settings-favicon2.json"));
        store.Save(new UserSettings { FaviconNoticeAccepted = true });
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, favicons: favicons, settings: store);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.OpenEntryIconPickerCommand.Execute(null);

        await vm.AskFaviconCommand.ExecuteAsync(null);
        Assert.Equal("Sem conexão", vm.IconPickerError);
        Assert.DoesNotContain("github", vm.IconPickerError!);
        Assert.Null(vm.IconPickerCustomId);
        SnapshotPickerEnd(window, "icone-site-erro-celular");

        await vm.AskFaviconCommand.ExecuteAsync(null);
        Assert.StartsWith("Não foi possível abrir a imagem do site", vm.IconPickerError);
        Assert.Null(vm.IconPickerCustomId);

        await vm.AskFaviconCommand.ExecuteAsync(null); // ICO com PNG dentro
        Assert.Null(vm.IconPickerError);
        Assert.NotNull(vm.IconPickerCustomId);

        vm.UseAutomaticIconCommand.Execute(null);
        await vm.AskFaviconCommand.ExecuteAsync(null); // ICO só com BMP: o decodificador do Avalonia abre?
        Assert.Null(vm.IconPickerError);
        Assert.NotNull(vm.IconPickerCustomId);
    }

    [AvaloniaFact]
    public async Task Icone_do_site_tema_escuro()
    {
        var app = Avalonia.Application.Current!;
        app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        try
        {
            var store = new UserSettingsStore(Path.Combine(_dir, "settings-favicon-escuro.json"));
            store.Save(new UserSettings { Theme = "dark" });
            var favicons = new FakeFavicons(_ => new Vault.Core.Icons.FaviconImage(RenderPng(64, 64, Avalonia.Media.Colors.MediumPurple), "png"));
            var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, favicons: favicons, settings: store);
            await OpenAsync(vm, _pathA, PasswordA);
            vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
            vm.EditSelectedCommand.Execute(null);
            vm.OpenEntryIconPickerCommand.Execute(null);
            await vm.AskFaviconCommand.ExecuteAsync(null);
            SnapshotPickerEnd(window, "icone-site-aviso-escuro");
            await vm.ConfirmFaviconCommand.ExecuteAsync(null);
            SnapshotPickerEnd(window, "icone-site-previa-escuro");
            Assert.NotNull(vm.IconPickerCustomId);
        }
        finally
        {
            app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        }
    }

    private static byte[] IcoWithPng(byte[] png)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1);
        w.Write((byte)48); w.Write((byte)48); w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(png.Length); w.Write(22);
        w.Write(png);
        return ms.ToArray();
    }

    /// <summary>ICO de uma imagem BMP 32 bits (cor sólida) sem PNG dentro, como os .ico antigos.</summary>
    private static byte[] IcoWithBmp(int size, uint bgra)
    {
        using var dib = new MemoryStream();
        using (var w = new BinaryWriter(dib))
        {
            w.Write(40); w.Write(size); w.Write(size * 2); w.Write((ushort)1); w.Write((ushort)32);
            w.Write(0); w.Write(size * size * 4); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int i = 0; i < size * size; i++) w.Write(bgra);
            for (int i = 0; i < size * ((size + 31) / 32 * 4); i++) w.Write((byte)0); // máscara AND
        }
        var data = dib.ToArray();
        using var ms = new MemoryStream();
        using var o = new BinaryWriter(ms);
        o.Write((ushort)0); o.Write((ushort)1); o.Write((ushort)1);
        o.Write((byte)size); o.Write((byte)size); o.Write((byte)0); o.Write((byte)0); o.Write((ushort)1); o.Write((ushort)32);
        o.Write(data.Length); o.Write(22);
        o.Write(data);
        return ms.ToArray();
    }

    [AvaloniaFact]
    public async Task Abas_no_celular_trocam_de_tela_e_voltar_leva_para_Senhas()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        Assert.False(vm.ShowTabBar); // sem banco: tela de boas-vindas, sem abas
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.True(vm.ShowTabBar);
        Assert.Equal(MainTab.Passwords, vm.SelectedTab);
        Assert.True(vm.ShowEntriesPage);
        Snapshot(window, "abas-senhas-celular");

        vm.SelectTabCommand.Execute(MainTab.Vaults);
        Assert.True(vm.ShowVaultsPage);
        Assert.True(vm.IsVaultsPageOpen);
        Assert.False(vm.ShowEntriesPage);
        vm.SelectTabCommand.Execute(MainTab.Settings);
        Assert.True(vm.ShowSettingsPage);
        Assert.False(vm.ShowVaultsPage);
        Assert.True(vm.ShowTabBar);
        Snapshot(window, "abas-ajustes-celular");

        // Voltar numa aba que não é Senhas leva para Senhas; em Senhas, o app pode sair.
        Assert.True(vm.GoBack());
        Assert.Equal(MainTab.Passwords, vm.SelectedTab);
        Assert.True(vm.ShowEntriesPage);
        Assert.True(vm.GoBack());  // com um banco só, a lista abre na raiz dele: voltar primeiro sai da pasta (como antes)
        Assert.False(vm.GoBack()); // e só então o app pode sair

        // No detalhe a barra some; abrir uma entrada de outra aba volta para Senhas.
        vm.SelectTabCommand.Execute(MainTab.Generator);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.Equal(MainTab.Passwords, vm.SelectedTab);
        Assert.True(vm.ShowDetailPage);
        Assert.False(vm.ShowTabBar);
    }

    [AvaloniaFact]
    public async Task Todas_e_Pastas_e_usadas_recentemente()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.True(vm.IsFolderMode); // um banco só: abre na raiz dele (como antes)
        Assert.False(vm.ShowRecentEntries);

        // "Todas": lista inteira (e filtro de banco em "Todos"); ainda nada usado.
        vm.ShowAllEntriesCommand.Execute(null);
        Assert.Null(vm.SelectedVaultFilter?.VaultId);
        Assert.False(vm.IsFolderMode);
        Assert.False(vm.ShowRecentEntries);

        // Copiar e abrir entram nas usadas (a mais recente primeiro); só ids, nada no banco.
        var email = vm.Entries.Single(e => e.Title == "E-mail");
        await vm.CopyPasswordCommand.ExecuteAsync(email);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.SelectedEntry = null;
        Assert.True(vm.ShowRecentEntries);
        Assert.Equal(["GitHub", "E-mail"], vm.RecentEntryRows.Select(e => e.Title));
        Snapshot(window, "senhas-recentes-celular");

        // Tocar no cartão abre a entrada; buscar ou ir para Pastas esconde a faixa.
        vm.OpenRecentEntryCommand.Execute(vm.RecentEntryRows[1]);
        Assert.Equal("E-mail", vm.SelectedEntry?.Title);
        vm.SelectedEntry = null;
        vm.SearchText = "git";
        Assert.False(vm.ShowRecentEntries);
        vm.SearchText = "";
        vm.BrowseFoldersCommand.Execute(null);
        Assert.True(vm.IsFolderMode);
        Assert.False(vm.ShowRecentEntries);
    }

    [AvaloniaFact]
    public async Task Animacoes_seguem_a_opcao_e_o_sistema_e_copiar_mostra_o_check()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        bool Included() => Avalonia.Application.Current!.Styles.OfType<Avalonia.Markup.Xaml.Styling.StyleInclude>()
            .Any(s => s.Source?.ToString().EndsWith("Animations.axaml") == true);
        Assert.False(Included()); // testes: desligadas
        Kavra.Controls.Motion.ForcedOff = false;
        try
        {
            vm.AnimationsEnabled = true;
            Kavra.Controls.Motion.Apply();
            Assert.True(Included());
            Kavra.Controls.Motion.SystemReducesMotion = () => true; // Android com "Remover animações"
            Kavra.Controls.Motion.Apply();
            Assert.False(Included());
            Kavra.Controls.Motion.SystemReducesMotion = null;
            vm.AnimationsEnabled = false; // opção do usuário
            Assert.False(Included());
        }
        finally
        {
            Kavra.Controls.Motion.SystemReducesMotion = null;
            Kavra.Controls.Motion.ForcedOff = true;
            vm.AnimationsEnabled = true;
            Kavra.Controls.Motion.Apply();
        }

        // Copiar: o ícone do botão vira ✓ (o aviso embaixo diz o que foi copiado).
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        var copy = FindButton(window, "Copiar usuário", vm);
        var icon = (PathIcon)((StackPanel)copy.Content!).Children[0];
        var before = icon.Data;
        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent, copy));
        Assert.NotSame(before, icon.Data);
        Assert.True(window.TryFindResource("IconCheck", out var check) && ReferenceEquals(check, icon.Data));
    }

    [AvaloniaFact]
    public async Task Renomear_banco_troca_so_o_nome_de_exibicao()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        var vault = vm.Vaults.Single();
        var fileBefore = await File.ReadAllBytesAsync(_pathA);
        var oldName = vault.DisplayName;
        vm.SelectTabCommand.Execute(MainTab.Vaults);

        // Banco aberto: lápis no cartão abre o diálogo com o nome atual.
        FindButton(window, "Renomear banco", vault).Command!.Execute(vault);
        Assert.True(vm.IsRenamingVault);
        Assert.Equal(oldName, vm.VaultRenameDraft);
        vm.VaultRenameDraft = "   ";
        Assert.False(vm.CommitRenameVaultCommand.CanExecute(null)); // vazio não salva
        vm.VaultRenameDraft = "Casa";
        Snapshot(window, "renomear-banco-celular");
        vm.CommitRenameVaultCommand.Execute(null);

        Assert.False(vm.IsRenamingVault);
        Assert.Equal("Casa", vault.DisplayName);
        Assert.Contains(vm.VaultFilters, f => f.Name == "Casa");
        Assert.Equal("Casa", Assert.Single(vm.RecentVaults).DisplayName);
        Assert.All(vm.Entries, e => Assert.Equal("Casa", e.VaultName));
        Assert.Equal(fileBefore, await File.ReadAllBytesAsync(_pathA)); // o arquivo não muda

        // "Voltar" cancela sem mudar nada.
        vm.StartRenameVaultCommand.Execute(vault);
        vm.VaultRenameDraft = "Outro";
        Assert.True(vm.GoBack());
        Assert.False(vm.IsRenamingVault);
        Assert.Equal("Casa", vault.DisplayName);

        // Recente (banco fechado): o nome novo vale para a próxima abertura.
        await vm.CloseVaultCommand.ExecuteAsync(vault);
        var recent = vm.RecentVaults.Single();
        FindButton(window, "Renomear banco recente", recent).Command!.Execute(recent);
        vm.VaultRenameDraft = "Casa nova";
        vm.CommitRenameVaultCommand.Execute(null);
        Assert.Equal("Casa nova", vm.RecentVaults.Single().DisplayName);
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single());
        Assert.Equal("Casa nova", vm.OpenDisplayName);
    }

    [AvaloniaFact]
    public async Task Telas_entram_com_animacao_quando_ligadas()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        var detail = window.GetVisualDescendants().OfType<EntryDetailView>().First();

        async Task<List<double>> SampleOpacity()
        {
            var samples = new List<double>();
            for (int i = 0; i < 6; i++)
            {
                await Task.Delay(30);
                Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                samples.Add(detail.Opacity);
            }
            return samples;
        }

        // Desligadas (como em todos os testes): o detalhe aparece direto.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.All(await SampleOpacity(), o => Assert.Equal(1.0, o));
        vm.SelectedEntry = null;

        Kavra.Controls.Motion.ForcedOff = false;
        try
        {
            Kavra.Controls.Motion.Apply();
            // Registra toda mudança de opacidade: a animação dura 180 ms e uma máquina lenta pode não ter uma amostra no meio.
            var seen = new List<double>();
            detail.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Visual.OpacityProperty) seen.Add(detail.Opacity); };
            vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
            for (int i = 0; i < 100 && !(seen.Any(o => o < 1.0) && detail.Opacity == 1.0); i++) await SampleOpacity();
            Assert.Contains(seen, o => o < 1.0);  // no meio da entrada
            Assert.Equal(1.0, detail.Opacity, 3); // e termina visível
            Assert.Equal(0, detail.RenderTransform!.Value.M31, 3); // e no lugar

            // Toque: os botões grandes ganham a transição de escala.
            var quick = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("quick") && b.IsEffectivelyVisible);
            Assert.NotNull(quick.Transitions);
        }
        finally
        {
            Kavra.Controls.Motion.ForcedOff = true;
            Kavra.Controls.Motion.Apply();
        }
    }

    [AvaloniaFact]
    public async Task Aba_Codigos_lista_e_copia_os_codigos_de_todos_os_bancos()
    {
        var (window, vm, ui, time) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTotp = RfcSecret;
        await vm.SaveEditCommand.ExecuteAsync(null);
        vm.SelectedEntry = null;

        time.SetUtcNow(DateTimeOffset.FromUnixTimeSeconds(1111111109)); // vetor do RFC 6238: 07081804
        vm.SelectTabCommand.Execute(MainTab.Codes);
        Assert.True(vm.ShowCodesPage);
        var row = Assert.Single(vm.CodeRows);
        Assert.Equal("GitHub", row.Entry.Title);
        Assert.Equal("0708 1804", row.Display);
        Snapshot(window, "abas-codigos-celular");

        await vm.CopyCodeCommand.ExecuteAsync(row);
        Assert.Equal("07081804", ui.Clipboard);

        time.Advance(TimeSpan.FromSeconds(2)); // virou o período: o timer da aba atualiza
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("1405 0471", row.Display);

        vm.SelectTabCommand.Execute(MainTab.Passwords); // sair da aba para o relógio
        Assert.Empty(vm.CodeRows);
    }

    [AvaloniaFact]
    public async Task Aba_Gerador_gera_copia_e_usa_numa_entrada_nova()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectTabCommand.Execute(MainTab.Generator);
        Assert.True(vm.ShowGeneratorPage);
        Assert.Equal((int)vm.GenLength, vm.GeneratedPassword.Length);
        var first = vm.GeneratedPassword;
        vm.GenLength = 32; // mudar a opção gera outra
        Assert.Equal(32, vm.GeneratedPassword.Length);
        Assert.NotEqual(first, vm.GeneratedPassword);
        Snapshot(window, "abas-gerador-celular");

        await vm.CopyGeneratedCommand.ExecuteAsync(null);
        Assert.Equal(vm.GeneratedPassword, ui.Clipboard);

        var generated = vm.GeneratedPassword;
        vm.UseGeneratedInNewEntryCommand.Execute(null);
        Assert.True(vm.IsEditing);
        Assert.Equal(MainTab.Passwords, vm.SelectedTab);
        Assert.Equal(generated, vm.EditPassword);
        vm.CancelEditCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Trilho_no_desktop_mostra_cada_aba_na_area_toda()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.True(vm.ShowNavRail);
        Assert.False(vm.ShowTabBar);
        Assert.True(vm.ShowExpandedPanes);

        vm.SelectTabCommand.Execute(MainTab.Settings);
        Assert.True(vm.ShowSettingsPane);
        Assert.False(vm.ShowSettingsDialog);
        Assert.False(vm.ShowExpandedPanes);
        vm.SelectTabCommand.Execute(MainTab.Vaults);
        Assert.True(vm.ShowVaultsPane);
        Assert.False(vm.IsSettingsOpen);
        vm.SelectTabCommand.Execute(MainTab.Generator);
        Assert.True(vm.ShowGeneratorPane);
        Snapshot(window, "abas-gerador-desktop");
        vm.SelectTabCommand.Execute(MainTab.Health);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsHealthOpen);
        Assert.True(vm.ShowHealthPane);
        Snapshot(window, "abas-saude-desktop");
        vm.SelectTabCommand.Execute(MainTab.Passwords);
        Assert.False(vm.IsHealthOpen);
        Assert.True(vm.ShowExpandedPanes);
        Snapshot(window, "abas-senhas-desktop");
    }

    [AvaloniaFact]
    public async Task Letra_por_letra_abre_em_dialogo_no_desktop()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.OpenLettersCommand.Execute(null);
        Assert.True(vm.ShowLettersDialog);
        Assert.False(vm.ShowLettersPage);
        Assert.Equal("gh-senha-falsa".Length, vm.LetterCells.Count);
        Snapshot(window, "letra-por-letra-desktop");
    }

    [AvaloniaFact]
    public async Task Edicao_invalida_mostra_erro_e_nao_altera_a_entrada()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        vm.EditTitle = "Não pode gravar";
        vm.EditTotp = "!!! isso não é base32 !!!";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vm.IsEditing);
        Assert.Contains("TOTP", vm.EditError);

        vm.EditTotp = "";
        vm.AddCustomFieldCommand.Execute(null);
        vm.EditCustomFields[0].Name = "Password"; // nome reservado
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vm.IsEditing);
        Assert.Contains("reservado", vm.EditError);
        vm.CancelEditCommand.Execute(null);
        Assert.Equal("GitHub", vm.Entries.Single(e => e.Title.StartsWith("GitHub")).Title);
    }

    [AvaloniaFact]
    public async Task Historico_permite_copiar_senha_antiga_e_restaurar_a_versao()
    {
        var (window, vm, ui, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.False(vm.DetailHasHistory);

        vm.EditSelectedCommand.Execute(null);
        vm.EditPassword = "gh-senha-nova";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vm.DetailHasHistory);
        Assert.Equal("Histórico (1)", vm.DetailHistoryTitle);
        vm.ToggleHistoryCommand.Execute(null);
        Snapshot(window, "detalhe-historico-celular");

        var antiga = vm.DetailHistory.Single();
        await vm.CopyHistoryPasswordCommand.ExecuteAsync(antiga);
        Assert.Equal("gh-senha-falsa", ui.Clipboard);

        await vm.RestoreHistoryCommand.ExecuteAsync(antiga);
        await vm.CopySelectedPasswordCommand.ExecuteAsync(null);
        Assert.Equal("gh-senha-falsa", ui.Clipboard);
        Assert.Equal(2, vm.DetailHistory.Count); // a "nova" também ficou guardada
    }

    /// <summary>Cria "Redes" e "Redes / Dev" pela árvore (como o usuário faria) e põe entradas em cada um.</summary>
    private static async Task<(GroupNode Redes, GroupNode Dev)> BuildRedesTreeAsync(MainViewModel vm)
    {
        var raiz = vm.GroupRows.First(r => r.IsRoot && r.Vault.Location.Path.EndsWith("pessoal.kdbx"));
        await raiz.NewSubgroupCommand.ExecuteAsync(null);
        var novo = vm.GroupRows.Single(r => r.IsRenaming);
        novo.NameDraft = "Redes";
        await novo.CommitRenameCommand.ExecuteAsync(null);

        var redes = vm.GroupRows.Single(r => r.Display == "Redes");
        await redes.NewSubgroupCommand.ExecuteAsync(null);
        var sub = vm.GroupRows.Single(r => r.IsRenaming);
        sub.NameDraft = "Dev";
        await sub.CommitRenameCommand.ExecuteAsync(null);
        return (vm.GroupRows.Single(r => r.Display == "Redes"), vm.GroupRows.Single(r => r.Display == "Dev"));
    }

    [AvaloniaFact]
    public async Task Banco_unico_abre_na_raiz_com_pastas_primeiro_e_entradas_soltas()
    {
        var (_, vm, _, _) = Show(width: 1000, height: 1100);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.GroupFilter = null;
        var (redes, _) = await BuildRedesTreeAsync(vm);
        await MoveToGroupAsync(vm, "GitHub", redes); // GitHub vai para "Redes"; "E-mail" fica solta na raiz

        // Bloqueia e abre de novo: cai na raiz do banco, com a pasta e só a entrada solta.
        await vm.LockAllCommand.ExecuteAsync(null);
        await OpenAsync(vm, _pathA, PasswordA);

        Assert.NotNull(vm.GroupFilter);
        Assert.True(vm.GroupFilter!.IsRoot);
        Assert.Equal(["Redes"], vm.FolderRows.Select(r => r.Display));
        Assert.Equal(["E-mail"], vm.Entries.Select(e => e.Title));

        // Entrar na pasta mostra as entradas dela.
        vm.FolderRows.Single().SelectCommand.Execute(null);
        Assert.Equal(["GitHub"], vm.Entries.Select(e => e.Title));
        Assert.Equal(["Dev"], vm.FolderRows.Select(r => r.Display));

        // Um segundo banco volta para "Todos" (as entradas dos dois, de todos os grupos).
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        Assert.Null(vm.GroupFilter);
        Assert.Equal(4, vm.Entries.Count);
    }

    private static async Task MoveToGroupAsync(MainViewModel vm, string title, GroupNode group)
    {
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == title);
        vm.EditSelectedCommand.Execute(null);
        vm.EditGroup = vm.EditGroups.Single(g => g.Id == group.Id);
        await vm.SaveEditCommand.ExecuteAsync(null);
    }

    /// <summary>Banco "no Drive" (documento do Android) aberto com cache offline ligado.</summary>
    private async Task<(MainWindow Window, MainViewModel Vm, FakeUiServices Ui, FakeDocumentProvider Docs, FileOfflineCache Cache)>
        OpenDriveVaultAsync(double width = 1000, double height = 640)
    {
        var docs = new FakeDocumentProvider();
        docs.Add("content://drive/doc/1", "pessoal.kdbx", await File.ReadAllBytesAsync(_pathA));
        var cache = new FileOfflineCache(Path.Combine(_dir, "offline"));
        var (window, vm, ui, _) = Show(width: width, height: height, documents: docs, offlineCache: cache);
        vm.ShowOpenFormCommand.Execute(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/1"), "pessoal.kdbx"));
        await vm.BrowseVaultFileCommand.ExecuteAsync(null);
        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        return (window, vm, ui, docs, cache);
    }

    [AvaloniaFact]
    public async Task Autorizacao_perdida_avisa_que_precisa_reconectar_e_nao_diz_que_e_falta_de_internet()
    {
        var (window, vm, _, docs, _) = await OpenDriveVaultAsync();
        var vault = vm.Vaults.Single();

        docs.Online = false;
        docs.OfflineError = new Vault.Storage.StorageAuthRequiredException("documento", "Conecte novamente.");
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "GitHub sem login";
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.Contains("precisa ser reconectado", vm.StatusMessage);
        Assert.DoesNotContain("Sem conexão", vm.StatusMessage);
        Assert.True(vault.NeedsReconnect);
        Assert.Equal("Conta desconectada · alterações ainda não enviadas", vault.StatusText);
        vm.IsVaultsPageOpen = true;
        Snapshot(window, "reconectar-dropbox-desktop");

        await vm.SyncVaultCommand.ExecuteAsync(vault);
        Assert.Contains("precisa ser reconectado", vm.StatusMessage);
        Assert.True(vault.HasPendingChanges); // nada se perdeu

        // Reconectou: o envio pendente sai e o aviso some.
        docs.Online = true;
        docs.OfflineError = null;
        await vm.SyncVaultCommand.ExecuteAsync(vault);
        Assert.False(vault.NeedsReconnect);
        Assert.Null(vault.StatusText);
        Assert.False(vm.HasPendingChanges);
    }

    [AvaloniaFact]
    public async Task Offline_edita_sem_conexao_mostra_o_aviso_e_o_botao_sincronizar_envia_depois()
    {
        var (window, vm, _, docs, cache) = await OpenDriveVaultAsync();
        var vault = vm.Vaults.Single();
        Assert.Null(vault.StatusText);
        Assert.True(cache.SizeBytes() > 0); // abriu com conexão: a cópia foi guardada

        docs.Online = false;
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "GitHub offline";
        await vm.SaveEditCommand.ExecuteAsync(null);

        Assert.Contains("guardado neste aparelho", vm.StatusMessage);
        Assert.Equal("GitHub offline", vm.SelectedEntry?.Title); // a edição vale na hora
        Assert.True(vault.HasPendingChanges);
        Assert.Equal("Offline · alterações ainda não enviadas", vault.StatusText);
        Assert.True(vm.HasPendingChanges);
        Snapshot(window, "offline-pendente-desktop");

        // Ainda offline: sincronizar avisa e não perde nada.
        await vm.SyncVaultCommand.ExecuteAsync(vault);
        Assert.Contains("Ainda sem conexão", vm.StatusMessage);
        Assert.True(vault.HasPendingChanges);

        docs.Online = true;
        await vm.SyncVaultCommand.ExecuteAsync(vault);
        Assert.Contains("sincronizado", vm.StatusMessage);
        Assert.Null(vault.StatusText);
        Assert.False(vm.HasPendingChanges);

        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            await check.OpenAsync(new VaultLocation(docs, "content://drive/doc/1"), cred);
            Assert.Single(check.Search("GitHub offline"));
        });
    }

    [AvaloniaFact]
    public async Task Offline_reabre_pelos_recentes_sem_conexao_e_sincroniza_ao_voltar_ao_app()
    {
        var (_, vm, _, docs, cache) = await OpenDriveVaultAsync();
        await vm.LockAllCommand.ExecuteAsync(null);

        docs.Online = false;
        var recent = Assert.Single(vm.RecentVaults);
        vm.OpenRecentCommand.Execute(recent);
        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        var vault = vm.Vaults.Single();
        Assert.True(vault.IsOffline);
        Assert.Equal(2, vm.Entries.Count); // lê da cópia

        // Edita offline; ao voltar a conexão e o app ao primeiro plano, envia sozinho.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "E-mail");
        vm.EditSelectedCommand.Execute(null);
        vm.EditNotes = "nota feita offline";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vault.HasPendingChanges);

        docs.Online = true;
        vm.OnAppDeactivated();
        vm.OnAppActivatedForeground();
        // Espera a mensagem, e não só o "enviado": ela é escrita na tela logo depois.
        await WaitUntilAsync(() => !vault.HasPendingChanges && vm.StatusMessage?.Contains("enviadas") == true, "devia enviar ao voltar");
        Assert.False(vault.HasPendingChanges);
        Assert.False(vault.IsOffline);
        Assert.Contains("enviadas", vm.StatusMessage);
        Assert.False(cache.HasPending());
    }

    [AvaloniaFact]
    public async Task Voltar_ao_app_durante_uma_sincronizacao_que_ainda_esta_sem_rede_envia_logo_em_seguida()
    {
        var (_, vm, _, docs, _) = await OpenDriveVaultAsync();
        await vm.SyncPendingAsync();
        var vault = vm.Vaults.Single();
        docs.Online = false;
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "E-mail");
        vm.EditSelectedCommand.Execute(null);
        vm.EditNotes = "nota feita offline";
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.True(vault.HasPendingChanges);

        var semRede = vm.SyncPendingAsync(); // já falhou ao baixar e está guardando a cópia
        docs.Online = true;
        await vm.SyncPendingAsync();         // a rede voltou: este pedido não pode ser descartado
        Assert.False(vault.HasPendingChanges); // quem aguarda espera também a rodada seguinte
        await semRede;
        Assert.Contains("enviadas", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Offline_esquecer_o_recente_apaga_a_copia_mas_preserva_alteracoes_pendentes()
    {
        var (_, vm, _, docs, cache) = await OpenDriveVaultAsync();
        var recent = Assert.Single(vm.RecentVaults);

        // Pendente: esquecer o recente NÃO apaga a cópia (são alterações que só existem aqui).
        docs.Online = false;
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "Só neste aparelho";
        await vm.SaveEditCommand.ExecuteAsync(null);
        vm.ForgetRecentCommand.Execute(recent);
        await Task.Delay(100);
        Assert.True(cache.SizeBytes() > 0);

        // Em dia: esquecer apaga.
        docs.Online = true;
        await vm.SyncVaultCommand.ExecuteAsync(vm.Vaults.Single());
        vm.ForgetRecentCommand.Execute(recent);
        await WaitUntilAsync(() => cache.SizeBytes() == 0, "a cópia offline devia ser apagada");
    }

    /// <summary>Espera (até 5 s) por algo que acontece em segundo plano, em vez de dormir um tempo fixo.</summary>
    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition(), because);
    }

    private UserSettingsStore NewSettingsStore(string name = "config.json") => new(Path.Combine(_dir, name));

    [AvaloniaFact]
    public void Configuracoes_arquivo_invalido_ou_valores_fora_do_permitido_viram_padroes_seguros()
    {
        var path = Path.Combine(_dir, "ruim.json");
        var store = new UserSettingsStore(path);
        Assert.Equal(new UserSettings(), store.Load()); // não existe: padrões

        File.WriteAllText(path, "{ isto não é json");
        Assert.Equal(new UserSettings(), store.Load());

        File.WriteAllText(path, """
            { "AutoLockMinutes": 7, "ClipboardClearSeconds": 3, "Theme": "rosa", "GeneratorLength": 500,
              "GeneratorLower": false, "GeneratorUpper": false, "GeneratorDigits": false, "GeneratorSymbols": false,
              "OfflineCache": false }
            """);
        var s = store.Load();
        Assert.Equal(5, s.AutoLockMinutes);            // 7 não é uma opção: volta ao padrão
        Assert.Equal(20, s.ClipboardClearSeconds);
        Assert.Equal("system", s.Theme);
        Assert.Equal(64, s.GeneratorLength);           // limitado
        Assert.True(s.GeneratorLower);                 // sem nenhum tipo o gerador não funcionaria
        Assert.False(s.OfflineCache);                  // o que é válido é mantido
    }

    [AvaloniaFact]
    public async Task Configuracoes_bloqueio_automatico_vale_na_hora_e_fica_salvo()
    {
        var store = NewSettingsStore();
        var (_, vm, _, time) = Show(settings: store);
        Assert.Equal(5, vm.SelectedAutoLock.Value);
        Assert.Equal(TimeSpan.FromMinutes(5), vm.AutoLockAfter);
        await OpenAsync(vm, _pathA, PasswordA);

        vm.SelectedAutoLock = vm.AutoLockChoices.Single(c => c.Value == 1);
        Assert.Equal(TimeSpan.FromMinutes(1), vm.AutoLockAfter);
        Assert.Equal(1, store.Load().AutoLockMinutes);

        vm.OnAppDeactivated();
        time.Advance(TimeSpan.FromSeconds(90));
        Assert.True(vm.EnforceAutoLock()); // 90 s > 1 min: bloqueia (com 5 min não bloquearia)
        await WaitUntilAsync(() => !vm.HasVaults, "devia bloquear depois de 1 min");

        // "Nunca": não bloqueia, por mais tempo que passe.
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedAutoLock = vm.AutoLockChoices.Single(c => c.Value == 0);
        vm.OnAppDeactivated();
        time.Advance(TimeSpan.FromDays(3));
        Assert.False(vm.EnforceAutoLock());
        Assert.True(vm.HasVaults);

        // Um app novo (mesmo arquivo de configurações) já começa com a escolha salva.
        var (_, vm2, _, _) = Show(settings: store);
        Assert.Equal(0, vm2.SelectedAutoLock.Value);
        Assert.Equal(TimeSpan.MaxValue, vm2.AutoLockAfter);
    }

    [AvaloniaFact]
    public async Task Configuracoes_limpeza_da_area_de_transferencia_muda_o_tempo_ou_desliga()
    {
        var (_, vm, ui, time) = Show(settings: NewSettingsStore());
        await OpenAsync(vm, _pathA, PasswordA);
        var gh = vm.Entries.Single(e => e.Title == "GitHub");

        vm.SelectedClipboardClear = vm.ClipboardChoices.Single(c => c.Value == 10);
        await vm.CopyPasswordCommand.ExecuteAsync(gh);
        Assert.Contains("apagada em 10 s", vm.StatusMessage);
        time.Advance(TimeSpan.FromSeconds(11));
        await WaitUntilAsync(() => ui.Clipboard is null, "devia limpar aos 10 s, não aos 20");

        vm.SelectedClipboardClear = vm.ClipboardChoices.Single(c => c.Value == 0);
        await vm.CopyPasswordCommand.ExecuteAsync(gh);
        Assert.DoesNotContain("apagad", vm.StatusMessage); // sem promessa que não vai cumprir
        time.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(100);
        Assert.Equal("gh-senha-falsa", ui.Clipboard); // não limpa
    }

    [AvaloniaFact]
    public void Configuracoes_tema_e_padroes_do_gerador_persistem()
    {
        var store = NewSettingsStore();
        var (_, vm, _, _) = Show(settings: store);
        var app = Avalonia.Application.Current!;

        vm.SelectedTheme = vm.ThemeChoices.Single(c => c.Label == "Escuro");
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, app.RequestedThemeVariant);
        vm.SelectedTheme = vm.ThemeChoices.Single(c => c.Label == "Claro");
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, app.RequestedThemeVariant);
        Assert.Equal("light", store.Load().Theme);

        vm.GenLength = 32;
        vm.GenSymbols = false;
        vm.GenExcludeSimilar = false;
        var saved = store.Load();
        Assert.Equal((32, false, false), (saved.GeneratorLength, saved.GeneratorSymbols, saved.GeneratorExcludeSimilar));

        var (_, vm2, _, _) = Show(settings: store); // outro "start" do app
        Assert.Equal(32, vm2.GenLength);
        Assert.False(vm2.GenSymbols);
        Assert.Equal("Claro", vm2.SelectedTheme.Label);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, app.RequestedThemeVariant);

        vm2.SelectedTheme = vm2.ThemeChoices[0]; // volta ao padrão para não vazar para outros testes
        Assert.Equal(Avalonia.Styling.ThemeVariant.Default, app.RequestedThemeVariant);
    }

    [AvaloniaFact]
    public async Task Configuracoes_cache_offline_liga_desliga_e_apagar_com_pendencias_pede_confirmacao()
    {
        var store = NewSettingsStore();
        var docs = new FakeDocumentProvider();
        docs.Add("content://drive/doc/1", "pessoal.kdbx", await File.ReadAllBytesAsync(_pathA));
        var cache = new FileOfflineCache(Path.Combine(_dir, "offline"));
        var (window, vm, ui, _) = Show(documents: docs, offlineCache: cache, settings: store);
        vm.ShowOpenFormCommand.Execute(null);
        ui.NextPicks.Enqueue(new PickedFile(null, new Uri("content://drive/doc/1"), "pessoal.kdbx"));
        await vm.BrowseVaultFileCommand.ExecuteAsync(null);
        vm.OpenPassword = PasswordA;
        await vm.OpenVaultCommand.ExecuteAsync(null);

        vm.OpenSettingsCommand.Execute(null);
        Assert.Contains("Cópias guardadas", vm.OfflineCacheInfo);
        Snapshot(window, "configuracoes-desktop");

        // Desligar: o app para de usar o cache (e lembra da escolha).
        vm.OfflineCacheEnabled = false;
        Assert.False(cache.Enabled);
        Assert.False(store.Load().OfflineCache);
        Assert.Contains("não são usadas", vm.OfflineCacheInfo);
        vm.OfflineCacheEnabled = true;
        Assert.True(cache.Enabled);
        vm.CloseSettingsCommand.Execute(null);

        // Alteração só neste aparelho: apagar pede um segundo toque.
        docs.Online = false;
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTitle = "Pendente";
        await vm.SaveEditCommand.ExecuteAsync(null);
        vm.OpenSettingsCommand.Execute(null);
        Assert.Contains("ainda não foram enviadas", vm.OfflineCacheInfo);
        vm.ClearOfflineCacheCommand.Execute(null);
        Assert.True(vm.IsConfirmingClearCache);
        Assert.True(cache.SizeBytes() > 0);
        vm.CancelClearOfflineCacheCommand.Execute(null);
        Assert.False(vm.IsConfirmingClearCache);
        vm.ClearOfflineCacheCommand.Execute(null);
        vm.ClearOfflineCacheCommand.Execute(null);
        Assert.Equal(0, cache.SizeBytes());
        Assert.Contains("apagadas", vm.StatusMessage);
    }

    [AvaloniaFact]
    public void Configuracoes_abrem_como_pagina_no_celular_e_dialogo_no_desktop_e_voltar_fecha()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, settings: NewSettingsStore());
        FindButton(window, "Configurações").Command!.Execute(null);
        Assert.True(vm.ShowSettingsPage);
        Assert.False(vm.ShowVaultsPage);
        Assert.False(vm.InlineSuggestionsAvailable); // desktop: sem a opção do teclado
        Snapshot(window, "configuracoes-celular");
        Assert.True(vm.GoBack());
        Assert.False(vm.IsSettingsOpen);
        Assert.True(vm.ShowVaultsPage);

        var (_, vmWide, _, _) = Show(settings: NewSettingsStore());
        vmWide.OpenSettingsCommand.Execute(null);
        Assert.True(vmWide.ShowSettingsDialog);
        Assert.False(vmWide.ShowSettingsPage);
        vmWide.CloseSettingsCommand.Execute(null);
        Assert.False(vmWide.ShowSettingsDialog);
    }

    [AvaloniaFact]
    public async Task Pastas_entrar_subir_caminho_subpastas_e_incluir_subgrupos()
    {
        var (window, vm, _, _) = Show(width: 1000, height: 700);
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.Equal(["pessoal"], vm.GroupRows.Select(r => r.Display)); // árvore (desktop): só a raiz
        Assert.Equal(2, vm.GroupRows[0].EntryCount);

        var (redes, dev) = await BuildRedesTreeAsync(vm);
        Assert.Equal(["pessoal", "Redes", "Dev"], vm.GroupRows.Select(r => r.Display));
        Assert.Equal([0, 1, 2], vm.GroupRows.Select(r => r.Depth));

        await MoveToGroupAsync(vm, "GitHub", dev);   // GitHub em Redes / Dev
        await MoveToGroupAsync(vm, "E-mail", vm.GroupRows.Single(r => r.Display == "Redes"));
        Assert.Equal([2, 2, 1], vm.GroupRows.Select(r => r.EntryCount)); // raiz, Redes (com Dev), Dev

        // Entrar em Redes: caminho, subpasta e só o que está direto nela.
        vm.GroupRows.Single(r => r.Display == "Redes").SelectCommand.Execute(null);
        Assert.True(vm.ShowFolderBar);
        Assert.Equal(["pessoal", "Redes"], vm.Crumbs.Select(c => c.Name));
        Assert.True(vm.Crumbs[1].IsCurrent);
        Assert.Equal(["Dev"], vm.FolderRows.Select(r => r.Name));
        Assert.Equal(1, vm.FolderRows[0].EntryCount);
        Assert.Equal("1 pasta", vm.FolderSummary);
        Assert.Equal(["E-mail"], vm.Entries.Select(e => e.Title));
        Snapshot(window, "pastas-nivel-desktop");

        // "Incluir subgrupos" mostra tudo que está abaixo.
        vm.GroupIncludeSub = true;
        Assert.Equal(["E-mail", "GitHub"], vm.Entries.Select(e => e.Title).Order());
        vm.GroupIncludeSub = false;

        // Entrar na subpasta pela própria lista; "subir" volta; sair da raiz volta à lista inteira.
        vm.FolderRows.Single().SelectCommand.Execute(null);
        Assert.Equal(["pessoal", "Redes", "Dev"], vm.Crumbs.Select(c => c.Name));
        Assert.Equal(["GitHub"], vm.Entries.Select(e => e.Title));
        Assert.Empty(vm.FolderRows);
        Assert.False(vm.ShowFolderEmpty);
        vm.FolderUpCommand.Execute(null);
        Assert.Equal("pessoal / Redes", vm.GroupFilterText);
        vm.GoToCrumbCommand.Execute(vm.Crumbs[0]); // toque no banco do caminho
        Assert.True(vm.GroupFilter!.IsRoot);
        Assert.Equal(["Redes"], vm.FolderRows.Select(r => r.Name));
        Assert.Empty(vm.Entries); // nada direto na raiz
        vm.FolderUpCommand.Execute(null);
        Assert.False(vm.HasGroupFilter);
        Assert.Equal(2, vm.Entries.Count);

        // A busca é global: acha em qualquer pasta e esconde a barra de pastas.
        vm.GroupRows.Single(r => r.Display == "Dev").SelectCommand.Execute(null);
        vm.SearchText = "e-mail";
        Assert.False(vm.ShowFolderBar);
        Assert.Equal(["E-mail"], vm.Entries.Select(e => e.Title));
        Assert.Equal("pessoal / Redes", vm.Entries[0].GroupPath); // a linha diz de onde veio
        vm.SearchText = "";
        Assert.True(vm.ShowFolderBar);
        Assert.Equal("pessoal / Redes / Dev", vm.GroupFilterText);

        // Entrada nova nasce na pasta em que estamos.
        vm.NewEntryCommand.Execute(null);
        Assert.Equal("Dev", vm.EditGroup?.Name);
        vm.CancelEditCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Pastas_gerenciar_o_grupo_atual_e_as_subpastas_sem_sair_da_lista()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());
        Assert.True(vm.CurrentGroup!.IsRoot);

        // Novo subgrupo pelo ⋮ do grupo atual: já abre o nome na linha da pasta.
        await vm.CurrentGroup.NewSubgroupCommand.ExecuteAsync(null);
        var nova = vm.FolderRows.Single(r => r.IsRenaming);
        nova.NameDraft = "Trabalho";
        await nova.CommitRenameCommand.ExecuteAsync(null);
        Assert.Equal(["Trabalho"], vm.FolderRows.Select(r => r.Name));

        // Entra e cria um subgrupo DENTRO do grupo atual (agora Trabalho), depois renomeia o grupo atual.
        vm.FolderRows.Single().SelectCommand.Execute(null);
        await vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        var sub = vm.FolderRows.Single(r => r.IsRenaming);
        sub.NameDraft = "Projetos";
        await sub.CommitRenameCommand.ExecuteAsync(null);
        Assert.Equal(["pessoal", "Trabalho"], vm.Crumbs.Select(c => c.Name));
        vm.RenameCurrentGroupCommand.Execute(null); // F2
        Assert.True(vm.CurrentGroup!.IsRenaming);
        vm.CurrentGroup.NameDraft = "Empresa";
        await vm.CurrentGroup.CommitRenameCommand.ExecuteAsync(null);
        Assert.Equal(["pessoal", "Empresa"], vm.Crumbs.Select(c => c.Name)); // o caminho acompanha
        Assert.Equal("pessoal / Empresa", vm.GroupFilterText);

        // Excluir o grupo atual pede confirmação e deixa você no pai.
        vm.CurrentGroup.AskDeleteCommand.Execute(null);
        Assert.True(vm.CurrentGroup.IsConfirmingDelete);
        vm.CurrentGroup.CancelDeleteCommand.Execute(null);
        vm.CurrentGroup.AskDeleteCommand.Execute(null);
        await vm.CurrentGroup.ConfirmDeleteCommand.ExecuteAsync(null);
        Assert.True(vm.GroupFilter!.IsRoot);       // ficou no banco, não saiu do modo pastas
        Assert.Empty(vm.FolderRows);
        Assert.Contains("lixeira", vm.StatusMessage);

        // A raiz não oferece renomear/mover/excluir (F2 não faz nada nela).
        vm.RenameCurrentGroupCommand.Execute(null);
        Assert.False(vm.CurrentGroup!.IsRenaming);

        // Gravou: reabrir o arquivo mostra o mesmo.
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            Assert.Equal(["pessoal"], check.GetGroups(v.Id).Select(g => g.Name));
        });
    }

    [AvaloniaFact]
    public async Task Seletor_de_grupo_busca_sem_acento_exclui_descendentes_lembra_recentes_e_move_o_grupo()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());
        foreach (var nome in new[] { "Comunicação", "Finanças", "Casa" })
        {
            await vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
            var n = vm.FolderRows.Single(r => r.IsRenaming);
            n.NameDraft = nome;
            await n.CommitRenameCommand.ExecuteAsync(null);
        }
        Assert.Equal(["Casa", "Comunicação", "Finanças"], vm.FolderRows.Select(r => r.Name).Order());

        // Mover "Casa" para dentro de "Finanças" pelo seletor.
        var casa = vm.FolderRows.Single(r => r.Name == "Casa");
        casa.MoveCommand.Execute(null);
        Assert.True(vm.IsGroupPickerOpen);
        Assert.True(vm.ShowGroupPickerPage);
        Assert.Equal("Mover “Casa” para…", vm.GroupPickerTitle);
        Assert.DoesNotContain(vm.GroupPickerItems, i => i.Group.Name == "Casa"); // não se move para dentro de si
        Assert.Equal(new[] { "Comunicação", "Finanças", "pessoal" }, vm.GroupPickerItems.Select(i => i.Name).Order());
        Snapshot(window, "seletor-grupo-celular");

        vm.GroupPickerQuery = "financas"; // sem acento e sem diferenciar maiúsculas
        Assert.Equal(["Finanças"], vm.GroupPickerItems.Select(i => i.Name));
        Assert.True(vm.GroupPickerItems[0].ShowPath);
        vm.GroupPickerQuery = "zzz";
        Assert.True(vm.GroupPickerIsEmpty);
        vm.GroupPickerQuery = "financas";
        vm.PickGroupCommand.Execute(vm.GroupPickerItems[0]);
        Assert.False(vm.IsGroupPickerOpen);
        await WaitUntilAsync(() => vm.StatusMessage?.Contains("movido para “Finanças”") == true, "mover e gravar o grupo");
        Assert.Equal(["Comunicação", "Finanças"], vm.FolderRows.Select(r => r.Name).Order());

        // Recentes aparecem primeiro quando não há texto; o seletor fecha com o Voltar.
        var comunic = vm.FolderRows.Single(r => r.Name == "Comunicação");
        comunic.MoveCommand.Execute(null);
        Assert.True(vm.GroupPickerItems[0].IsRecent);
        Assert.Equal("Finanças", vm.GroupPickerItems[0].Name);
        Assert.True(vm.GoBack());
        Assert.False(vm.IsGroupPickerOpen);

        // Regras do núcleo viram mensagem, não exceção: mover para dentro de um descendente não aparece no seletor,
        // e o resultado foi gravado.
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            Assert.Contains("pessoal / Finanças / Casa", check.GetGroups(v.Id).Select(g => g.Path));
        });
    }

    [AvaloniaFact]
    public async Task Seletor_de_grupo_no_formulario_e_mover_entrada_pelo_detalhe()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());
        await vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        var n = vm.FolderRows.Single(r => r.IsRenaming);
        n.NameDraft = "Trabalho";
        await n.CommitRenameCommand.ExecuteAsync(null);
        vm.ClearGroupFilterCommand.Execute(null);

        // Formulário: o campo Grupo abre o seletor e o escolhido vale ao salvar.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        Assert.Equal("pessoal", vm.EditGroup?.Path);
        vm.ChooseEditGroupCommand.Execute(null);
        Assert.True(vm.IsGroupPickerOpen);
        Assert.Equal("Grupo da entrada", vm.GroupPickerTitle);
        Assert.Contains(vm.GroupPickerItems, i => i.IsCurrent && i.Group.Depth == 0); // a raiz marcada como atual
        vm.PickGroupCommand.Execute(vm.GroupPickerItems.Single(i => i.Group.Name == "Trabalho" && !i.IsRecent));
        Assert.Equal("pessoal / Trabalho", vm.EditGroup?.Path);
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Equal("pessoal / Trabalho", vm.Entries.Single(e => e.Title == "GitHub").GroupPath);

        // Detalhe: "Mover" leva a entrada de volta sem abrir o formulário.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.MoveSelectedEntryCommand.Execute(null);
        Assert.Equal("Mover “GitHub” para…", vm.GroupPickerTitle);
        vm.PickGroupCommand.Execute(vm.GroupPickerItems.Single(i => i.Group.Depth == 0));
        await WaitUntilAsync(() => vm.StatusMessage?.Contains("movida para") == true, "mover e gravar a entrada");
        Assert.Equal("pessoal", vm.Entries.Single(e => e.Title == "GitHub").GroupPath);
        Assert.Empty(vm.DetailHistory); // mover não é edição: sem histórico
    }

    [AvaloniaFact]
    public async Task Copiar_e_mover_entrada_para_outro_banco_pelo_detalhe()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        var a = vm.Vaults.Single(v => v.Location.Path == _pathA);
        var b = vm.Vaults.Single(v => v.Location.Path == _pathB);

        // Copiar: com dois bancos, primeiro o banco (o atual vem primeiro), depois as pastas só dele.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        Assert.True(vm.CopySelectedEntryToCommand.CanExecute(null));
        vm.CopySelectedEntryToCommand.Execute(null);
        Assert.Equal("Copiar “GitHub” para…", vm.GroupPickerTitle);
        Assert.True(vm.IsPickingVault);
        Assert.Equal([a.Id, b.Id], vm.PickerVaults.Select(p => p.Vault.Id));
        Assert.True(vm.PickerVaults[0].IsCurrent);
        Assert.False(vm.CanGoBackToPickerVaults);
        Snapshot(window, "copiar-entrada-escolher-banco");
        vm.PickVaultCommand.Execute(vm.PickerVaults[1]);
        Assert.False(vm.IsPickingVault);
        Assert.True(vm.CanGoBackToPickerVaults);
        Assert.Equal("compartilhado", vm.GroupPickerSubtitle);
        Assert.All(vm.GroupPickerItems, i => Assert.Equal(b.Id, i.VaultId));
        Snapshot(window, "copiar-entrada-escolher-pasta");
        // Voltar (seta ou Esc) retorna aos bancos sem cancelar; de novo no outro banco, só as pastas dele.
        Assert.True(vm.GoBack());
        Assert.True(vm.IsGroupPickerOpen);
        Assert.True(vm.IsPickingVault);
        vm.PickVaultCommand.Execute(vm.PickerVaults[0]);
        Assert.All(vm.GroupPickerItems, i => Assert.Equal(a.Id, i.VaultId));
        Assert.Contains(vm.GroupPickerItems, i => i.IsCurrent && i.Group.Depth == 0);
        vm.BackToPickerVaultsCommand.Execute(null);
        vm.PickVaultCommand.Execute(vm.PickerVaults[1]);
        vm.PickGroupCommand.Execute(vm.GroupPickerItems.Single(i => i.Group.Depth == 0));
        // Enquanto grava: aviso com barra de progresso, que não some sozinho.
        Assert.True(vm.IsWorking);
        Assert.Equal("Copiando “GitHub” para “compartilhado”…", vm.WorkingMessage);
        Snapshot(window, "copiar-entrada-em-andamento");
        vm.CopySelectedEntryToCommand.Execute(null); // toque duplo durante a cópia: o 2º é ignorado
        vm.PickVaultCommand.Execute(vm.PickerVaults[1]);
        vm.PickGroupCommand.Execute(vm.GroupPickerItems.First(i => i.Group.Depth == 0));
        await WaitUntilAsync(() => vm.StatusMessage?.Contains("Cópia de") == true, "copiar e gravar a entrada");
        Assert.False(vm.IsWorking);
        Assert.Equal(b.Id, vm.SelectedEntry?.VaultId);
        Assert.Equal(2, vm.Entries.Count(e => e.Title == "GitHub"));
        Assert.Contains(vm.Entries, e => e.Title == "GitHub" && e.VaultId == a.Id); // a original continua

        // Mover para o outro banco: sai do de origem (vai para a lixeira dele) e aparece no destino.
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "E-mail");
        vm.MoveSelectedEntryCommand.Execute(null);
        Assert.True(vm.IsPickingVault);
        vm.PickVaultCommand.Execute(vm.PickerVaults.Single(p => p.Vault.Id == b.Id));
        vm.PickGroupCommand.Execute(vm.GroupPickerItems.First(i => i.Group.Depth == 0));
        await WaitUntilAsync(() => vm.StatusMessage?.Contains("movida para") == true, "mover entre bancos");
        Assert.Contains("lixeira", vm.StatusMessage);
        Assert.Equal(b.Id, vm.Entries.Single(e => e.Title == "E-mail").VaultId);
        Assert.Equal(b.Id, vm.SelectedEntry?.VaultId);
        Assert.Empty(vm.DetailHistory);

        // Nos arquivos: o destino tem as duas; na origem o E-mail só existe na lixeira (fora da busca).
        await Task.Run(async () =>
        {
            using var check = new VaultManager();
            using (var cred = new VaultCredentials(PasswordA))
                await check.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            Assert.Empty(check.Search("E-mail"));
            Assert.Single(check.Search("GitHub"));
        });
    }

    [AvaloniaFact]
    public async Task Celular_pastas_entrar_pelo_banco_voltar_sobe_e_chip_ou_autofill_saem()
    {
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        var a = vm.Vaults.Single(v => v.Location.Path == _pathA);

        vm.BrowseVaultCommand.Execute(a);
        await vm.CurrentGroup!.NewSubgroupCommand.ExecuteAsync(null);
        var novo = vm.FolderRows.Single(r => r.IsRenaming);
        novo.NameDraft = "Redes";
        await novo.CommitRenameCommand.ExecuteAsync(null);
        await MoveToGroupAsync(vm, "GitHub", vm.FolderRows.Single(r => r.Name == "Redes"));

        // Pelo cartão do banco (página Bancos) entra nas pastas e volta para a lista.
        vm.SelectedEntry = null;
        vm.OpenVaultsPageCommand.Execute(null);
        Assert.True(vm.ShowVaultsPage);
        Assert.False(vm.ShowGroupTree); // no celular a árvore não existe: a navegação é pela lista
        Snapshot(window, "bancos-celular-sem-arvore");
        vm.BrowseVaultCommand.Execute(a);
        Assert.True(vm.ShowEntriesPage);
        Assert.Equal(vm.Vaults.Single(v => v.Location.Path == _pathA).Id, vm.SelectedVaultFilter?.VaultId); // chip acompanha
        Assert.Equal(["Redes"], vm.FolderRows.Select(r => r.Name));
        Assert.Equal(["E-mail"], vm.Entries.Select(e => e.Title));
        Snapshot(window, "pastas-raiz-celular");

        vm.FolderRows.Single().SelectCommand.Execute(null);
        Assert.Equal(["GitHub"], vm.Entries.Select(e => e.Title));
        Snapshot(window, "pastas-subnivel-celular");

        // Voltar (do sistema) sobe um nível; na raiz sai das pastas; depois, o comportamento de sempre.
        Assert.True(vm.GoBack());
        Assert.True(vm.GroupFilter!.IsRoot);
        Assert.True(vm.GoBack());
        Assert.False(vm.HasGroupFilter);
        Assert.Equal(2, vm.Entries.Count); // lista inteira do banco A (o chip continua nele)

        // Outro chip desfaz o modo pastas; o modo autofill também olha tudo.
        vm.BrowseVaultCommand.Execute(a);
        vm.SelectedVaultFilter = vm.VaultFilters.Single(f => f.VaultId is null);
        Assert.False(vm.HasGroupFilter);
        Assert.Equal(4, vm.Entries.Count);
        vm.BrowseVaultCommand.Execute(a);
        vm.BeginAutofillPicking(new AutofillTarget("x", ""), _ => { }, () => { });
        Assert.False(vm.HasGroupFilter);
    }

    /// <summary>Banco grande como o de um uso real: 128 grupos em 3 níveis (8 áreas × 5 projetos × 2 clientes) e uma entrada por cliente.</summary>
    private async Task<string> CreateBigVaultAsync()
    {
        var path = Path.Combine(_dir, "grande.kdbx");
        await Task.Run(async () =>
        {
            using var vm = new VaultManager();
            using var cred = new VaultCredentials("senha-grande");
            var v = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), path), cred, "Grande");
            for (int a = 1; a <= 8; a++)
            {
                var ga = vm.CreateGroup(v.Id, $"Area {a:00}");
                for (int b = 1; b <= 5; b++)
                {
                    var gb = vm.CreateGroup(v.Id, $"Projeto {a:00}-{b:00}", ga);
                    for (int c = 1; c <= 2; c++)
                    {
                        var gc = vm.CreateGroup(v.Id, $"Cliente {a:00}-{b:00}-{c:00}", gb);
                        vm.CreateEntry(v.Id, new EntryEdit($"Servidor {a:00}-{b:00}-{c:00}", "adm", "pw", "", "", GroupId: gc));
                    }
                }
            }
            await vm.SaveAsync(v.Id);
        });
        return path;
    }

    [AvaloniaFact]
    public async Task Escala_120_grupos_filtrar_arvore_buscar_no_seletor_e_navegar_pelas_pastas()
    {
        var big = await CreateBigVaultAsync();
        var (window, vm, _, _) = Show(width: 1000, height: 800);
        await OpenAsync(vm, big, "senha-grande");
        var vault = vm.Vaults.Single();
        var tudo = await Task.Run(() => vm.GroupRows.Count);

        // Árvore: começa só com a raiz expandida (as 8 áreas); o resto aparece ao expandir.
        Assert.Equal(1 + 8, vm.GroupRows.Count);
        Assert.Equal(8, vm.GroupRows[0].EntryCount / 10); // 80 entradas na raiz (8 áreas × 5 projetos × 2 clientes)

        // Filtro da árvore: lista plana só do que casa, com o caminho embaixo.
        vm.GroupTreeFilter = "cliente 03-04";
        Assert.Equal(["Cliente 03-04-01", "Cliente 03-04-02"], vm.GroupRows.Select(r => r.Display));
        Assert.All(vm.GroupRows, r => Assert.True(r.IsFlat));
        Assert.Equal("grande / Area 03 / Projeto 03-04 / Cliente 03-04-01", vm.GroupRows[0].Subtitle);
        Snapshot(window, "arvore-filtro-120-desktop");
        vm.GroupRows[1].SelectCommand.Execute(null);
        Assert.Equal(["Servidor 03-04-02"], vm.Entries.Select(e => e.Title));
        vm.GroupTreeFilter = "";
        Assert.Equal(9, vm.GroupRows.Count); // tudo recolhido de novo (a seleção não abre a árvore sozinha)

        // Pastas: do banco até o cliente em 3 toques, sempre vendo só o nível.
        vm.BrowseVaultCommand.Execute(vault);
        Assert.Equal(8, vm.FolderRows.Count);
        vm.FolderRows.Single(r => r.Name == "Area 05").SelectCommand.Execute(null);
        Assert.Equal(5, vm.FolderRows.Count);
        Assert.Equal(["grande", "Area 05"], vm.Crumbs.Select(c => c.Name));
        vm.FolderRows.Single(r => r.Name == "Projeto 05-02").SelectCommand.Execute(null);
        Assert.Equal(2, vm.FolderRows.Count);
        vm.FolderRows[0].SelectCommand.Execute(null);
        Assert.Equal(["Servidor 05-02-01"], vm.Entries.Select(e => e.Title));
        Assert.Equal(4, vm.Crumbs.Count);

        // Seletor com ~130 grupos: digitar acha na hora; sem texto lista a árvore inteira.
        vm.StartMoveGroupForTest(vm.CurrentGroup!);
        Assert.Equal(1 + 8 + 40 + 80 - 1, vm.GroupPickerItems.Count); // raiz + 128 grupos, menos o próprio (folha)
        var antes = DateTime.UtcNow;
        vm.GroupPickerQuery = "projeto 07-03";
        Assert.Equal("Projeto 07-03", vm.GroupPickerItems[0].Name); // o que casa pelo nome vem primeiro
        Assert.Equal(3, vm.GroupPickerItems.Count);                  // …e depois os clientes dele (casam pelo caminho)
        Assert.True(DateTime.UtcNow - antes < TimeSpan.FromSeconds(1));
        vm.CloseGroupPickerCommand.Execute(null);
    }

    private async Task<string> CreateFolderGridVaultAsync()
    {
        var path = Path.Combine(_dir, "pastas-grade.kdbx");
        await Task.Run(async () =>
        {
            using var vm = new VaultManager();
            using var cred = new VaultCredentials("senha-grade");
            var v = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), path), cred, "Grade");
            vm.CreateGroup(v.Id, "Casa");
            vm.CreateGroup(v.Id, "Trabalho e projetos internos da empresa com um nome realmente comprido");
            vm.CreateGroup(v.Id, "Redes");
            var muitas = vm.CreateGroup(v.Id, "Muitas");
            vm.CreateGroup(v.Id, "Sub dentro de Muitas", muitas);
            for (int i = 1; i <= 1000; i++)
                vm.CreateEntry(v.Id, new EntryEdit($"Entrada {i:0000}", "usuario", "pw", "", "", GroupId: muitas));
            vm.CreateEntry(v.Id, new EntryEdit("Solta na raiz", "eu", "pw", "", ""));
            await vm.SaveAsync(v.Id);
        });
        return path;
    }

    [AvaloniaFact]
    public async Task Pastas_em_minicartoes_grade_adaptavel_e_lista_virtualizada_com_mil_entradas()
    {
        var path = await CreateFolderGridVaultAsync();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        window.MinWidth = 0; // o mínimo da janela (640) esconderia a largura real de celular
        window.Width = PhoneWidth;
        await OpenAsync(vm, path, "senha-grade");
        vm.BrowseVaultCommand.Execute(vm.Vaults.Single());
        Dispatcher.UIThread.RunJobs();

        // Celular: 2 colunas; 4 pastas = 2 linhas da grade, e a entrada solta vem depois, como linha-cartão.
        Assert.Equal(2, vm.FolderColumns);
        var linhas = vm.FolderListItems.OfType<FolderGridRow>().ToList();
        Assert.Equal([2, 2], linhas.Select(l => l.Cells.Count));
        Assert.IsType<FolderGridRow>(vm.FolderListItems[0]);
        Assert.Equal(["Solta na raiz"], vm.FolderListItems.OfType<EntryRef>().Select(e => e.Title));
        // Nome comprido: some a linha de contagem para o nome aparecer inteiro.
        var longa = linhas.SelectMany(l => l.Cells).Single(c => c.Node.Name.StartsWith("Trabalho"));
        Assert.False(longa.ShowCounts);
        Assert.All(linhas.SelectMany(l => l.Cells).Where(c => c != longa), c => Assert.True(c.ShowCounts));
        Snapshot(window, "pastas-minicartoes-celular");

        // Tocar numa linha da grade não seleciona nada; entrada solta seleciona normalmente.
        vm.SelectedFolderListItem = linhas[0];
        Assert.Null(vm.SelectedEntry);
        var solta = vm.Entries.Single();
        vm.SelectedFolderListItem = solta;
        Assert.Same(solta, vm.SelectedEntry);
        vm.SelectedEntry = null;

        // Largura pequena (ou fonte grande) cai para 1 coluna; larga sobe para mais colunas.
        vm.SetFolderListWidth(300);
        Assert.Equal(1, vm.FolderColumns);
        Assert.Equal(4, vm.FolderListItems.OfType<FolderGridRow>().Count());
        vm.SetFolderListWidth(700);
        Assert.Equal(4, vm.FolderColumns);
        Assert.Single(vm.FolderListItems.OfType<FolderGridRow>());
        vm.SetFolderListWidth(412 - 16 + 8);
        Assert.Equal(2, vm.FolderColumns);

        // Contagem do cartão: "1000 entradas · 1 sub".
        var muitas = linhas.SelectMany(l => l.Cells).Single(c => c.Node.Name == "Muitas").Node;
        Assert.Equal("1000 entradas · 1 sub", muitas.CountsText);

        // Entrar na pasta com 1.000 entradas: a lista só monta o que aparece (virtualizada).
        muitas.SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1000, vm.Entries.Count);
        var lista = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "FolderList");
        var montados = lista.GetVisualDescendants().OfType<ListBoxItem>().Count();
        Assert.InRange(montados, 1, 60);
        Snapshot(window, "pastas-mil-entradas-celular");

        // Pasta sem nada: aviso como item da própria lista.
        vm.FolderUpCommand.Execute(null);
        vm.FolderRows.Single(r => r.Name == "Casa").SelectCommand.Execute(null);
        Assert.Equal([FolderEmptyItem.Instance], vm.FolderListItems);
        Assert.True(vm.ShowFolderEmpty);
    }

    [AvaloniaFact]
    public async Task Janela_do_desktop_ao_voltar_o_foco_puxa_o_que_outro_dispositivo_gravou()
    {
        var (window, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.DoesNotContain(vm.Entries, e => e.Title == "Gravada no celular");

        // "O celular" grava no mesmo arquivo (pasta sincronizada) enquanto o desktop está aberto.
        await Task.Run(async () =>
        {
            using var outro = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await outro.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            outro.AddEntry(v.Id, "Gravada no celular", "u", "p");
            await outro.SaveAsync(v.Id);
        });

        window.Hide();
        window.Show(); // a janela é ativada de novo: o evento Activated faz a busca
        for (int i = 0; i < 100 && !vm.Entries.Any(e => e.Title == "Gravada no celular"); i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Contains(vm.Entries, e => e.Title == "Gravada no celular");
        Assert.Contains("atualizado com novidades", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Janela_do_desktop_bloqueia_sozinha_depois_de_ficar_sem_foco_e_tem_botao_sincronizar_sempre()
    {
        var (window, vm, _, time) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectTabCommand.Execute(MainTab.Vaults);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(FindButton(window, "Sincronizar agora")); // visível mesmo com tudo em dia
        Snapshot(window, "bancos-sincronizar-desktop");
        Assert.NotNull(vm.Vaults.Single().LastCheckedAt);

        // Pouco tempo sem foco: continua aberto.
        vm.OnWindowDeactivated();
        time.Advance(TimeSpan.FromMinutes(1));
        vm.OnWindowActivated();
        Assert.True(vm.HasVaults);

        // Mais que o limite: ao voltar, bloqueia tudo.
        vm.OnWindowDeactivated();
        time.Advance(TimeSpan.FromMinutes(6));
        vm.OnWindowActivated();
        for (int i = 0; i < 100 && vm.HasVaults; i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.False(vm.HasVaults);
        Assert.Contains("inatividade", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Seguranca_trocar_senha_valida_campos_grava_atualiza_biometria_e_so_a_nova_abre()
    {
        var bio = new FakeQuickUnlock();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight, quickUnlock: bio);
        await OpenAsync(vm, _pathA, PasswordA);
        Assert.True(bio.IsEnrolled(KeyA));
        var vault = vm.Vaults.Single();

        vm.OpenVaultSecurityCommand.Execute(vault);
        Assert.True(vm.ShowVaultSecurityPage);
        Assert.True(vm.SecUsesPassword);
        Assert.False(vm.SecUsesKeyFile);
        Assert.StartsWith("Argon2id", vm.SecKdfCurrent);
        Snapshot(window, "seguranca-celular");

        // Validações, uma por vez.
        vm.SecCurrentPassword = "errada";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Equal("A senha atual não confere.", vm.SecError);
        vm.SecCurrentPassword = PasswordA;
        vm.SecNewPassword = "nova-senha-falsa";
        vm.SecConfirmPassword = "outra";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Equal("As senhas novas não conferem.", vm.SecError);
        vm.SecNewPassword = vm.SecConfirmPassword = PasswordA;
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Equal("A senha nova é igual à atual.", vm.SecError);
        vm.SecNewPassword = vm.SecConfirmPassword = "";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Contains("Informe a senha nova", vm.SecError);

        // Troca de verdade.
        vm.SecNewPassword = vm.SecConfirmPassword = "nova-senha-falsa";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Null(vm.SecError);
        Assert.False(vm.IsVaultSecurityOpen);
        Assert.Equal("", vm.SecNewPassword); // não deixa a senha pendurada
        Assert.Contains("trocada", vm.StatusMessage);
        Assert.Contains("biometria foi atualizada", vm.StatusMessage);
        Assert.Equal("nova-senha-falsa", bio.StoredPassword(KeyA)); // a biometria já guarda a nova

        // O arquivo mudou: a antiga não abre mais, a nova abre.
        await Task.Run(async () =>
        {
            var loc = new VaultLocation(new LocalFileStorageProvider(), _pathA);
            using var old = new VaultCredentials(PasswordA);
            using (var m = new VaultManager())
                await Assert.ThrowsAsync<VaultAuthenticationException>(() => m.OpenAsync(loc, old));
            using var ok = new VaultCredentials("nova-senha-falsa");
            using var m2 = new VaultManager();
            await m2.OpenAsync(loc, ok);
            Assert.Equal(2, m2.Search("").Count);
        });
    }

    [AvaloniaFact]
    public async Task Seguranca_keyfile_gerar_novo_salva_antes_de_usar_e_os_recentes_acompanham()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        var vault = vm.Vaults.Single();
        vm.OpenVaultSecurityCommand.Execute(vault);
        Assert.True(vm.SecUsesKeyFile);
        Assert.Equal(["Manter o keyfile atual", "Remover o keyfile (abrir só com a senha)", "Usar outro keyfile…", "Gerar um keyfile novo…"],
            vm.SecKeyFileChoices.Select(c => c.Label));

        // Escolher "gerar" pede onde salvar; cancelar volta para "manter".
        vm.SelectedSecKeyFileChoice = vm.SecKeyFileChoices[3];
        await WaitUntilAsync(() => vm.SelectedSecKeyFileChoice?.Value == 0, "cancelar o salvar volta a opção");
        Assert.Equal("", vm.SecKeyFileInfo);

        var novoKeyfile = Path.Combine(_dir, "novo-compartilhado.keyx");
        ui.NextCreates.Enqueue(new PickedFile(novoKeyfile, null, "novo-compartilhado.keyx"));
        vm.SelectedSecKeyFileChoice = vm.SecKeyFileChoices[3];
        await WaitUntilAsync(() => vm.SecHasKeyFileInfo, "gerar e salvar o keyfile novo");
        Assert.True(File.Exists(novoKeyfile)); // salvo ANTES de trocar a chave
        Assert.Contains("Guarde-o", vm.SecKeyFileInfo);

        vm.SecCurrentPassword = PasswordB;
        vm.SecNewPassword = vm.SecConfirmPassword = "senha-b-nova";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Null(vm.SecError);

        // Recentes apontam para o keyfile novo; reabrir pelos recentes funciona com ele.
        Assert.Equal(novoKeyfile, vm.RecentVaults.Single().KeyFilePath);
        await vm.LockAllCommand.ExecuteAsync(null);
        vm.OpenRecentCommand.Execute(vm.RecentVaults.Single());
        Assert.Equal(novoKeyfile, vm.OpenKeyFile);
        vm.OpenPassword = "senha-b-nova";
        await vm.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(vm.OpenError);
        Assert.Equal(2, vm.Entries.Count);

        // O keyfile antigo não abre mais o banco.
        await Task.Run(async () =>
        {
            using var antigo = new VaultCredentials("senha-b-nova", _keyFile);
            using var m = new VaultManager();
            await Assert.ThrowsAsync<VaultAuthenticationException>(
                () => m.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathB), antigo));
        });
    }

    [AvaloniaFact]
    public async Task Seguranca_remover_keyfile_e_manter_so_trocando_a_senha()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        vm.OpenVaultSecurityCommand.Execute(vm.Vaults.Single());

        // Remover exige senha nova (sem keyfile, só a senha protege).
        vm.SelectedSecKeyFileChoice = vm.SecKeyFileChoices[1];
        vm.SecCurrentPassword = PasswordB;
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Contains("senha nova", vm.SecError);
        vm.SecNewPassword = vm.SecConfirmPassword = "so-senha-b";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Null(vm.SecError);
        Assert.Null(vm.RecentVaults.Single().KeyFilePath); // o recente deixa de pedir keyfile

        await Task.Run(async () =>
        {
            using var cred = new VaultCredentials("so-senha-b");
            using var m = new VaultManager();
            await m.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathB), cred);
            Assert.False(m.UsesKeyFile(m.OpenVaults.Single().Id));
        });
    }

    [AvaloniaFact]
    public async Task Seguranca_kdf_medir_aplicar_gravar_e_voltar_ao_padrao()
    {
        var (window, vm, _, _) = Show(width: 1000, height: 900);
        await OpenAsync(vm, _pathA, PasswordA);
        var vault = vm.Vaults.Single();
        vm.OpenVaultSecurityCommand.Execute(vault);
        Assert.True(vm.ShowVaultSecurityDialog);
        Assert.False(vm.SecKdfIsAes);

        vm.SelectedSecKdfMemory = vm.SecKdfMemoryChoices.Single(c => c.Value == 32);
        vm.SelectedSecKdfIterations = vm.SecKdfIterationChoices.Single(c => c.Value == 4);
        vm.SelectedSecKdfParallelism = vm.SecKdfParallelismChoices.Single(c => c.Value == 4);
        await vm.MeasureKdfCommand.ExecuteAsync(null);
        Assert.Contains("Abrir este banco leva", vm.SecMeasureText);
        Snapshot(window, "seguranca-kdf-desktop");

        await vm.ApplyKdfCommand.ExecuteAsync(null);
        Assert.Null(vm.SecError);
        Assert.Equal("Argon2id · 32 MiB · 4 passes · 4 threads", vm.SecKdfCurrent);
        Assert.Contains("Criptografia atualizada", vm.SecKdfMessage);

        // Memória alta avisa; padrão do app volta aos valores iniciais (sem gravar até aplicar).
        vm.SelectedSecKdfMemory = vm.SecKdfMemoryChoices.Single(c => c.Value == 512);
        Assert.True(vm.SecHasKdfWarning);
        vm.ResetKdfDefaultsCommand.Execute(null);
        Assert.Equal(VaultManager.DefaultKdf.MemoryMiB, (ulong)vm.SelectedSecKdfMemory!.Value);
        Assert.False(vm.SecHasKdfWarning);
        Assert.Equal("Argon2id · 32 MiB · 4 passes · 4 threads", vm.SecKdfCurrent); // ainda o aplicado

        // Gravou no arquivo.
        await Task.Run(async () =>
        {
            using var cred = new VaultCredentials(PasswordA);
            using var m = new VaultManager();
            await m.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            var k = m.GetKdf(m.OpenVaults.Single().Id);
            Assert.Equal((4UL, 32UL, 4U), (k.Iterations, k.MemoryMiB, k.Parallelism));
        });
    }

    [AvaloniaFact]
    public async Task Seguranca_banco_remoto_sem_conexao_recusa_a_troca_e_nada_muda()
    {
        var (_, vm, _, docs, cache) = await OpenDriveVaultAsync();
        var vault = vm.Vaults.Single();
        vm.OpenVaultSecurityCommand.Execute(vault);

        docs.Online = false;
        vm.SecCurrentPassword = PasswordA;
        vm.SecNewPassword = vm.SecConfirmPassword = "nova-offline";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.NotNull(vm.SecError);
        Assert.Contains("Sem conexão", vm.SecError);
        Assert.True(vm.IsVaultSecurityOpen); // fica na tela para tentar de novo
        Assert.False(vault.HasPendingChanges);
        Assert.False(cache.HasPending());

        docs.Online = true; // voltou: a mesma tela troca
        vm.SecCurrentPassword = PasswordA;
        vm.SecNewPassword = vm.SecConfirmPassword = "nova-offline";
        await vm.ChangeMasterKeyCommand.ExecuteAsync(null);
        Assert.Null(vm.SecError);
        Assert.Contains("outros aparelhos", vm.StatusMessage);
    }

    // ---- Saúde dos bancos ----

    /// <summary>Banco de teste com senha fraca e repetida (as de "pessoal" são longas o bastante para não pesar).</summary>
    private async Task<string> CreateHealthVaultAsync()
    {
        var path = Path.Combine(_dir, "saude.kdbx");
        await Task.Run(async () =>
        {
            using var vm = new VaultManager();
            using var c = new VaultCredentials(PasswordA);
            var v = await vm.CreateAsync(new VaultLocation(new LocalFileStorageProvider(), path), c, "Saúde");
            vm.AddEntry(v.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
            vm.AddEntry(v.Id, "Fraca", "u", "123456");
            vm.AddEntry(v.Id, "Repetida A", "u", "Outra-Senha-Forte-9182!");
            vm.AddEntry(v.Id, "Repetida B", "u", "Outra-Senha-Forte-9182!");
            await vm.SaveAsync(v.Id);
        });
        return path;
    }

    private sealed class FakePwned(Func<string, string> body, bool fail = false) : IPwnedRangeSource
    {
        public List<string> Prefixes { get; } = [];
        public bool Fail { get; set; } = fail;

        public Task<string> GetRangeAsync(string prefix, CancellationToken ct = default)
        {
            Prefixes.Add(prefix);
            if (Fail) throw new HttpRequestException("sem conexão");
            return Task.FromResult(body(prefix));
        }
    }

    private static string Sha1Hex(string s) =>
        Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(s)));

    [AvaloniaFact]
    public async Task Saude_lista_entradas_com_problema_e_toque_abre_a_entrada()
    {
        var path = await CreateHealthVaultAsync();
        var (window, vm, _, _) = Show(width: PhoneWidth, height: PhoneHeight);
        await OpenAsync(vm, path, PasswordA);
        vm.OpenSettingsCommand.Execute(null);

        await vm.OpenHealthCommand.ExecuteAsync(vm.Vaults.Single());
        Assert.True(vm.ShowHealthPage);
        Assert.Equal("saude", vm.HealthTitle);
        Assert.Contains("4 entradas verificadas · 3 com problemas", vm.HealthSummary);
        Assert.Equal(["Repetida A", "Repetida B", "Fraca"], vm.HealthRows.Select(r => r.Entry.Title).ToArray());
        Assert.Contains("Senha repetida em 2 entradas", vm.HealthRows[0].Problems);
        Assert.Equal("Senha fraca", vm.HealthRows.Single(r => r.Entry.Title == "Fraca").Problems);
        Assert.False(vm.BreachCheckAvailable); // sem fonte de consulta, a seção de vazamentos não existe
        Snapshot(window, "saude-celular");

        vm.OpenHealthEntryCommand.Execute(vm.HealthRows.Single(r => r.Entry.Title == "Fraca"));
        Assert.False(vm.IsHealthOpen);
        Assert.False(vm.IsSettingsOpen);
        Assert.Equal("Fraca", vm.SelectedEntry?.Title);
        Assert.True(vm.ShowDetailPage);
    }

    [AvaloniaFact]
    public async Task Saude_de_todos_os_bancos_e_voltar_fecha()
    {
        var (_, vm, _, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        await OpenAsync(vm, _pathB, PasswordB, _keyFile);
        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.HasSeveralVaults);

        await vm.OpenHealthCommand.ExecuteAsync(null);
        Assert.True(vm.ShowHealthPane); // no desktop a saúde é uma aba do trilho
        Assert.False(vm.ShowHealthDialog);
        Assert.Equal(MainTab.Health, vm.SelectedTab);
        Assert.Equal("Todos os bancos", vm.HealthTitle);
        Assert.Contains("4 entradas verificadas", vm.HealthSummary);

        Assert.True(vm.GoBack());
        Assert.False(vm.IsHealthOpen);
        Assert.True(vm.IsSettingsOpen); // volta para as configurações
        Assert.Equal(MainTab.Settings, vm.SelectedTab);
        await vm.LockAllCommand.ExecuteAsync(null);
        Assert.False(vm.IsHealthOpen);
    }

    [AvaloniaFact]
    public async Task Saude_vazamentos_so_consulta_depois_do_aviso_e_destaca_a_senha_vazada()
    {
        var pwned = new FakePwned(prefix =>
        {
            var hash = Sha1Hex("gh-senha-falsa");
            return prefix == hash[..5] ? $"{hash[5..]}:1234\r\n0000000000000000000000000000000000A:0" : "";
        });
        var path = await CreateHealthVaultAsync();
        var (window, vm, _, _) = Show(pwned: pwned);
        await OpenAsync(vm, path, PasswordA);
        vm.OpenSettingsCommand.Execute(null);
        await vm.OpenHealthCommand.ExecuteAsync(vm.Vaults.Single());
        Assert.True(vm.BreachCheckAvailable);
        Assert.True(vm.ShowBreachStartButton);

        vm.AskBreachCheckCommand.Execute(null);
        Assert.True(vm.IsConfirmingBreachCheck);
        Assert.False(vm.ShowBreachStartButton);
        Assert.Empty(pwned.Prefixes); // nada sai antes de o usuário confirmar
        Snapshot(window, "saude-aviso-vazamento");

        vm.CancelBreachCheckCommand.Execute(null);
        Assert.Empty(pwned.Prefixes);

        vm.AskBreachCheckCommand.Execute(null);
        await vm.RunBreachCheckCommand.ExecuteAsync(null);
        Assert.Equal(3, pwned.Prefixes.Count); // senhas iguais dividem a consulta
        Assert.All(pwned.Prefixes, p => Assert.Equal(5, p.Length));
        Assert.Contains("1 de 4", vm.BreachResult);
        var first = vm.HealthRows.First();
        Assert.Equal("GitHub", first.Entry.Title); // vazada vem primeiro
        Assert.True(first.IsBreached);
        Assert.Contains("1", first.Problems); Assert.Contains("234", first.Problems); // contagem 1234 com separador de milhar da cultura
        Snapshot(window, "saude-vazamento-resultado");
    }

    [AvaloniaFact]
    public async Task Saude_vazamentos_sem_conexao_mostra_erro_e_permite_tentar_de_novo()
    {
        var pwned = new FakePwned(_ => "", fail: true);
        var (_, vm, _, _) = Show(pwned: pwned);
        await OpenAsync(vm, _pathA, PasswordA);
        await vm.OpenHealthCommand.ExecuteAsync(vm.Vaults.Single());

        vm.AskBreachCheckCommand.Execute(null);
        await vm.RunBreachCheckCommand.ExecuteAsync(null);
        Assert.Contains("Não foi possível consultar", vm.BreachError);
        Assert.Null(vm.BreachResult);
        Assert.False(vm.IsBreachChecking);
        Assert.True(vm.ShowBreachStartButton);

        pwned.Fail = false;
        vm.AskBreachCheckCommand.Execute(null);
        await vm.RunBreachCheckCommand.ExecuteAsync(null);
        Assert.Null(vm.BreachError);
        Assert.Contains("Nenhuma", vm.BreachResult);
    }

    // ---- Importar contas de verificação (2FA) -------------------------------------------------------

    /// <summary>QR de migração com contas de segredos distintos (falsos) e posição no lote.</summary>
    private static string MigrationLote(int size, int index, long batchId, params (string Name, string Issuer, byte Seed)[] contas)
    {
        var payload = contas.SelectMany(c => PbBytes(1,
            [.. PbBytes(1, [c.Seed, 2, 3, 4, 5, 6, 7, 8, 9, 10]), .. PbStr(2, c.Name), .. PbStr(3, c.Issuer),
             .. PbInt(4, 1), .. PbInt(5, 1), .. PbInt(6, 2)])).ToList();
        payload.AddRange(PbInt(3, size)); payload.AddRange(PbInt(4, index)); payload.AddRange(PbInt(5, batchId));
        return "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String([.. payload]));
    }

    [AvaloniaFact]
    public async Task Importar_2FA_junta_QR_de_imagem_e_da_area_de_transferencia_e_cria_as_entradas()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenImportCommand.Execute(null);
        Assert.True(vm.IsImportOpen);

        ui.NextPicks.Enqueue(new PickedFile(QrPng(MigrationLote(2, 0, 9, ("ana", "Nuvem", 11), ("bia", "Chat", 12))), null, "1.png"));
        await vm.ImportFromImageCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.ImportRows.Count);
        Assert.Contains("Faltam o QR 2 de 2", vm.ImportBatchNote);

        ui.ClipboardImage = File.ReadAllBytes(QrPng(MigrationLote(2, 1, 9, ("caio", "Loja", 13))));
        await vm.ImportFromClipboardImageCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.ImportRows.Count);
        Assert.Null(vm.ImportBatchNote);
        Assert.Equal("Importar 3 contas", vm.ImportButtonText);

        vm.ImportRows.Single(r => r.Account.Issuer == "Chat").IsSelected = false;
        await vm.RunImportCommand.ExecuteAsync(null);

        Assert.False(vm.IsImportOpen);
        Assert.Contains("2 contas importadas", vm.StatusMessage);
        Assert.Contains(vm.Entries, e => e.Title == "Nuvem" && e.UserName == "ana");
        Assert.DoesNotContain(vm.Entries, e => e.Title == "Chat");
    }

    [AvaloniaFact]
    public async Task Importar_2FA_marca_conta_que_o_banco_ja_tem_e_nao_importa_de_novo()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenImportCommand.Execute(null);
        ui.Clipboard = "otpauth://totp/Site:eu?secret=JBSWY3DPEHPK3PXP&issuer=Site";
        await vm.ImportFromClipboardTextCommand.ExecuteAsync(null);
        await vm.RunImportCommand.ExecuteAsync(null);
        Assert.Contains(vm.Entries, e => e.Title == "Site");

        vm.OpenImportCommand.Execute(null);
        await vm.ImportFromClipboardTextCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.ImportRows);
        Assert.False(row.IsSelected);
        Assert.Equal("Já existe neste banco", row.Note);
        Assert.False(vm.ImportCanRun);
    }

    [AvaloniaFact]
    public async Task Importar_2FA_avisa_quando_nao_ha_QR_nem_texto_valido()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenImportCommand.Execute(null);

        await vm.ImportFromClipboardImageCommand.ExecuteAsync(null);
        Assert.Contains("imagem na área de transferência", vm.ImportError);

        ui.Clipboard = "qualquer coisa";
        await vm.ImportFromClipboardTextCommand.ExecuteAsync(null);
        Assert.Contains("otpauth://", vm.ImportError);
        Assert.Empty(vm.ImportRows);

        vm.SelectedImportSource = MainViewModel.ImportSources.Single(x => x.Id == "authy");
        Assert.False(vm.ImportAcceptsQr);
        Assert.True(vm.GoBack()); // voltar fecha a tela
        Assert.False(vm.IsImportOpen);
    }

    [AvaloniaFact]
    public async Task QR_da_area_de_transferencia_preenche_a_chave_TOTP_do_formulario()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        ui.ClipboardImage = File.ReadAllBytes(QrPng(RfcSecret));
        await vm.ScanTotpQrFromClipboardCommand.ExecuteAsync(null);
        Assert.Null(vm.EditError);
        Assert.Equal(RfcSecret, vm.EditTotp);
    }

    [AvaloniaFact]
    public async Task Importar_2FA_de_arquivo_JSON_do_Aegis_inclusive_HOTP_e_gera_o_proximo_codigo()
    {
        var (window, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenImportCommand.Execute(null);
        vm.SelectedImportSource = MainViewModel.ImportSources.Single(x => x.Id == "aegis");
        Assert.True(vm.ImportAcceptsFile);
        Assert.False(vm.ImportAcceptsQr);

        var json = Path.Combine(Path.GetTempPath(), $"aegis-{Guid.NewGuid():N}.json");
        File.WriteAllText(json, """
            {"version":1,"header":{"slots":null,"params":null},"db":{"version":2,"entries":[
              {"type":"hotp","name":"tok","issuer":"Cofre","info":{"secret":"GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ","algo":"SHA1","digits":6,"counter":0}},
              {"type":"steam","name":"j","issuer":"Jogo","info":{"secret":"JBSWY3DPEHPK3PXP","algo":"SHA1","digits":5}}]}}
            """);
        try
        {
            ui.NextPicks.Enqueue(new PickedFile(json, null, "aegis.json"));
            await vm.ImportFromFileCommand.ExecuteAsync(null);
        }
        finally { File.Delete(json); }
        Assert.Null(vm.ImportError);
        Assert.Contains("Aegis", vm.ImportMessage);
        Assert.Contains("HOTP", vm.ImportMessage);
        Assert.Contains("1 pulada", vm.ImportMessage);
        Snapshot(window, "i1-importar-aegis");
        await vm.RunImportCommand.ExecuteAsync(null);

        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "Cofre");
        Assert.True(vm.DetailIsHotp);
        Assert.False(vm.DetailHasTotp); // sem contagem regressiva de TOTP
        Assert.Equal("", vm.HotpDisplay);

        await vm.GenerateNextHotpCommand.ExecuteAsync(null);
        Assert.Equal("755 224", vm.HotpDisplay);
        Assert.Contains("Contador usado: 0", vm.HotpInfo);
        Snapshot(window, "i2-detalhe-hotp");
        await vm.CopyHotpCommand.ExecuteAsync(null);
        Assert.Equal("755224", ui.Clipboard);

        await vm.GenerateNextHotpCommand.ExecuteAsync(null);
        Assert.Equal("287 082", vm.HotpDisplay); // contador 1: o código mudou porque o contador foi gravado

        // A sincronização de fundo traz novidades e remonta a lista: o código já pedido (contador gasto) continua na tela.
        await Task.Run(async () =>
        {
            using var outro = new VaultManager();
            using var cred = new VaultCredentials(PasswordA);
            var v = await outro.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), _pathA), cred);
            outro.AddEntry(v.Id, "Gravada no celular", "u", "p");
            await outro.SaveAsync(v.Id);
        });
        await vm.SyncVaultCommand.ExecuteAsync(vm.Vaults.Single());
        Assert.Equal("Cofre", vm.SelectedEntry?.Title);
        Assert.Equal("287 082", vm.HotpDisplay);
        Assert.Contains("Contador usado: 1", vm.HotpInfo);
        await vm.CopyHotpCommand.ExecuteAsync(null);
        Assert.Equal("287082", ui.Clipboard);
    }

    [AvaloniaFact]
    public async Task Importar_2FA_de_arquivo_criptografado_ou_grande_demais_mostra_erro_claro()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.OpenImportCommand.Execute(null);
        vm.SelectedImportSource = MainViewModel.ImportSources.Single(x => x.Id == "bitwarden");

        var json = Path.Combine(Path.GetTempPath(), $"bw-{Guid.NewGuid():N}.json");
        File.WriteAllText(json, """{"encrypted":true,"items":[]}""");
        try
        {
            ui.NextPicks.Enqueue(new PickedFile(json, null, "bw.json"));
            await vm.ImportFromFileCommand.ExecuteAsync(null);
        }
        finally { File.Delete(json); }
        Assert.Contains("criptografada", vm.ImportError);
        Assert.Empty(vm.ImportRows);

        var grande = Path.Combine(Path.GetTempPath(), $"grande-{Guid.NewGuid():N}.json");
        await using (var f = File.Create(grande)) f.SetLength(6 * 1024 * 1024);
        try
        {
            ui.NextPicks.Enqueue(new PickedFile(grande, null, "grande.json"));
            await vm.ImportFromFileCommand.ExecuteAsync(null);
        }
        finally { File.Delete(grande); }
        Assert.Contains("grande demais", vm.ImportError);
    }

    // ---- QR code do TOTP ---------------------------------------------------------------------------

    private string QrPng(string text, bool transparentBackground = false)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = transparentBackground
            ? new QRCoder.PngByteQRCode(data).GetGraphic(8, [0, 0, 0, 255], [255, 255, 255, 0])
            : new QRCoder.PngByteQRCode(data).GetGraphic(8);
        var path = Path.Combine(_dir, $"qr-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, png);
        return path;
    }

    private static byte[] PbVarint(long v)
    {
        var l = new List<byte>();
        while (v >= 0x80) { l.Add((byte)(v | 0x80)); v >>= 7; }
        l.Add((byte)v);
        return [.. l];
    }

    private static byte[] PbBytes(int n, byte[] b) => [.. PbVarint(n << 3 | 2), .. PbVarint(b.Length), .. b];
    private static byte[] PbStr(int n, string s) => PbBytes(n, System.Text.Encoding.UTF8.GetBytes(s));
    private static byte[] PbInt(int n, long v) => [.. PbVarint(n << 3), .. PbVarint(v)];

    private static string MigrationQrText(params (string Name, string Issuer)[] contas)
    {
        var payload = contas.SelectMany(c => PbBytes(1,
            [.. PbBytes(1, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]), .. PbStr(2, c.Name), .. PbStr(3, c.Issuer),
             .. PbInt(4, 1), .. PbInt(5, 1), .. PbInt(6, 2)])).ToArray();
        return "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String(payload));
    }

    [AvaloniaFact]
    public async Task QR_de_imagem_preenche_a_chave_TOTP_e_grava()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        ui.NextPicks.Enqueue(new PickedFile(QrPng(RfcSecret), null, "qr.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.Null(vm.EditError);
        Assert.Equal(RfcSecret, vm.EditTotp);

        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Null(vm.EditError);
        Assert.True(vm.DetailHasTotp);
    }

    [AvaloniaFact]
    public async Task QR_com_fundo_transparente_tambem_e_lido()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        ui.NextPicks.Enqueue(new PickedFile(QrPng(RfcSecret, transparentBackground: true), null, "qr.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.Equal(RfcSecret, vm.EditTotp);
    }

    [AvaloniaFact]
    public async Task QR_de_migracao_com_varias_contas_pede_escolha()
    {
        var (window, vm, ui, _) = Show(width: 1000, height: 1100);
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        ui.NextPicks.Enqueue(new PickedFile(QrPng(MigrationQrText(("ana@x.com", "GitHub"), ("bia", "Banco"))), null, "migracao.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.True(vm.HasTotpChoices);
        Assert.Equal(["GitHub (ana@x.com)", "Banco (bia)"], vm.TotpChoices.Select(c => c.DisplayName));
        Assert.Equal(_editTotpAntes(vm), vm.EditTotp); // nada foi preenchido ainda
        Snapshot(window, "totp-qr-escolher-conta");

        vm.ChooseTotpAccountCommand.Execute(vm.TotpChoices[1]);
        Assert.False(vm.HasTotpChoices);
        Assert.StartsWith("otpauth://totp/Banco", vm.EditTotp);
        Assert.Contains("secret=AEBAGBAFAYDQQCIK", vm.EditTotp);
        await vm.SaveEditCommand.ExecuteAsync(null);
        Assert.Null(vm.EditError);
        Assert.True(vm.DetailHasTotp);

        static string _editTotpAntes(MainViewModel v) => v.EditTotp;
    }

    [AvaloniaFact]
    public async Task QR_de_migracao_com_uma_conta_preenche_direto()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);

        ui.NextPicks.Enqueue(new PickedFile(QrPng(MigrationQrText(("ana", "GitHub"))), null, "m.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.False(vm.HasTotpChoices);
        Assert.StartsWith("otpauth://totp/GitHub", vm.EditTotp);
    }

    [AvaloniaFact]
    public async Task Imagem_sem_QR_ou_QR_de_outro_tipo_mostram_erro_e_nao_mexem_na_chave()
    {
        var (_, vm, ui, _) = Show();
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        vm.EditTotp = "";

        ui.NextPicks.Enqueue(new PickedFile(QrPng("https://exemplo.com"), null, "site.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.Contains("não é de verificação", vm.EditError);

        var naoImagem = Path.Combine(_dir, "texto.png");
        await File.WriteAllTextAsync(naoImagem, "isso não é uma imagem");
        ui.NextPicks.Enqueue(new PickedFile(naoImagem, null, "texto.png"));
        await vm.ScanTotpQrFromImageCommand.ExecuteAsync(null);
        Assert.Contains("imagem", vm.EditError);
        Assert.Equal("", vm.EditTotp);
    }

    [AvaloniaFact]
    public async Task Camera_preenche_a_chave_e_trata_cancelamento_e_permissao_negada()
    {
        var respostas = new Queue<Func<string?>>();
        respostas.Enqueue(() => RfcSecret);
        respostas.Enqueue(() => null); // cancelou
        respostas.Enqueue(() => throw new InvalidOperationException("Permissão da câmera negada."));
        var (_, vm, _, _) = Show(scanQr: () => Task.FromResult(respostas.Dequeue()()));
        await OpenAsync(vm, _pathA, PasswordA);
        vm.SelectedEntry = vm.Entries.Single(e => e.Title == "GitHub");
        vm.EditSelectedCommand.Execute(null);
        Assert.True(vm.CanScanQrWithCamera);

        await vm.ScanTotpQrFromCameraCommand.ExecuteAsync(null);
        Assert.Equal(RfcSecret, vm.EditTotp);

        vm.EditTotp = "";
        await vm.ScanTotpQrFromCameraCommand.ExecuteAsync(null); // cancelado: nada muda
        Assert.Equal("", vm.EditTotp);
        Assert.Null(vm.EditError);

        await vm.ScanTotpQrFromCameraCommand.ExecuteAsync(null);
        Assert.Equal("Permissão da câmera negada.", vm.EditError);
    }

    [AvaloniaFact]
    public async Task Sem_camera_na_plataforma_o_botao_nao_aparece()
    {
        var (_, vm, _, _) = Show();
        Assert.False(vm.CanScanQrWithCamera);
        await Task.CompletedTask;
    }
}
