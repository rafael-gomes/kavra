using Vault.Storage;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Provedor "remoto" de mentira (arquivos numa pasta) que pode ficar sem conexão.</summary>
internal sealed class FlakyRemoteProvider : IStorageProvider
{
    private readonly LocalFileStorageProvider _inner = new();
    public bool Online { get; set; } = true;
    public Exception? OfflineError { get; set; }
    public string ProviderId => "remoto-falso";

    /// <summary>Roda uma vez, no meio do próximo envio (simula o usuário mexendo no banco enquanto ele é gravado).</summary>
    public Action? DuringNextUpload { get; set; }

    private void Check()
    {
        if (!Online) throw OfflineError ?? new StorageUnavailableException("Sem conexão (teste).");
    }

    public Task<IReadOnlyList<StorageFileInfo>> ListAsync(string folder, CancellationToken ct = default)
    {
        Check();
        return _inner.ListAsync(folder, ct);
    }

    public Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        Check();
        return _inner.DownloadAsync(path, ct);
    }

    public Task<RemoteVersion?> GetVersionAsync(string path, CancellationToken ct = default)
    {
        Check();
        return _inner.GetVersionAsync(path, ct);
    }

    public Task<RemoteVersion> UploadAsync(string path, ReadOnlyMemory<byte> content, RemoteVersion? expectedVersion,
        CancellationToken ct = default)
    {
        Check();
        var during = DuringNextUpload;
        DuringNextUpload = null;
        during?.Invoke();
        return _inner.UploadAsync(path, content, expectedVersion, ct);
    }

    public string DescribePath(string path) => path;
}

public sealed class OfflineCacheTests : IDisposable
{
    private const string Password = "senha-de-teste";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-off-").FullName;
    private readonly FlakyRemoteProvider _remote = new();
    private readonly FileOfflineCache _cache;

