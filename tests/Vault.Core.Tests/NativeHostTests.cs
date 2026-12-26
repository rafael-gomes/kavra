using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vault.Core.Browser;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

/// <summary>Extensão (stdin/stdout do host) → host nativo → socket real → app, de ponta a ponta.</summary>
public sealed class NativeHostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kb-").FullName;
    private string SocketPath => Path.Combine(_dir, "b.sock");
    private readonly VaultManager _vaults = new();
    private readonly PairedClients _paired = new(new InMemorySecretStore());
    private BrowserListener? _listener;

    public void Dispose()
    {
        _listener?.Dispose();
        _vaults.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class Approver : IPairingApprover
    {
        public Task<bool> ApproveAsync(string clientName, string code, CancellationToken ct) => Task.FromResult(true);
    }

    private BrowserListener StartApp() =>
        _listener = BrowserListener.TryStart(SocketPath, new BrowserServer(_vaults, _paired, new Approver()))!;

    private sealed class Extension
    {
        private readonly Pipe _toHost = new(), _fromHost = new();
        private readonly Task _host;
        private int _n;
        public List<JsonObject> Events { get; } = [];

        public Extension(string socketPath)
        {
            var bridge = new NativeHostBridge(_toHost.Reader.AsStream(), _fromHost.Writer.AsStream(),
                ct => BrowserListener.ConnectAsync(socketPath, ct));
            _host = Task.Run(() => bridge.RunAsync());
        }

        public async Task<JsonObject> CallAsync(JsonObject msg)
        {
            msg["reqId"] = ++_n;
            var data = JsonSerializer.SerializeToUtf8Bytes(msg);
            var header = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)data.Length);
            var w = _toHost.Writer.AsStream();
            await w.WriteAsync(header);
            await w.WriteAsync(data);
            await w.FlushAsync();

            var r = _fromHost.Reader.AsStream();
            while (true)
            {
                var h = new byte[4];
                await r.ReadExactlyAsync(h);
                var body = new byte[BinaryPrimitives.ReadUInt32LittleEndian(h)];
                await r.ReadExactlyAsync(body);
                var reply = (JsonObject)JsonNode.Parse(body)!;
                if (reply["event"] is not null) { Events.Add(reply); continue; } // mensagens sem pedido (ex.: código de pareamento)
                Assert.Equal(_n, reply["reqId"]!.GetValue<int>());
                return reply;
            }
        }

        public async Task CloseAsync()
        {
            await _toHost.Writer.CompleteAsync();
            await _host.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static JsonObject Req(string action, params (string K, string V)[] f)
    {
        var o = new JsonObject { ["action"] = action };
        foreach (var (k, v) in f) o[k] = v;
        return o;
    }

    private async Task OpenTestVaultAsync()
    {
        var loc = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));
        using var cred = new VaultCredentials("senha-de-teste");
        var v = await _vaults.CreateAsync(loc, cred, "Teste");
        _vaults.AddEntry(v.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
    }

    [Fact]
    public async Task App_fechado_vira_erro_app_closed()
    {
        var ext = new Extension(SocketPath); // ninguém escutando
        var r = await ext.CallAsync(Req("status"));
        Assert.Equal(NativeHostBridge.ErrAppClosed, r["error"]!.GetValue<string>());
        await ext.CloseAsync();
    }

    [Fact]
    public async Task Parear_autenticar_e_buscar_credenciais_de_ponta_a_ponta()
    {
        StartApp();
        await OpenTestVaultAsync();
        var ext = new Extension(SocketPath);

        var pair = await ext.CallAsync(Req("pair", ("name", "Chrome")));
        Assert.True(pair["ok"]!.GetValue<bool>());
        var ev = Assert.Single(ext.Events);
        Assert.Equal("pairing-code", ev["event"]!.GetValue<string>());
        Assert.Equal(6, ev["code"]!.GetValue<string>().Length);

        var auth = await ext.CallAsync(Req("auth", ("clientId", pair["clientId"]!.GetValue<string>()),
            ("key", pair["key"]!.GetValue<string>())));
        Assert.True(auth["ok"]!.GetValue<bool>());

        var logins = await ext.CallAsync(Req("get-logins", ("url", "https://github.com/login")));
        var id = logins["logins"]![0]!["id"]!.GetValue<string>();
        var cred = await ext.CallAsync(Req("get-credentials", ("id", id), ("url", "https://github.com/login")));
        Assert.Equal("gh-senha-falsa", cred["password"]!.GetValue<string>());
        await ext.CloseAsync();
    }

    [Fact]
    public async Task Chave_errada_nao_autentica()
    {
        StartApp();
        var ext = new Extension(SocketPath);
        var pair = await ext.CallAsync(Req("pair", ("name", "Chrome")));
        var bad = await ext.CallAsync(Req("auth", ("clientId", pair["clientId"]!.GetValue<string>()),
            ("key", Convert.ToBase64String(new byte[32]))));
        Assert.Equal(BrowserProtocol.ErrDenied, bad["error"]!.GetValue<string>());
        var r = await ext.CallAsync(Req("get-logins", ("url", "https://github.com")));
        Assert.Equal(BrowserProtocol.ErrNotAuthenticated, r["error"]!.GetValue<string>());
        await ext.CloseAsync();
    }

    [Fact]
    public async Task App_reaberto_o_host_reconecta_e_reautentica_sozinho()
    {
        StartApp();
        await OpenTestVaultAsync();
        var ext = new Extension(SocketPath);
        var pair = await ext.CallAsync(Req("pair", ("name", "Chrome")));
        await ext.CallAsync(Req("auth", ("clientId", pair["clientId"]!.GetValue<string>()), ("key", pair["key"]!.GetValue<string>())));

        _listener!.Dispose(); // app fecha...
        var closed = await ext.CallAsync(Req("status"));
        Assert.Equal(NativeHostBridge.ErrAppClosed, closed["error"]!.GetValue<string>());

        StartApp(); // ...e abre de novo
        var back = await ext.CallAsync(Req("get-logins", ("url", "https://github.com")));
        Assert.Single(back["logins"]!.AsArray());
        await ext.CloseAsync();
    }

    [Fact]
    public async Task Segundo_listener_no_mesmo_socket_nao_rouba_e_socket_velho_e_limpo()
    {
        StartApp();
        Assert.Null(BrowserListener.TryStart(SocketPath, new BrowserServer(_vaults, _paired, new Approver())));
        _listener!.Dispose();
        await File.WriteAllTextAsync(SocketPath, "resto de um app que caiu");
        Assert.NotNull(StartApp());
    }
}
