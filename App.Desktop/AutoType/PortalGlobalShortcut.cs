using System;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Services.AutoType;
using Tmds.DBus.Protocol;

namespace Kavra.Desktop.AutoType;

/// <summary>
/// Linux: atalho global pelo portal <c>org.freedesktop.portal.GlobalShortcuts</c> (KDE Plasma 5.27+/GNOME 48+).
/// O ambiente de desktop decide a tecla final e o usuário pode trocá-la nas configurações do sistema.
/// </summary>
public sealed class PortalGlobalShortcut : IGlobalHotkey
{
    private const string Iface = "org.freedesktop.portal.GlobalShortcuts";
    private const string ShortcutId = "autotype";

    private PortalConnection? _portal;
    private IDisposable? _watch;

    public string? Description { get; private set; }

    public event Action? Pressed;

    public async Task<bool> StartAsync(CancellationToken ct)
    {
        try
        {
            _portal = await PortalConnection.ConnectAsync(ct).ConfigureAwait(false);

            var create = await _portal.RequestAsync(Iface, "CreateSession",
                (ref MessageWriter w, string token) =>
                {
                    var a = w.WriteDictionaryStart();
                    PortalConnection.WriteString(ref w, "handle_token", token);
                    PortalConnection.WriteString(ref w, "session_handle_token", "mk_" + Guid.NewGuid().ToString("N"));
                    w.WriteDictionaryEnd(a);
                }, "a{sv}", ct).ConfigureAwait(false);
            if (create.Code != 0 || !create.Results.TryGetValue("session_handle", out var sh)) return false;
            var session = sh.GetString();

            // Assina o sinal antes de registrar, para não perder um acionamento logo no início.
            var rule = new MatchRule
            {
                Type = MessageType.Signal, Interface = Iface, Member = "Activated", Path = PortalConnection.ObjectPath,
            };
            _watch = await _portal.Connection.AddMatchAsync(rule,
                (Message m, object? _) => { var r = m.GetBodyReader(); r.ReadObjectPathAsString(); return r.ReadString(); },
                (Exception? ex, string id, object? _, object? _) => { if (ex is null && id == ShortcutId) Pressed?.Invoke(); },
                ObserverFlags.None, null, null, false).ConfigureAwait(false);

            var bind = await _portal.RequestAsync(Iface, "BindShortcuts",
                (ref MessageWriter w, string token) =>
                {
                    w.WriteObjectPath(session);
                    var arr = w.WriteArrayStart(DBusType.Struct);
                    w.WriteStructureStart();
                    w.WriteString(ShortcutId);
                    var props = w.WriteDictionaryStart();
                    PortalConnection.WriteString(ref w, "description", "Digitar usuário e senha na janela em foco (Kavra)");
                    PortalConnection.WriteString(ref w, "preferred_trigger", "CTRL+ALT+A");
                    w.WriteDictionaryEnd(props);
                    w.WriteArrayEnd(arr);
                    w.WriteString("");
                    var opts = w.WriteDictionaryStart();
                    PortalConnection.WriteString(ref w, "handle_token", token);
                    w.WriteDictionaryEnd(opts);
                }, "oa(sa{sv})sa{sv}", ct).ConfigureAwait(false);
            if (bind.Code != 0) return false;

            Description = "Ctrl+Alt+A (pode ser trocado nas configurações de atalhos do sistema)";
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sem portal/atalhos globais: o auto-type continua funcionando pelo botão na entrada.
            return false;
        }
    }

    public void Dispose()
    {
        _watch?.Dispose();
        _portal?.Dispose();
    }
}
