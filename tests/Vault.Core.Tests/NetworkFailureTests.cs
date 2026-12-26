using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Time.Testing;
using Vault.Storage;
using Vault.Storage.Dropbox;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

/// <summary>
/// Sem internet no Android o HttpClient lança WebException("Connection failure") (ou exceções Java), não só
/// HttpRequestException. Tudo isso tem de virar "sem conexão" para o app cair na cópia offline.
/// </summary>
public sealed class NetworkFailureTests
{
    private sealed class SwitchableHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public Exception? Failure { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Failure is { } f ? Task.FromException<HttpResponseMessage>(f) : base.SendAsync(request, ct);
    }

    private readonly FakeDropboxServer _server = new();
    private readonly FakeTimeProvider _time = new();

    private async Task<(DropboxStorageProvider Provider, SwitchableHandler Net)> ConnectedAsync()
    {
        var net = new SwitchableHandler(_server);
        var http = DropboxHttp.CreateClient(net);
        var auth = new DropboxAuth(new DropboxOptions("app-key-teste", DropboxOptions.DefaultLoopbackRedirect),
            http, new InMemorySecretStore(), _time);
        var req = auth.BeginAuthorization();
        await auth.CompleteFromCallbackAsync(req,
            new Uri($"{DropboxOptions.DefaultLoopbackRedirect}?code=codigo-falso&state={req.State}"));
        return (new DropboxStorageProvider(auth, http), net);
    }

    public static TheoryData<string> Falhas => ["web", "interna", "socket"];

    private static Exception Make(string tipo) => tipo switch
    {
        "web" => new WebException("Connection failure", WebExceptionStatus.ConnectFailure),
        "interna" => new InvalidOperationException("envolvida", new WebException("Connection failure")),
        _ => new SocketException((int)SocketError.HostUnreachable),
    };

    [Theory]
    [MemberData(nameof(Falhas))]
    public async Task Download_sem_internet_vira_StorageUnavailable(string tipo)
    {
        _server.Put("/b.kdbx", [1, 2, 3]);
        var (dropbox, net) = await ConnectedAsync();
        net.Failure = Make(tipo);
        await Assert.ThrowsAsync<StorageUnavailableException>(() => dropbox.DownloadAsync("/b.kdbx"));
    }

    [Theory]
    [MemberData(nameof(Falhas))]
    public async Task Renovar_o_token_sem_internet_vira_StorageUnavailable_e_nao_pede_reconexao(string tipo)
    {
        _server.Put("/b.kdbx", [1, 2, 3]);
        var (dropbox, net) = await ConnectedAsync();
        _time.Advance(TimeSpan.FromHours(5)); // o token de acesso venceu: precisa renovar (POST de token)
        net.Failure = Make(tipo);
        await Assert.ThrowsAsync<StorageUnavailableException>(() => dropbox.DownloadAsync("/b.kdbx"));

        // Voltou a internet: o refresh token continua valendo, nada de "conecte novamente".
        net.Failure = null;
        Assert.Equal([1, 2, 3], (await dropbox.DownloadAsync("/b.kdbx")).Content);
    }

    [Fact]
    public void Cancelamento_do_usuario_nao_e_falha_de_rede()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.False(NetworkErrors.IsNetworkFailure(new TaskCanceledException(), cts.Token));
        Assert.True(NetworkErrors.IsNetworkFailure(new TaskCanceledException(), CancellationToken.None)); // timeout
        Assert.False(NetworkErrors.IsNetworkFailure(new InvalidOperationException("bug")));
    }
}