    public OfflineCacheTests() => _cache = new FileOfflineCache(Path.Combine(_dir, "cache"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private VaultLocation Loc => new(_remote, Path.Combine(_dir, "remoto.kdbx"));

    /// <summary>Banco "no serviço remoto" criado por outro dispositivo (sem cache), com uma entrada.</summary>
    private async Task SeedRemoteAsync()
    {
        using var vm = new VaultManager();
        using var cred = new VaultCredentials(Password);
        var v = await vm.CreateAsync(Loc, cred, "Remoto");
        vm.AddEntry(v.Id, "GitHub", "rafael-teste", "senha-falsa", "https://github.com");
        await vm.SaveAsync(v.Id);
    }

    private static async Task<OpenVault> OpenAsync(VaultManager vm, VaultLocation loc)
    {
        using var cred = new VaultCredentials(Password);
        return await vm.OpenAsync(loc, cred);
    }

    [Fact]
    public async Task Alteracao_feita_durante_o_envio_continua_pendente_e_vai_na_proxima_gravacao()
    {
        await SeedRemoteAsync();
        using (var vm = new VaultManager())
        {
            var v = await OpenAsync(vm, Loc);
            vm.AddEntry(v.Id, "Antes do envio", "u", "p");
            _remote.DuringNextUpload = () => vm.AddEntry(v.Id, "Durante o envio", "u", "p");
            await vm.SaveAsync(v.Id);
            Assert.True(v.HasUnsavedChanges); // não foi nos bytes enviados: não pode constar como gravada
            Assert.Equal(SaveOutcome.Synced, await vm.SaveAsync(v.Id));
            Assert.False(v.HasUnsavedChanges);
        }
        using var check = new VaultManager();
        await OpenAsync(check, Loc);
        Assert.Single(check.Search("Antes do envio"));
        Assert.Single(check.Search("Durante o envio"));
    }

    [Fact]
    public async Task Envio_que_falha_mantem_as_alteracoes_como_nao_gravadas()
    {
        await SeedRemoteAsync();
        using var vm = new VaultManager();
        var v = await OpenAsync(vm, Loc);
        vm.AddEntry(v.Id, "Nova", "u", "p");
        _remote.DuringNextUpload = () => throw new StorageUnavailableException("Caiu no meio do envio (teste).");
        await Assert.ThrowsAsync<StorageUnavailableException>(() => vm.SaveAsync(v.Id));
        Assert.True(v.HasUnsavedChanges);
    }

    [Fact]
    public async Task Abrir_com_conexao_guarda_a_copia_e_sem_conexao_abre_dela()
    {
        await SeedRemoteAsync();
        using (var vm = new VaultManager(_cache))
        {
            var v = await OpenAsync(vm, Loc);
            Assert.False(v.IsOffline);
            Assert.Null(v.StatusText);
        }
        Assert.True(_cache.SizeBytes() > 0);

        _remote.Online = false;
        using var vm2 = new VaultManager(_cache);
        var offline = await OpenAsync(vm2, Loc);
        Assert.True(offline.IsOffline);
        Assert.Equal("Offline · usando a cópia deste aparelho", offline.StatusText);
        Assert.Equal("senha-falsa", vm2.ReadField(vm2.Search("GitHub").Single()));
    }

    [Fact]
    public async Task Autorizacao_perdida_e_sinalizada_como_reconexao_e_some_ao_reconectar()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);

        // O Dropbox recusa a autorização (não é falta de internet).
        _remote.Online = false;
        _remote.OfflineError = new StorageAuthRequiredException("falso", "Conecte novamente.");
        using var vm = new VaultManager(_cache);
        var v = await OpenAsync(vm, Loc);
        Assert.True(v.IsOffline);
        Assert.True(v.NeedsReconnect);
        Assert.Equal("Conta desconectada · usando a cópia deste aparelho", v.StatusText);

        // Editar continua funcionando, guardado no aparelho, e a situação segue sendo "reconectar".
        vm.AddEntry(v.Id, "Nova", "u", "s", "https://x.com");
        Assert.Equal(SaveOutcome.SavedOffline, await vm.SaveAsync(v.Id));
        Assert.True(v.NeedsReconnect);
        Assert.Equal("Conta desconectada · alterações ainda não enviadas", v.StatusText);

        // Reconectou: envia e o aviso some.
        _remote.Online = true;
        _remote.OfflineError = null;
        await vm.SaveAsync(v.Id);
        Assert.False(v.NeedsReconnect);
        Assert.False(v.IsOffline);
        Assert.Null(v.StatusText);
    }

