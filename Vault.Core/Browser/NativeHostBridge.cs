using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vault.Core.Browser;

/// <summary>
/// O "host nativo" da extensão (Native Messaging do navegador: mensagens JSON com 4 bytes de tamanho em stdin/stdout)
/// repassando para o app pelo <see cref="SecureChannel"/>. Não guarda nada em disco. Dá a cada resposta o
/// <c>reqId</c> do pedido; trata <c>auth</c> localmente (calcula a prova sobre o handshake desta conexão) e refaz a
/// autenticação sozinho se o app foi fechado e reaberto. App fechado vira o erro <c>app-closed</c>.
/// </summary>
public sealed class NativeHostBridge(Stream stdin, Stream stdout, Func<CancellationToken, Task<Stream>> connectApp)
{
    public const string ErrAppClosed = "app-closed";
    private const int MaxMessage = 1024 * 1024;

    private SecureChannel? _channel;
    private (string Id, byte[] Key)? _credentials;

    public async Task RunAsync(CancellationToken ct = default)
    {
        try
        {
            while (await ReadMessageAsync(ct).ConfigureAwait(false) is { } request)
            {
                var reqId = request["reqId"]?.DeepClone();
                request.Remove("reqId");
                var reply = await HandleAsync(request, ct).ConfigureAwait(false);
                if (reqId is not null) reply["reqId"] = reqId;
                await WriteMessageAsync(reply, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _channel?.Dispose();
            if (_credentials is { } c) Array.Clear(c.Key);
        }
    }

    private async Task<JsonObject> HandleAsync(JsonObject request, CancellationToken ct)
    {
        if (request["action"]?.GetValue<string>() == "auth" && request["key"] is { } key)
        {
            // A extensão guarda a chave; o host só a usa para provar posse e a lembra em memória para reautenticar.
            try
            {
                var bytes = Convert.FromBase64String(key.GetValue<string>());
                if (_credentials is { } old) Array.Clear(old.Key);
                _credentials = (request["clientId"]?.GetValue<string>() ?? "", bytes);
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException)
            {
                return BrowserServer.Error(BrowserProtocol.ErrBadRequest);
            }
            _channel?.Dispose();
            _channel = null; // reconecta: cada autenticação vale para uma conexão nova e limpa
            if (!await EnsureChannelAsync(ct).ConfigureAwait(false)) return BrowserServer.Error(ErrAppClosed);
            return await _lastAuthReply!.ConfigureAwait(false);
        }

        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!await EnsureChannelAsync(ct).ConfigureAwait(false)) return BrowserServer.Error(ErrAppClosed);
            try
            {
                if (request["action"]?.GetValue<string>() == "pair")
                {
                    // O pedido fica parado até o usuário aprovar no app: já mostra o código à extensão para ele conferir.
                    await WriteMessageAsync(new JsonObject
                    {
                        ["event"] = "pairing-code", ["code"] = BrowserServer.PairingCode(_channel!.Transcript),
                    }, ct).ConfigureAwait(false);
                }
                return await CallAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or System.Security.Cryptography.CryptographicException)
            {
                DropChannel(); // o app fechou no meio: tenta uma vez reconectando
            }
        }
        return BrowserServer.Error(ErrAppClosed);
    }

    private Task<JsonObject>? _lastAuthReply;

    private async Task<bool> EnsureChannelAsync(CancellationToken ct)
    {
        if (_channel is not null) return true;
        Stream stream;
        try { stream = await connectApp(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or UnauthorizedAccessException) { return false; }
        try
        {
            _channel = await SecureChannel.ConnectAsync(stream, ct).ConfigureAwait(false);
            if (_credentials is { } c)
            {
                var auth = new JsonObject
                {
                    ["action"] = "auth", ["clientId"] = c.Id,
                    ["proof"] = Convert.ToBase64String(BrowserProtocol.Proof(c.Key, _channel.Transcript)),
                };
                _lastAuthReply = CallAsync(auth, ct);
                await _lastAuthReply.ConfigureAwait(false);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or InvalidDataException
                                       or System.Security.Cryptography.CryptographicException)
        {
            DropChannel();
            stream.Dispose();
            return false;
        }
    }

    private void DropChannel()
    {
        _channel?.Dispose();
        _channel = null;
    }

    private async Task<JsonObject> CallAsync(JsonObject request, CancellationToken ct)
    {
        await _channel!.SendAsync(JsonSerializer.SerializeToUtf8Bytes(request), ct).ConfigureAwait(false);
        var raw = await _channel.ReceiveAsync(ct).ConfigureAwait(false) ?? throw new EndOfStreamException();
        return JsonNode.Parse(raw) as JsonObject ?? throw new IOException();
    }

    private async Task<JsonObject?> ReadMessageAsync(CancellationToken ct)
    {
        var header = new byte[4];
        int read = 0;
        while (read < 4)
        {
            int n = await stdin.ReadAsync(header.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) return null; // o navegador fechou: encerra
            read += n;
        }
        var len = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (len > MaxMessage) throw new InvalidDataException("Mensagem grande demais.");
        var data = new byte[len];
        read = 0;
        while (read < data.Length)
        {
            int n = await stdin.ReadAsync(data.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) return null;
            read += n;
        }
        try { return JsonNode.Parse(data) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); } // vira "bad-request" no servidor
    }

    private async Task WriteMessageAsync(JsonObject message, CancellationToken ct)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(message);
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)data.Length);
        await stdout.WriteAsync(header, ct).ConfigureAwait(false);
        await stdout.WriteAsync(data, ct).ConfigureAwait(false);
        await stdout.FlushAsync(ct).ConfigureAwait(false);
    }
}
