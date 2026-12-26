using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Kavra.Desktop.AutoType;

public delegate void PortalRequestWriter(ref MessageWriter writer, string handleToken);

public delegate void PortalArgsWriter(ref MessageWriter writer);

public sealed record PortalResponse(uint Code, IReadOnlyDictionary<string, VariantValue> Results);

/// <summary>
/// Conexão D-Bus de sessão para falar com os portais do xdg-desktop-portal. A sessão do portal (RemoteDesktop,
/// GlobalShortcuts) vive enquanto esta conexão viver.
/// </summary>
public sealed class PortalConnection : IDisposable
{
    public const string Destination = "org.freedesktop.portal.Desktop";
    public const string ObjectPath = "/org/freedesktop/portal/desktop";

    private readonly DBusConnection _conn;
    private readonly string _senderToken;
    private volatile bool _closed;

    private PortalConnection(DBusConnection conn)
    {
        _conn = conn;
        // O caminho do pedido usa o nome único da conexão sem ":" e com "." trocado por "_".
        _senderToken = (conn.UniqueName ?? "").TrimStart(':').Replace('.', '_');
    }

    public bool IsAlive => !_closed;

    public DBusConnection Connection => _conn;

    public static bool IsBusAvailable() =>
        OperatingSystem.IsLinux() &&
        (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"))
         || System.IO.File.Exists(System.IO.Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/nonexistent", "bus")));

    public static async Task<PortalConnection> ConnectAsync(CancellationToken ct)
    {
        var conn = new DBusConnection(DBusAddress.Session!);
        await conn.ConnectAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);
        var pc = new PortalConnection(conn);
        _ = conn.DisconnectedAsync().ContinueWith(_ => pc._closed = true, TaskScheduler.Default);
        return pc;
    }

    /// <summary>
    /// Chama um método do portal que responde pelo padrão "Request": devolve o resultado do sinal
    /// <c>Response</c>. O sinal é assinado ANTES da chamada (senão a resposta pode se perder).
    /// </summary>
    public async Task<PortalResponse> RequestAsync(string iface, string member, PortalRequestWriter write, string signature,
        CancellationToken ct, TimeSpan? timeout = null)
    {
        var token = "mk" + Guid.NewGuid().ToString("N");
        var requestPath = $"{ObjectPath}/request/{_senderToken}/{token}";
        var tcs = new TaskCompletionSource<PortalResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        var rule = new MatchRule
        {
            Type = MessageType.Signal, Interface = "org.freedesktop.portal.Request", Member = "Response", Path = requestPath,
        };
        using var watch = await _conn.AddMatchAsync(rule, ReadResponse,
            (Exception? ex, PortalResponse r, object? _, object? _) =>
            {
                if (ex is not null) tcs.TrySetException(ex); else tcs.TrySetResult(r);
            }, ObserverFlags.None, null, null, false).ConfigureAwait(false);

        await _conn.CallMethodAsync(Build(iface, member, signature, (ref MessageWriter w) => write(ref w, token)))
            .ConfigureAwait(false);

        // O usuário pode demorar para aceitar o pedido de permissão.
        return await tcs.Task.WaitAsync(timeout ?? TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
    }

    /// <summary>Chamada simples (sem Request): espera só a resposta vazia.</summary>
    public async Task CallAsync(string iface, string member, PortalArgsWriter write, string signature)
    {
        await _conn.CallMethodAsync(Build(iface, member, signature, write)).ConfigureAwait(false);
    }

    // Síncrono de propósito: o MessageWriter é uma ref struct e não atravessa um await.
    private MessageBuffer Build(string iface, string member, string signature, PortalArgsWriter write)
    {
        // Não copiar o writer (nem usar "using var"): a cópia perde o estado e a mensagem sai vazia/inválida.
        var writer = _conn.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(Destination, ObjectPath, iface, member, signature);
            write(ref writer);
            return writer.CreateMessage();
        }
        finally { writer.Dispose(); }
    }

    private static PortalResponse ReadResponse(Message message, object? state)
    {
        var r = message.GetBodyReader();
        var code = r.ReadUInt32();
        var dict = r.ReadDictionaryOfStringToVariantValue();
        var copy = new Dictionary<string, VariantValue>();
        foreach (var kv in dict) copy[kv.Key] = kv.Value;
        return new PortalResponse(code, copy);
    }

    // ---- Ajudantes para montar a{sv} ---------------------------------------------------------------

    public static void WriteString(ref MessageWriter w, string key, string value)
    {
        w.WriteDictionaryEntryStart();
        w.WriteString(key);
        w.WriteVariantString(value);
    }

    public static void WriteUInt(ref MessageWriter w, string key, uint value)
    {
        w.WriteDictionaryEntryStart();
        w.WriteString(key);
        w.WriteVariantUInt32(value);
    }

    public void Dispose()
    {
        _closed = true;
        _conn.Dispose();
    }
}