    [Fact]
    public async Task Erro_de_rede_do_Android_WebException_tambem_abre_a_copia_offline()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);

        _remote.Online = false;
        _remote.OfflineError = new System.Net.WebException("Connection failure", System.Net.WebExceptionStatus.ConnectFailure);
        using var vm = new VaultManager(_cache);
        var v = await OpenAsync(vm, Loc);
        Assert.True(v.IsOffline);
        Assert.False(v.NeedsReconnect);
        Assert.Equal("senha-falsa", vm.ReadField(vm.Search("GitHub").Single()));
    }

    [Fact]
    public async Task Falta_de_internet_nao_pede_reconexao()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);
        _remote.Online = false;
        using var vm = new VaultManager(_cache);
        var v = await OpenAsync(vm, Loc);
        Assert.True(v.IsOffline);
        Assert.False(v.NeedsReconnect);
    }

    [Fact]
    public async Task Sem_cache_ou_com_cache_desligado_ou_sem_copia_o_erro_continua()
    {
        await SeedRemoteAsync();
        _remote.Online = false;

        // Sem cache nenhum.
        using (var vm = new VaultManager())
            await Assert.ThrowsAsync<StorageUnavailableException>(() => OpenAsync(vm, Loc));

        // Cache ligado, mas nunca abriu com conexão neste aparelho: não há cópia.
        using (var vm = new VaultManager(_cache))
            await Assert.ThrowsAsync<StorageUnavailableException>(() => OpenAsync(vm, Loc));

        // Tem cópia, mas o cache foi desligado: não usa.
        _remote.Online = true;
        using (var vm = new VaultManager(_cache)) await OpenAsync(vm, Loc);
        _cache.Enabled = false;
        _remote.Online = false;
        using (var vm = new VaultManager(_cache))
            await Assert.ThrowsAsync<StorageUnavailableException>(() => OpenAsync(vm, Loc));
    }

    [Fact]
    public async Task Erros_que_nao_sao_de_conexao_nao_caem_para_a_copia()
    {
        await SeedRemoteAsync();
        using (var vm = new VaultManager(_cache)) await OpenAsync(vm, Loc);

        // Senha errada com a cópia: continua sendo erro de senha.
        _remote.Online = false;
        using var vm2 = new VaultManager(_cache);
        using var errada = new VaultCredentials("outra");
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => vm2.OpenAsync(Loc, errada));

        // Outras falhas (não são de conexão) não escondem o problema.
        _remote.OfflineError = new InvalidOperationException("bug");
        await Assert.ThrowsAsync<InvalidOperationException>(() => OpenAsync(vm2, Loc));
    }

    [Fact]
    public async Task Editar_offline_guarda_na_copia_e_sincroniza_quando_volta_a_conexao()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);

        _remote.Online = false;
        using var vm = new VaultManager(_cache);
        var v = await OpenAsync(vm, Loc);
        vm.AddEntry(v.Id, "Feita offline", "eu", "pw-offline", "https://offline.example");

        Assert.Equal(SaveOutcome.SavedOffline, await vm.SaveAsync(v.Id));
        Assert.True(v.HasPendingChanges);
        Assert.Equal("Offline · alterações ainda não enviadas", v.StatusText);
        Assert.True(_cache.HasPending());

        // Ainda sem conexão: tentar de novo continua guardando offline, sem perder nada.
        Assert.Equal(SaveOutcome.SavedOffline, await vm.SaveAsync(v.Id));

        _remote.Online = true;
        Assert.Equal(SaveOutcome.Synced, await vm.SaveAsync(v.Id));
        Assert.False(v.IsOffline);
        Assert.False(v.HasPendingChanges);
        Assert.Null(v.StatusText);
        Assert.False(_cache.HasPending());

        // O remoto agora tem a entrada feita offline.
        using var check = new VaultManager();
        await OpenAsync(check, Loc);
        Assert.Equal("pw-offline", check.ReadField(check.Search("offline").Single()));
    }

    [Fact]
    public async Task Fechar_o_app_offline_e_reabrir_com_conexao_mescla_com_o_que_mudou_no_remoto()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);

        // Offline: edita e fecha o app com a alteração pendente.
        _remote.Online = false;
        using (var vm1 = new VaultManager(_cache))
        {
            var v = await OpenAsync(vm1, Loc);
            vm1.AddEntry(v.Id, "Do celular offline", "eu", "pw-1");
            Assert.Equal(SaveOutcome.SavedOffline, await vm1.SaveAsync(v.Id));
        }

        // Enquanto isso, outro dispositivo grava no remoto.
        _remote.Online = true;
        using (var outro = new VaultManager())
        {
            var o = await OpenAsync(outro, Loc);
            outro.AddEntry(o.Id, "Do desktop", "eu", "pw-2");
            await outro.SaveAsync(o.Id);
        }

        // Reabre com conexão: a alteração pendente é mesclada e fica marcada para envio.
        using var vm2 = new VaultManager(_cache);
        var v2 = await OpenAsync(vm2, Loc);
        Assert.Equal(["Do celular offline", "Do desktop", "GitHub"], vm2.Search("").Select(e => e.Title).Order());
        Assert.True(v2.HasPendingChanges);
        Assert.True(v2.HasUnsavedChanges);

        Assert.Equal(SaveOutcome.Synced, await vm2.SaveAsync(v2.Id));
        Assert.False(v2.HasPendingChanges);

        using var check = new VaultManager();
        await OpenAsync(check, Loc);
        Assert.Equal(3, check.Search("").Count);
    }

    [Fact]
    public async Task Reabrir_offline_com_alteracoes_pendentes_mantem_as_alteracoes()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);
        _remote.Online = false;
        using (var vm1 = new VaultManager(_cache))
        {
            var v = await OpenAsync(vm1, Loc);
            vm1.AddEntry(v.Id, "Pendente", "eu", "pw");
            await vm1.SaveAsync(v.Id);
        }

        using var vm2 = new VaultManager(_cache);
        var v2 = await OpenAsync(vm2, Loc); // continua sem conexão
        Assert.True(v2.IsOffline);
        Assert.True(v2.HasPendingChanges);
        Assert.Single(vm2.Search("Pendente"));

        _remote.Online = true;
        Assert.Equal(SaveOutcome.Synced, await vm2.SaveAsync(v2.Id));
    }

    [Fact]
    public async Task Gravar_com_conexao_atualiza_a_copia_e_arquivo_local_nunca_usa_cache()
    {
        await SeedRemoteAsync();
        using var vm = new VaultManager(_cache);
        var v = await OpenAsync(vm, Loc);
        vm.AddEntry(v.Id, "Nova", "eu", "pw");
        Assert.Equal(SaveOutcome.Synced, await vm.SaveAsync(v.Id));
        Assert.Equal(SaveOutcome.NothingToDo, await vm.SaveAsync(v.Id));

        // A cópia acompanha: sem conexão, abre já com a "Nova".
        _remote.Online = false;
        using var vm2 = new VaultManager(_cache);
        await OpenAsync(vm2, Loc);
        Assert.Single(vm2.Search("Nova"));

        // Provedor local ("local") não passa pelo cache.
        var local = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "local.kdbx"));
        using var vm3 = new VaultManager(_cache);
        using var cred = new VaultCredentials(Password);
        var lv = await vm3.CreateAsync(local, cred, "Local");
        await vm3.SaveAsync(lv.Id);
        Assert.Equal(1, Directory.EnumerateFiles(Path.Combine(_dir, "cache"), "*.kdbx").Count());
    }

    [Fact]
    public async Task Cache_nao_guarda_o_caminho_nem_a_senha_e_pode_ser_apagado()
    {
        await SeedRemoteAsync();
        using (var vm = new VaultManager(_cache)) await OpenAsync(vm, Loc);

        var files = Directory.EnumerateFiles(Path.Combine(_dir, "cache")).ToList();
        Assert.All(files, f =>
        {
            Assert.DoesNotContain("remoto", Path.GetFileName(f)); // o nome é um hash
            Assert.DoesNotContain(Password, File.ReadAllText(f, System.Text.Encoding.Latin1));
            Assert.DoesNotContain("remoto.kdbx", File.ReadAllText(f, System.Text.Encoding.Latin1));
        });

        await _cache.DeleteAsync("remoto-falso", Loc.Path);
        Assert.Equal(0, _cache.SizeBytes());

        using (var vm = new VaultManager(_cache)) await OpenAsync(vm, Loc);
        Assert.True(_cache.SizeBytes() > 0);
        _cache.Clear();
        Assert.Equal(0, _cache.SizeBytes());
    }

    [Fact]
    public async Task Esquecer_a_copia_preserva_alteracoes_pendentes_quando_pedido()
    {
        await SeedRemoteAsync();
        using (var vm0 = new VaultManager(_cache)) await OpenAsync(vm0, Loc);
        _remote.Online = false;
        using (var vm1 = new VaultManager(_cache))
        {
            var v = await OpenAsync(vm1, Loc);
            vm1.AddEntry(v.Id, "Pendente", "eu", "pw");
            await vm1.SaveAsync(v.Id);
        }

        await _cache.DeleteAsync("remoto-falso", Loc.Path, keepPending: true);
        Assert.True(_cache.SizeBytes() > 0); // pendente: não apagou
        await _cache.DeleteAsync("remoto-falso", Loc.Path);
        Assert.Equal(0, _cache.SizeBytes());
    }
}
