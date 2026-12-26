using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Vault.Storage;
using Vault.Storage.Dropbox;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

public sealed class DropboxStorageProviderTests
{
    private readonly FakeDropboxServer _server = new();
    private readonly InMemorySecretStore _secrets = new();
    private readonly FakeTimeProvider _time = new();

    private async Task<DropboxStorageProvider> ConnectedProviderAsync()
    {
        var http = DropboxHttp.CreateClient(_server);
        var auth = new DropboxAuth(new DropboxOptions("app-key-teste", DropboxOptions.DefaultLoopbackRedirect),
            http, _secrets, _time);
        var req = auth.BeginAuthorization();
        await auth.CompleteFromCallbackAsync(req,
            new Uri($"{DropboxOptions.DefaultLoopbackRedirect}?code=codigo-falso&state={req.State}"));
        return new DropboxStorageProvider(auth, http);
    }

    [Fact]
    public void Redirect_do_Android_vai_exatamente_como_cadastrado_sem_barra_final()
    {
        // Uri.ToString() acrescentaria "/" (db-chave://oauth2redirect/) e o Dropbox exige correspondência exata.
        var auth = new DropboxAuth(new DropboxOptions("app-key-teste", new Uri("db-appkeyteste://oauth2redirect")),
            DropboxHttp.CreateClient(_server), _secrets);
        var q = auth.BeginAuthorization().AuthorizeUri.Query;
        Assert.Contains("redirect_uri=db-appkeyteste%3A%2F%2Foauth2redirect&", q + "&");
    }

    [Fact]
    public void Url_de_autorizacao_usa_PKCE_S256_e_token_offline()
    {
        var auth = new DropboxAuth(new DropboxOptions("app-key-teste", DropboxOptions.DefaultLoopbackRedirect),
            DropboxHttp.CreateClient(_server), _secrets);
        var req = auth.BeginAuthorization();
        var q = req.AuthorizeUri.Query;

        Assert.Contains("code_challenge_method=S256", q);
        Assert.Contains("token_access_type=offline", q);
        Assert.Contains("client_id=app-key-teste", q);
        Assert.DoesNotContain(req.CodeVerifier, q); // só o desafio vai na URL
        Assert.InRange(req.CodeVerifier.Length, 43, 128);
    }

    [Fact]
    public async Task Callback_com_state_diferente_e_recusado()
    {
        var auth = new DropboxAuth(new DropboxOptions("k", DropboxOptions.DefaultLoopbackRedirect),
            DropboxHttp.CreateClient(_server), _secrets);
        var req = auth.BeginAuthorization();
        await Assert.ThrowsAsync<StorageAuthRequiredException>(() =>
            auth.CompleteFromCallbackAsync(req, new Uri("http://localhost:53682/dropbox-callback?code=x&state=outro")));
        Assert.False(await auth.IsConnectedAsync());
    }

    [Fact]
    public async Task Conectar_guarda_so_o_refresh_token_e_sobrevive_a_reinicio()
    {
        await ConnectedProviderAsync();
        Assert.Equal(FakeDropboxServer.RefreshToken, await _secrets.GetAsync("dropbox/refresh-token"));

        // "Reinício do app": novo DropboxAuth, mesmo cofre de segredos.
        var auth2 = new DropboxAuth(new DropboxOptions("app-key-teste", null), DropboxHttp.CreateClient(_server), _secrets);
        Assert.True(await auth2.IsConnectedAsync());
        Assert.StartsWith("access-", await auth2.GetAccessTokenAsync());
    }

