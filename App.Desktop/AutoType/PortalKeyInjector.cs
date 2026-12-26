using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Services.AutoType;
using Tmds.DBus.Protocol;
using Vault.Core.AutoType;

namespace Kavra.Desktop.AutoType;

/// <summary>
/// Linux (Wayland e X11): digita pelo portal <c>org.freedesktop.portal.RemoteDesktop</c> (D-Bus), sem programa
/// externo nem root. Na primeira vez o ambiente de desktop (KDE/GNOME) pede permissão; o token de restauração fica
/// em ~/.config/Kavra/ para não perguntar de novo.
/// </summary>
public sealed class PortalKeyInjector : IKeyInjector
{
    private const string RemoteDesktop = "org.freedesktop.portal.RemoteDesktop";

    private readonly string _tokenFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private PortalConnection? _portal;
    private string? _session;

    public PortalKeyInjector(string? tokenFile = null) =>
        _tokenFile = tokenFile ?? System.IO.Path.Combine(Vault.Core.AppPaths.DataDirectory, "remote-desktop-token");

    public async Task EnsureReadyAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_session is not null && _portal is { IsAlive: true }) return;
            _portal?.Dispose();
            _session = null;
            try
            {
                _portal = await PortalConnection.ConnectAsync(ct).ConfigureAwait(false);
                _session = await StartSessionAsync(_portal, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not AutoTypeUnavailableException)
            {
                _portal?.Dispose(); _portal = null;
                throw new AutoTypeUnavailableException(
                    "Não foi possível usar o teclado virtual do sistema (portal RemoteDesktop): " + ex.Message);
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<string> StartSessionAsync(PortalConnection portal, CancellationToken ct)
    {
        var create = await portal.RequestAsync(RemoteDesktop, "CreateSession",
            (ref MessageWriter w, string token) =>
            {
                var a = w.WriteDictionaryStart();
                PortalConnection.WriteString(ref w, "handle_token", token);
                PortalConnection.WriteString(ref w, "session_handle_token", "mk_" + Guid.NewGuid().ToString("N"));
                w.WriteDictionaryEnd(a);
            }, "a{sv}", ct).ConfigureAwait(false);
        if (create.Code != 0) throw new AutoTypeUnavailableException("O sistema recusou criar a sessão de teclado virtual.");
        var session = create.Results.TryGetValue("session_handle", out var sh) ? sh.GetString()
            : throw new AutoTypeUnavailableException("Resposta inesperada do portal (sem sessão).");

        string? restore = null;
        try { if (File.Exists(_tokenFile)) restore = File.ReadAllText(_tokenFile).Trim(); } catch (IOException) { }

        var select = await portal.RequestAsync(RemoteDesktop, "SelectDevices",
            (ref MessageWriter w, string token) =>
            {
                w.WriteObjectPath(session);
                var a = w.WriteDictionaryStart();
                PortalConnection.WriteString(ref w, "handle_token", token);
                PortalConnection.WriteUInt(ref w, "types", 1);        // 1 = teclado
                PortalConnection.WriteUInt(ref w, "persist_mode", 2); // lembrar até o usuário revogar
                if (!string.IsNullOrEmpty(restore)) PortalConnection.WriteString(ref w, "restore_token", restore);
                w.WriteDictionaryEnd(a);
            }, "oa{sv}", ct).ConfigureAwait(false);
        if (select.Code != 0) throw new AutoTypeUnavailableException("O sistema recusou o acesso ao teclado.");

        var start = await portal.RequestAsync(RemoteDesktop, "Start",
            (ref MessageWriter w, string token) =>
            {
                w.WriteObjectPath(session);
                w.WriteString("");
                var a = w.WriteDictionaryStart();
                PortalConnection.WriteString(ref w, "handle_token", token);
                w.WriteDictionaryEnd(a);
            }, "osa{sv}", ct).ConfigureAwait(false);
        if (start.Code != 0)
            throw new AutoTypeUnavailableException("Permissão para digitar negada. Aceite o pedido do sistema para usar o auto-type.");

        if (start.Results.TryGetValue("restore_token", out var rt))
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_tokenFile)!);
                File.WriteAllText(_tokenFile, rt.GetString());
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(_tokenFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* só pergunta de novo */ }
        }
        return session;
    }

    public Task SendCharAsync(int codePoint, AutoTypeModifiers modifiers, CancellationToken ct) =>
        SendChordAsync(Keysyms.ForCodePoint(codePoint), modifiers, ct);

    public Task SendKeyAsync(AutoTypeKey key, AutoTypeModifiers modifiers, CancellationToken ct) =>
        SendChordAsync(Keysyms.ForKey(key), modifiers, ct);

    private async Task SendChordAsync(int keysym, AutoTypeModifiers mods, CancellationToken ct)
    {
        await EnsureReadyAsync(ct).ConfigureAwait(false);
        var portal = _portal ?? throw new AutoTypeUnavailableException("Teclado virtual indisponível.");
        var session = _session!;
        var held = new System.Collections.Generic.List<int>();
        try
        {
            foreach (var m in Keysyms.ForModifiers(mods)) { await Notify(m, 1).ConfigureAwait(false); held.Add(m); }
            await Notify(keysym, 1).ConfigureAwait(false);
            await Notify(keysym, 0).ConfigureAwait(false);
        }
        finally
        {
            // Nunca deixar modificador preso se algo falhar no meio.
            for (int i = held.Count - 1; i >= 0; i--)
                try { await Notify(held[i], 0).ConfigureAwait(false); } catch (Exception) { /* melhor esforço */ }
        }

        Task Notify(int sym, uint state) => portal.CallAsync(RemoteDesktop, "NotifyKeyboardKeysym",
            (ref MessageWriter w) =>
            {
                w.WriteObjectPath(session);
                var a = w.WriteDictionaryStart();
                w.WriteDictionaryEnd(a);
                w.WriteInt32(sym);
                w.WriteUInt32(state);
            }, "oa{sv}iu");
    }

    public void Dispose() { _portal?.Dispose(); _portal = null; }
}

/// <summary>Teclas e símbolos X11 (keysyms), que o portal usa.</summary>
internal static class Keysyms
{
    public static int ForCodePoint(int cp) => cp is >= 0x20 and <= 0x7e or >= 0xa0 and <= 0xff ? cp : 0x01000000 | cp;

    public static int ForKey(AutoTypeKey k) => k switch
    {
        AutoTypeKey.Tab => 0xff09, AutoTypeKey.Enter => 0xff0d, AutoTypeKey.Backspace => 0xff08,
        AutoTypeKey.Delete => 0xffff, AutoTypeKey.Insert => 0xff63, AutoTypeKey.Escape => 0xff1b,
        AutoTypeKey.Home => 0xff50, AutoTypeKey.Left => 0xff51, AutoTypeKey.Up => 0xff52, AutoTypeKey.Right => 0xff53,
        AutoTypeKey.Down => 0xff54, AutoTypeKey.PageUp => 0xff55, AutoTypeKey.PageDown => 0xff56, AutoTypeKey.End => 0xff57,
        >= AutoTypeKey.F1 and <= AutoTypeKey.F12 => 0xffbe + (k - AutoTypeKey.F1),
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    public static int[] ForModifiers(AutoTypeModifiers m)
    {
        var l = new System.Collections.Generic.List<int>();
        if (m.HasFlag(AutoTypeModifiers.Ctrl)) l.Add(0xffe3);
        if (m.HasFlag(AutoTypeModifiers.Alt)) l.Add(0xffe9);
        if (m.HasFlag(AutoTypeModifiers.Shift)) l.Add(0xffe1);
        return [.. l];
    }
}
