using System.Net;
using System.Net.Sockets;
using Vault.Storage.Dropbox;

namespace Vault.Core.Tests;

public sealed class LoopbackCallbackListenerTests
{
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task Recebe_o_redirect_real_e_ignora_outras_requisicoes()
    {
        var redirect = new Uri($"http://localhost:{FreePort()}/dropbox-callback");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var wait = LoopbackCallbackListener.WaitForCallbackAsync(redirect, cts.Token);

        using var http = new HttpClient();
        var favicon = await http.GetAsync(new Uri(redirect, "/favicon.ico"), cts.Token);
        Assert.Equal(HttpStatusCode.NotFound, favicon.StatusCode);

        var page = await http.GetStringAsync($"{redirect}?code=abc&state=xyz", cts.Token);
        Assert.Contains("Pode fechar esta aba", page);

        var received = await wait;
        Assert.Equal("?code=abc&state=xyz", received.Query);
    }

    [Fact]
    public async Task Cancelar_interrompe_a_espera()
    {
        var redirect = new Uri($"http://localhost:{FreePort()}/dropbox-callback");
        using var cts = new CancellationTokenSource();
        var wait = LoopbackCallbackListener.WaitForCallbackAsync(redirect, cts.Token);
        cts.CancelAfter(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }
}
