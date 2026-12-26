using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vault.Core.Browser;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

/// <summary>Protocolo da extensão do navegador: canal cifrado, pareamento, autenticação e consultas.</summary>
public sealed class BrowserTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-browser-").FullName;
    private readonly VaultManager _vaults = new();
    private readonly PairedClients _paired = new(new InMemorySecretStore());
    private readonly FakeApprover _approver = new();
    private readonly List<IDisposable> _open = [];
    private readonly FakeSink _sink = new();

    private sealed class FakeSink : IBrowserSaveSink
    {
        public bool Accept = true;
        public (string Url, string Title, string User, string Password)? Last;
        public Task<bool> OfferAsync(string url, string title, string userName, string password, CancellationToken ct)
        {
            Last = (url, title, userName, password);
            return Task.FromResult(Accept);
        }
    }

    public void Dispose()
    {
        foreach (var d in _open) d.Dispose();
        _vaults.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakeApprover : IPairingApprover
    {
        public bool Answer = true;
        public string? LastName, LastCode;
        public Task<bool> ApproveAsync(string clientName, string code, CancellationToken ct)
        {
            (LastName, LastCode) = (clientName, code);
            return Task.FromResult(Answer);
        }
    }

    private sealed class Duplex(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => write.Flush();
        public override Task FlushAsync(CancellationToken ct) => write.FlushAsync(ct);
        public override int Read(byte[] b, int o, int c) => read.Read(b, o, c);
        public override ValueTask<int> ReadAsync(Memory<byte> m, CancellationToken ct = default) => read.ReadAsync(m, ct);
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => write.Write(b, o, c);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> m, CancellationToken ct = default) => write.WriteAsync(m, ct);
        protected override void Dispose(bool disposing)
        {
            if (disposing) { read.Dispose(); write.Dispose(); }
            base.Dispose(disposing);
        }
    }

    private static (Stream Client, Stream Server) Pipe()
    {
        var a = new Pipe();
        var b = new Pipe();
        return (new Duplex(b.Reader.AsStream(), a.Writer.AsStream()), new Duplex(a.Reader.AsStream(), b.Writer.AsStream()));
    }

    private sealed class Client(SecureChannel channel, Task server) : IDisposable
    {
        public SecureChannel Channel => channel;
        public async Task<JsonObject> CallAsync(JsonObject req)
        {
            await channel.SendAsync(JsonSerializer.SerializeToUtf8Bytes(req));
            return (JsonObject)JsonNode.Parse((await channel.ReceiveAsync())!)!;
        }
        public Task Server => server;
        public void Dispose() => channel.Dispose();
    }

    private async Task<Client> ConnectAsync()
    {
        var (c, s) = Pipe();
        var server = new BrowserServer(_vaults, _paired, _approver, new FakeTime(), _sink);
        var task = Task.Run(() => server.ServeAsync(s));
        var channel = await SecureChannel.ConnectAsync(c);
        var client = new Client(channel, task);
        _open.Add(client);
        return client;
    }

    private sealed class FakeTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 0, 0, 29, TimeSpan.Zero);
    }

    private async Task OpenTestVaultAsync()
    {
        var loc = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));
        using var cred = new VaultCredentials("senha-de-teste");
        var v = await _vaults.CreateAsync(loc, cred, "Teste");
        _vaults.AddEntry(v.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
        _vaults.AddEntry(v.Id, "Outro", "outro", "outra-senha-falsa", "https://outro.example");
    }

    private static JsonObject Req(string action, params (string K, string V)[] f)
    {
        var o = new JsonObject { ["action"] = action };
        foreach (var (k, v) in f) o[k] = v;
        return o;
    }

    private async Task<(string Id, byte[] Key)> PairAsync(Client c)
    {
        var r = await c.CallAsync(Req("pair", ("name", "Chrome")));
        Assert.True(r["ok"]!.GetValue<bool>());
        return (r["clientId"]!.GetValue<string>(), Convert.FromBase64String(r["key"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Canal_cifra_nos_dois_sentidos_e_o_texto_nao_aparece_no_fio()
    {
        var (c, s) = Pipe();
        var wire = new MemoryStream();
        var tap = new Tap(c, wire);
        var serverTask = SecureChannel.AcceptAsync(s);
        using var client = await SecureChannel.ConnectAsync(tap);
        using var server = await serverTask;

        await client.SendAsync("senha-super-secreta"u8.ToArray());
        Assert.Equal("senha-super-secreta"u8.ToArray(), await server.ReceiveAsync());
        await server.SendAsync("resposta"u8.ToArray());
        Assert.Equal("resposta"u8.ToArray(), await client.ReceiveAsync());
        Assert.DoesNotContain("senha-super-secreta", System.Text.Encoding.Latin1.GetString(wire.ToArray()));
    }

    private sealed class Tap(Stream inner, MemoryStream sink) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override int Read(byte[] b, int o, int c) => inner.Read(b, o, c);
        public override ValueTask<int> ReadAsync(Memory<byte> m, CancellationToken ct = default) => inner.ReadAsync(m, ct);
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) { sink.Write(b, o, c); inner.Write(b, o, c); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> m, CancellationToken ct = default)
        {
            sink.Write(m.Span);
            return inner.WriteAsync(m, ct);
        }
    }

    [Fact]
    public async Task Sem_autenticar_nada_e_respondido()
    {
        await OpenTestVaultAsync();
        using var c = await ConnectAsync();
        var r = await c.CallAsync(Req("get-logins", ("url", "https://github.com")));
        Assert.Equal(BrowserProtocol.ErrNotAuthenticated, r["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pareamento_mostra_nome_e_codigo_e_a_recusa_nao_entrega_chave()
    {
        using var c = await ConnectAsync();
        _approver.Answer = false;
        var r = await c.CallAsync(Req("pair", ("name", "Firefox")));
        Assert.Equal(BrowserProtocol.ErrDenied, r["error"]!.GetValue<string>());
        Assert.Null(r["key"]);
        Assert.Equal("Firefox", _approver.LastName);
        Assert.Equal(BrowserServer.PairingCode(c.Channel.Transcript), _approver.LastCode);
        Assert.Empty(await _paired.ListAsync());
    }

    [Fact]
    public async Task Pareada_depois_autentica_em_nova_conexao_com_a_prova()
    {
        await OpenTestVaultAsync();
        string id; byte[] key;
        using (var first = await ConnectAsync()) (id, key) = await PairAsync(first);

        using var c = await ConnectAsync();
        var ok = await c.CallAsync(Req("auth", ("clientId", id),
            ("proof", Convert.ToBase64String(BrowserProtocol.Proof(key, c.Channel.Transcript)))));
        Assert.True(ok["ok"]!.GetValue<bool>());
        var logins = await c.CallAsync(Req("get-logins", ("url", "https://github.com/login")));
        var list = logins["logins"]!.AsArray();
        Assert.Single(list);
        Assert.Equal("rafael-teste", list[0]!["userName"]!.GetValue<string>());
        Assert.Null(list[0]!["password"]); // a lista nunca leva a senha
    }

    [Fact]
    public async Task Prova_de_outra_conexao_ou_chave_errada_e_recusada()
    {
        string id; byte[] key;
        using (var first = await ConnectAsync()) (id, key) = await PairAsync(first);

        using var a = await ConnectAsync();
        using var b = await ConnectAsync();
        // Prova válida, mas calculada sobre o handshake de OUTRA conexão (relé): não vale.
        var relay = await a.CallAsync(Req("auth", ("clientId", id),
            ("proof", Convert.ToBase64String(BrowserProtocol.Proof(key, b.Channel.Transcript)))));
        Assert.Equal(BrowserProtocol.ErrDenied, relay["error"]!.GetValue<string>());

        var wrong = await b.CallAsync(Req("auth", ("clientId", id),
            ("proof", Convert.ToBase64String(BrowserProtocol.Proof(RandomNumberGenerator.GetBytes(32), b.Channel.Transcript)))));
        Assert.Equal(BrowserProtocol.ErrDenied, wrong["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Credenciais_so_de_entrada_associada_a_url_pedida()
    {
        await OpenTestVaultAsync();
        using var c = await ConnectAsync();
        await PairAsync(c);

        var logins = (await c.CallAsync(Req("get-logins", ("url", "https://github.com"))))["logins"]!.AsArray();
        var id = logins[0]!["id"]!.GetValue<string>();

        var good = await c.CallAsync(Req("get-credentials", ("id", id), ("url", "https://github.com")));
        Assert.Equal("gh-senha-falsa", good["password"]!.GetValue<string>());
        Assert.Equal("rafael-teste", good["userName"]!.GetValue<string>());

        // Mesma entrada, mas pedida por uma página de outro site (phishing): recusada.
        var evil = await c.CallAsync(Req("get-credentials", ("id", id), ("url", "https://github.com.evil.example")));
        Assert.Equal(BrowserProtocol.ErrNotFound, evil["error"]!.GetValue<string>());
        Assert.Null(evil["password"]);
    }

    [Fact]
    public async Task Sem_banco_aberto_responde_bloqueado()
    {
        using var c = await ConnectAsync();
        await PairAsync(c);
        Assert.True((await c.CallAsync(Req("status")))["locked"]!.GetValue<bool>());
        var r = await c.CallAsync(Req("get-logins", ("url", "https://github.com")));
        Assert.Equal(BrowserProtocol.ErrLocked, r["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Salvar_login_entrega_ao_app_so_a_origem_e_nada_e_gravado()
    {
        await OpenTestVaultAsync();
        using var c = await ConnectAsync();
        await PairAsync(c);
        var before = _vaults.Search("").Count;

        var r = await c.CallAsync(new JsonObject
        {
            ["action"] = "save-login", ["url"] = "https://novo.example/entrar?x=1#y",
            ["userName"] = "rafael", ["password"] = "senha-falsa-nova",
        });
        Assert.True(r["ok"]!.GetValue<bool>());
        Assert.Equal(("https://novo.example", "novo.example", "rafael", "senha-falsa-nova"), _sink.Last);
        Assert.Equal(before, _vaults.Search("").Count);

        _sink.Accept = false;
        var busy = await c.CallAsync(new JsonObject { ["action"] = "save-login", ["url"] = "https://a.example", ["userName"] = "", ["password"] = "x" });
        Assert.Equal(BrowserProtocol.ErrBusy, busy["error"]!.GetValue<string>());

        foreach (var url in new[] { "javascript:alert(1)", "ftp://a.example", "nao-e-url" })
        {
            var bad = await c.CallAsync(new JsonObject { ["action"] = "save-login", ["url"] = url, ["userName"] = "", ["password"] = "x" });
            Assert.Equal(BrowserProtocol.ErrBadRequest, bad["error"]!.GetValue<string>());
        }
        var empty = await c.CallAsync(new JsonObject { ["action"] = "save-login", ["url"] = "https://a.example", ["userName"] = "", ["password"] = "" });
        Assert.Equal(BrowserProtocol.ErrBadRequest, empty["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Salvar_login_sem_autenticar_ou_com_banco_fechado_e_recusado()
    {
        using var c = await ConnectAsync();
        var a = await c.CallAsync(new JsonObject { ["action"] = "save-login", ["url"] = "https://a.example", ["password"] = "x" });
        Assert.Equal(BrowserProtocol.ErrNotAuthenticated, a["error"]!.GetValue<string>());
        await PairAsync(c);
        var b = await c.CallAsync(new JsonObject { ["action"] = "save-login", ["url"] = "https://a.example", ["password"] = "x" });
        Assert.Equal(BrowserProtocol.ErrLocked, b["error"]!.GetValue<string>());
        Assert.Null(_sink.Last);
    }

    [Fact]
    public async Task Totp_e_pedido_inexistente()
    {
        await OpenTestVaultAsync();
        using var c = await ConnectAsync();
        await PairAsync(c);
        var id = (await c.CallAsync(Req("get-logins", ("url", "https://github.com"))))["logins"]![0]!["id"]!.GetValue<string>();
        var none = await c.CallAsync(Req("get-totp", ("id", id), ("url", "https://github.com")));
        Assert.Equal(BrowserProtocol.ErrNoTotp, none["error"]!.GetValue<string>());

        var entry = _vaults.FindByUrl("https://github.com")[0];
        _vaults.UpdateEntry(entry, new EntryEdit(entry.Title, entry.UserName, null, entry.Url, "",
            Totp: "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"));
        var ok = await c.CallAsync(Req("get-totp", ("id", id), ("url", "https://github.com")));
        Assert.Equal(6, ok["code"]!.GetValue<string>().Length);
        Assert.Equal(1, ok["secondsLeft"]!.GetValue<int>()); // relógio falso em :29 de um período de 30 s

        Assert.Equal(BrowserProtocol.ErrBadRequest, (await c.CallAsync(Req("nada")))["error"]!.GetValue<string>());
    }
}
