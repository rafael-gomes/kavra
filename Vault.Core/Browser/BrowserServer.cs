using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vault.Core.Browser;

/// <summary>Pede ao usuário (na interface do app) para aprovar o pareamento de uma extensão.</summary>
public interface IPairingApprover
{
    /// <param name="clientName">Nome informado pela extensão (ex.: "Chrome"). Não é confiável: só para exibir.</param>
    /// <param name="code">Código curto do handshake, o mesmo que a extensão mostra, para o usuário comparar.</param>
    Task<bool> ApproveAsync(string clientName, string code, CancellationToken ct);
}

/// <summary>Recebe um login digitado numa página para o usuário revisar e salvar na interface do app.</summary>
public interface IBrowserSaveSink
{
    /// <summary>Abre o formulário de nova entrada já preenchido. False se não dá agora (ex.: já editando outra).</summary>
    Task<bool> OfferAsync(string url, string title, string userName, string password, CancellationToken ct);
}

/// <summary>
/// Atende uma conexão do host nativo: pareamento (<c>pair</c>), autenticação (<c>auth</c>) e, só depois dela,
/// <c>status</c>, <c>get-logins</c>, <c>get-credentials</c> e <c>get-totp</c>. A senha só sai por
/// <c>get-credentials</c>, e apenas para entradas que o próprio <see cref="VaultManager.FindByUrl"/> associa à URL
/// pedida (a extensão não escolhe entrada de outro site).
/// </summary>
public sealed class BrowserServer(VaultManager vaults, PairedClients paired, IPairingApprover approver, TimeProvider? time = null,
    IBrowserSaveSink? saveSink = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task ServeAsync(Stream stream, CancellationToken ct = default)
    {
        using var channel = await SecureChannel.AcceptAsync(stream, ct).ConfigureAwait(false);
        bool authenticated = false;
        while (await channel.ReceiveAsync(ct).ConfigureAwait(false) is { } raw)
        {
            JsonObject reply;
            try
            {
                var request = JsonNode.Parse(raw) as JsonObject ?? throw new JsonException();
                reply = await HandleAsync(request, channel, authenticated, ct).ConfigureAwait(false);
                if (reply["authenticated"]?.GetValue<bool>() == true) authenticated = true;
            }
            catch (JsonException) { reply = Error(BrowserProtocol.ErrBadRequest); }
            catch (FormatException) { reply = Error(BrowserProtocol.ErrBadRequest); }
            await channel.SendAsync(JsonSerializer.SerializeToUtf8Bytes(reply), ct).ConfigureAwait(false);
        }
    }

    internal static JsonObject Error(string code) => new() { ["ok"] = false, ["error"] = code };

    private async Task<JsonObject> HandleAsync(JsonObject req, SecureChannel channel, bool authenticated, CancellationToken ct)
    {
        switch (req["action"]?.GetValue<string>())
        {
            case "pair":
            {
                var name = (req["name"]?.GetValue<string>() ?? "").Trim();
                if (name.Length is 0 or > 64) return Error(BrowserProtocol.ErrBadRequest);
                var code = PairingCode(channel.Transcript);
                if (!await approver.ApproveAsync(name, code, ct).ConfigureAwait(false))
                    return Error(BrowserProtocol.ErrDenied);
                var (id, key) = await paired.AddAsync(name, ct).ConfigureAwait(false);
                try
                {
                    return new JsonObject
                    {
                        ["ok"] = true, ["clientId"] = id, ["key"] = Convert.ToBase64String(key),
                        ["authenticated"] = true, // quem acabou de ser aprovado já está autenticado nesta conexão
                    };
                }
                finally { Array.Clear(key); }
            }
            case "auth":
            {
                var id = req["clientId"]?.GetValue<string>() ?? "";
                var proof = Convert.FromBase64String(req["proof"]?.GetValue<string>() ?? "");
                var key = await paired.GetKeyAsync(id, ct).ConfigureAwait(false);
                if (key is null) return Error(BrowserProtocol.ErrDenied);
                try
                {
                    return CryptographicOperations.FixedTimeEquals(proof, BrowserProtocol.Proof(key, channel.Transcript))
                        ? new JsonObject { ["ok"] = true, ["authenticated"] = true }
                        : Error(BrowserProtocol.ErrDenied);
                }
                finally { Array.Clear(key); }
            }
        }

        if (!authenticated) return Error(BrowserProtocol.ErrNotAuthenticated);

        switch (req["action"]?.GetValue<string>())
        {
            case "status":
                return new JsonObject { ["ok"] = true, ["version"] = BrowserProtocol.Version, ["locked"] = vaults.OpenVaults.Count == 0 };

            case "get-logins":
            {
                if (vaults.OpenVaults.Count == 0) return Error(BrowserProtocol.ErrLocked);
                var url = req["url"]?.GetValue<string>() ?? "";
                var list = new JsonArray();
                foreach (var e in vaults.FindByUrl(url))
                    list.Add(new JsonObject
                    {
                        ["id"] = $"{e.VaultId:N}:{e.EntryId}", ["title"] = e.Title,
                        ["userName"] = e.UserName, ["vault"] = e.VaultName,
                    });
                return new JsonObject { ["ok"] = true, ["logins"] = list };
            }

            case "get-credentials":
            {
                if (vaults.OpenVaults.Count == 0) return Error(BrowserProtocol.ErrLocked);
                if (Find(req) is not { } entry) return Error(BrowserProtocol.ErrNotFound);
                return new JsonObject
                {
                    ["ok"] = true, ["userName"] = entry.UserName, ["password"] = vaults.ReadField(entry),
                };
            }

            case "get-totp":
            {
                if (vaults.OpenVaults.Count == 0) return Error(BrowserProtocol.ErrLocked);
                if (Find(req) is not { } entry) return Error(BrowserProtocol.ErrNotFound);
                // HOTP (contador) não vai para o navegador: gerar o código gasta um contador, então só no app.
                if (vaults.GetTotpSetup(entry) is not { } setup
                    || setup.StartsWith("otpauth://hotp", StringComparison.OrdinalIgnoreCase)) return Error(BrowserProtocol.ErrNoTotp);
                var code = vaults.GetTotp(entry, _time.GetUtcNow());
                return new JsonObject { ["ok"] = true, ["code"] = code.Code, ["secondsLeft"] = code.SecondsRemaining };
            }

            case "save-login":
            {
                if (vaults.OpenVaults.Count == 0) return Error(BrowserProtocol.ErrLocked);
                var url = req["url"]?.GetValue<string>() ?? "";
                var user = req["userName"]?.GetValue<string>() ?? "";
                var password = req["password"]?.GetValue<string>() ?? "";
                if (saveSink is null || password.Length is 0 or > 1024 || user.Length > 1024
                    || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                    return Error(BrowserProtocol.ErrBadRequest);
                // Nada é gravado aqui: o app abre o formulário e o usuário escolhe o banco e confirma.
                bool shown = await saveSink.OfferAsync(uri.GetLeftPart(UriPartial.Authority), uri.Host, user, password, ct).ConfigureAwait(false);
                return shown ? new JsonObject { ["ok"] = true } : Error(BrowserProtocol.ErrBusy);
            }

            default:
                return Error(BrowserProtocol.ErrBadRequest);
        }
    }

    /// <summary>A entrada pedida só vale se está entre as associadas à URL da requisição.</summary>
    private EntryRef? Find(JsonObject req)
    {
        var id = req["id"]?.GetValue<string>() ?? "";
        var url = req["url"]?.GetValue<string>() ?? "";
        return vaults.FindByUrl(url).FirstOrDefault(e => $"{e.VaultId:N}:{e.EntryId}" == id);
    }

    /// <summary>Seis dígitos derivados da transcrição do handshake, para o usuário comparar no pareamento.</summary>
    public static string PairingCode(byte[] transcript)
    {
        var h = SHA256.HashData(Encoding.ASCII.GetBytes("kavra-pair").Concat(transcript).ToArray());
        return (BitConverter.ToUInt32(h, 0) % 1_000_000).ToString("D6");
    }
}