    [Fact]
    public async Task Download_upload_condicional_e_conflito()
    {
        var dbx = await ConnectedProviderAsync();
        var rev1 = _server.Put("/cofre.kdbx", [1, 2, 3]);

        var file = await dbx.DownloadAsync("cofre.kdbx");
        Assert.Equal([1, 2, 3], file.Content);
        Assert.Equal(rev1, file.Version.Value);

        var rev2 = await dbx.UploadAsync("/cofre.kdbx", new byte[] { 4, 5 }, file.Version);
        Assert.NotEqual(rev1, rev2.Value);
        Assert.Equal(rev2, await dbx.GetVersionAsync("/cofre.kdbx"));

        // Gravar de novo com a versão antiga = conflito.
        var ex = await Assert.ThrowsAsync<StorageConflictException>(
            () => dbx.UploadAsync("/cofre.kdbx", new byte[] { 9 }, file.Version));
        Assert.Equal(rev2, ex.Actual);

        // Criar arquivo que já existe = conflito; arquivo novo funciona.
        await Assert.ThrowsAsync<StorageConflictException>(() => dbx.UploadAsync("/cofre.kdbx", new byte[] { 9 }, null));
        await dbx.UploadAsync("/novo.kdbx", new byte[] { 7 }, null);
        Assert.Null(await dbx.GetVersionAsync("/nao-existe.kdbx"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => dbx.DownloadAsync("/nao-existe.kdbx"));
    }

    [Fact]
    public async Task Access_token_expirado_e_renovado_automaticamente()
    {
        var dbx = await ConnectedProviderAsync();
        _server.Put("/cofre.kdbx", [1]);
        var before = _server.TokenRequests;

        _server.ExpireAccessToken();
        var file = await dbx.DownloadAsync("/cofre.kdbx");

        Assert.Equal([1], file.Content);
        Assert.Equal(before + 1, _server.TokenRequests);
    }

    [Fact]
    public async Task Refresh_token_revogado_pede_nova_conexao_e_apaga_o_salvo()
    {
        await _secrets.SetAsync("dropbox/refresh-token", "revogado");
        var http = DropboxHttp.CreateClient(_server);
        var dbx = new DropboxStorageProvider(new DropboxAuth(new DropboxOptions("k", null), http, _secrets), http);

        await Assert.ThrowsAsync<StorageAuthRequiredException>(() => dbx.DownloadAsync("/cofre.kdbx"));
        Assert.Null(await _secrets.GetAsync("dropbox/refresh-token"));
    }

    [Fact]
    public async Task Lista_pastas_e_arquivos()
    {
        var dbx = await ConnectedProviderAsync();
        _server.Put("/pessoal.kdbx", [1]);
        _server.Put("/notas.txt", [1]);
        _server.Put("/Senhas/Família/compartilhado.kdbx", [1]);

        var root = await dbx.ListAsync("/");
        Assert.Equal(["Senhas/", "notas.txt", "pessoal.kdbx"], root.Select(f => f.IsFolder ? f.Name + "/" : f.Name).Order(StringComparer.Ordinal));

        var deep = await dbx.ListAsync("/Senhas/Família");
        var file = Assert.Single(deep);
        Assert.Equal("/Senhas/Família/compartilhado.kdbx", file.Path);
        Assert.False(file.IsFolder);
    }

    [Fact]
    public async Task Cabecalho_de_argumentos_e_ASCII_mesmo_com_acentos()
    {
        var dbx = await ConnectedProviderAsync();
        _server.Put("/Família/cofre ção.kdbx", [1]);

        var file = await dbx.DownloadAsync("/Família/cofre ção.kdbx");
        Assert.Equal([1], file.Content);
        var header = _server.ApiArgHeaders.Last();
        Assert.All(header, c => Assert.True(c < 0x7F, $"caractere 0x{(int)c:x} no cabeçalho"));
        Assert.Contains("\\u00ed", header);

        // 0x7F também precisa ser escapado (o hex pode vir em maiúsculas; JSON aceita os dois).
        Assert.Equal("{\"a\":\"\\u007f\"}", DropboxStorageProvider.HeaderSafeJson(new JsonObject { ["a"] = "\u007f" }),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Content_hash_bate_com_o_exemplo_da_documentacao_para_arquivo_vazio()
    {
        // SHA-256 de zero blocos concatenados = SHA-256 da string vazia.
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            DropboxContentHash.Compute([]));
    }

    [Fact]
    public async Task VaultManager_sincroniza_dois_dispositivos_via_Dropbox()
    {
        var dbx = await ConnectedProviderAsync();
        var loc = new VaultLocation(dbx, "/compartilhado.kdbx");

        using (var setup = new VaultManager())
        using (var c = new VaultCredentials("senha-teste"))
        {
            var v = await setup.CreateAsync(loc, c, "Compartilhado");
            setup.AddEntry(v.Id, "Original", "u", "p");
            await setup.SaveAsync(v.Id);
        }

        using var celular = new VaultManager();
        using var desktop = new VaultManager();
        using var cred = new VaultCredentials("senha-teste");
        var vc = await celular.OpenAsync(loc, cred);
        var vd = await desktop.OpenAsync(loc, cred);

        celular.AddEntry(vc.Id, "Do celular", "u1", "p1");
        desktop.AddEntry(vd.Id, "Do desktop", "u2", "p2");
        await celular.SaveAsync(vc.Id);
        await desktop.SaveAsync(vd.Id); // rev mudou: Dropbox recusa, VaultManager baixa, mescla e regrava

        using var check = new VaultManager();
        await check.OpenAsync(loc, cred);
        Assert.Equal(["Do celular", "Do desktop", "Original"], check.Search("").Select(e => e.Title).Order());
    }

    [Fact]
    public async Task Banco_aberto_sem_alteracoes_recebe_o_que_o_outro_dispositivo_gravou_sem_reenviar()
    {
        var dbx = await ConnectedProviderAsync();
        var loc = new VaultLocation(dbx, "/puxar.kdbx");
        using var cred = new VaultCredentials("senha-teste");

        using (var setup = new VaultManager())
        {
            var v = await setup.CreateAsync(loc, cred, "Puxar");
            setup.AddEntry(v.Id, "Original", "u", "p");
            await setup.SaveAsync(v.Id);
        }

        using var celular = new VaultManager();
        using var desktop = new VaultManager();
        var vc = await celular.OpenAsync(loc, cred);
        var vd = await desktop.OpenAsync(loc, cred); // desktop já aberto, sem alterações

        celular.AddEntry(vc.Id, "Cadastrada no celular", "u1", "p1");
        await celular.SaveAsync(vc.Id);
        var versaoDoCelular = (await dbx.DownloadAsync("/puxar.kdbx")).Version;

        Assert.Equal(SaveOutcome.Received, await desktop.SaveAsync(vd.Id)); // "Sincronizar" / voltar ao foco
        Assert.Equal(["Cadastrada no celular", "Original"], desktop.Search("").Select(e => e.Title).Order());
        Assert.False(vd.HasUnsavedChanges);
        // Só baixou: nada foi reenviado (a versão no Dropbox continua a que o celular gravou).
        Assert.Equal(versaoDoCelular, (await dbx.DownloadAsync("/puxar.kdbx")).Version);
        Assert.Equal(versaoDoCelular, vd.KnownRemoteVersion);
    }
}
