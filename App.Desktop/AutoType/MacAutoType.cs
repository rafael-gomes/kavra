using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Desktop.MacOS;
using Kavra.Services.AutoType;
using Vault.Core.AutoType;

namespace Kavra.Desktop.AutoType;

/// <summary>
/// macOS: digita com eventos do CoreGraphics (<c>CGEventPost</c>). Texto vai como Unicode (qualquer layout); Ctrl/Alt usam a
/// tecla pela posição ANSI (<see cref="MacKeyMap"/>). Exige a permissão de Acessibilidade (Ajustes do Sistema > Privacidade e
/// Segurança) para enviar teclas a outros aplicativos.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed unsafe class MacKeyInjector : IKeyInjector
{
    private const string AppServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint HidEventTap = 0;

    [DllImport(AppServices)] private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort vk, [MarshalAs(UnmanagedType.U1)] bool down);
    [DllImport(AppServices)] private static extern void CGEventKeyboardSetUnicodeString(IntPtr ev, nuint length, ushort* chars);
    [DllImport(AppServices)] private static extern void CGEventSetFlags(IntPtr ev, ulong flags);
    [DllImport(AppServices)] private static extern void CGEventPost(uint tap, IntPtr ev);
    [DllImport(AppServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CGPreflightPostEventAccess();
    [DllImport(AppServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CGRequestPostEventAccess();
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr cf);

    public Task EnsureReadyAsync(CancellationToken ct)
    {
        try
        {
            if (CGPreflightPostEventAccess()) return Task.CompletedTask;
            CGRequestPostEventAccess(); // mostra o aviso do sistema e abre os Ajustes
        }
        catch (EntryPointNotFoundException)
        {
            return Task.CompletedTask; // macOS antigo (< 10.15): não há essa verificação
        }
        throw new AutoTypeUnavailableException(
            "Permita o Kavra em Ajustes do Sistema > Privacidade e Segurança > Acessibilidade e tente de novo " +
            "(se já permitiu, feche e abra o Kavra).");
    }

    public Task SendCharAsync(int codePoint, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        if (modifiers == AutoTypeModifiers.None)
        {
            var units = char.ConvertFromUtf32(codePoint);
            Post(0, units, 0, down: true);
            Post(0, units, 0, down: false);
            return Task.CompletedTask;
        }

        // Com Ctrl/Alt é preciso a tecla de verdade (atalhos não aceitam Unicode).
        if (!MacKeyMap.TryGetChar(codePoint, out var code, out var shift))
            throw new InvalidOperationException("Este caractere não existe no teclado (EUA) para usar com Ctrl/Alt.");
        var flags = MacKeyMap.Flags(modifiers) | (shift ? MacKeyMap.FlagShift : 0);
        Post(code, null, flags, down: true);
        Post(code, null, flags, down: false);
        return Task.CompletedTask;
    }

    public Task SendKeyAsync(AutoTypeKey key, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        var code = MacKeyMap.Special(key, out var fn);
        var flags = MacKeyMap.Flags(modifiers) | (fn ? MacKeyMap.FlagFn : 0);
        Post(code, null, flags, down: true);
        Post(code, null, flags, down: false);
        return Task.CompletedTask;
    }

    // Os flags são sempre definidos (mesmo 0): sem isso o evento herda os modificadores que o usuário ainda segura
    // (o atalho global Ctrl+Opção+A) e a senha sairia como atalho.
    private static void Post(ushort vk, string? unicode, ulong flags, bool down)
    {
        var ev = CGEventCreateKeyboardEvent(IntPtr.Zero, vk, down);
        if (ev == IntPtr.Zero) throw new InvalidOperationException("O macOS não criou o evento de teclado.");
        try
        {
            if (unicode is not null)
                fixed (char* p = unicode) CGEventKeyboardSetUnicodeString(ev, (nuint)unicode.Length, (ushort*)p);
            CGEventSetFlags(ev, flags);
            CGEventPost(HidEventTap, ev);
        }
        finally { CFRelease(ev); }
    }

    public void Dispose() { }
}

/// <summary>
/// macOS: título da janela em foco pela API de Acessibilidade (a mesma permissão do envio de teclas); sem ela ou sem título,
/// devolve o nome do aplicativo em primeiro plano.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed class MacActiveWindow : IActiveWindowProvider
{
    private const string AppServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(AppServices)] private static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AppServices)] private static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr cf);

    public string? GetActiveWindowTitle()
    {
        try
        {
            var workspace = ObjC.Send(ObjC.GetClass("NSWorkspace"), ObjC.Sel("sharedWorkspace"));
            var app = ObjC.Send(workspace, ObjC.Sel("frontmostApplication"));
            if (app == IntPtr.Zero) return null;
            var name = ObjC.ToManaged(ObjC.Send(app, ObjC.Sel("localizedName")));
            var pid = ObjC.SendInt(app, ObjC.Sel("processIdentifier"));
            return WindowTitle(pid) ?? name;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    private static string? WindowTitle(int pid)
    {
        var element = AXUIElementCreateApplication(pid);
        if (element == IntPtr.Zero) return null;
        IntPtr window = IntPtr.Zero, title = IntPtr.Zero;
        try
        {
            // NSString e CFString são o mesmo objeto (toll-free bridging).
            if (AXUIElementCopyAttributeValue(element, ObjC.NSString("AXFocusedWindow"), out window) != 0 || window == IntPtr.Zero)
                return null;
            if (AXUIElementCopyAttributeValue(window, ObjC.NSString("AXTitle"), out title) != 0 || title == IntPtr.Zero)
                return null;
            var text = ObjC.ToManaged(title);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        finally
        {
            if (title != IntPtr.Zero) CFRelease(title);
            if (window != IntPtr.Zero) CFRelease(window);
            CFRelease(element);
        }
    }
}

/// <summary>
/// macOS: atalho global Ctrl+Opção+A pelo Carbon (<c>RegisterEventHotKey</c>), que não pede nenhuma permissão. O Carbon é
/// antigo, mas é o que o macOS ainda oferece para atalho global sem Acessibilidade. O callback roda na thread principal.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed unsafe class MacHotkey : IGlobalHotkey
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint EventClassKeyboard = 0x6B657962; // 'keyb'
    private const uint EventHotKeyPressed = 5;
    private const uint Signature = 0x4B565241; // 'KVRA'
    private const ushort KeyA = 0x00;
    private const uint ModControl = 0x1000, ModOption = 0x0800;

    [StructLayout(LayoutKind.Sequential)] private struct EventTypeSpec { public uint EventClass; public uint EventKind; }
    [StructLayout(LayoutKind.Sequential)] private struct EventHotKeyID { public uint Signature; public uint Id; }

    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, IntPtr handler, uint count, EventTypeSpec* types, IntPtr userData, IntPtr* handlerRef);
    [DllImport(Carbon)] private static extern int RemoveEventHandler(IntPtr handlerRef);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID id, IntPtr target, uint options, IntPtr* hotKeyRef);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);

    // O callback é estático (UnmanagedCallersOnly); a instância viva fica aqui.
    private static MacHotkey? _current;

    private IntPtr _handlerRef, _hotKeyRef;

    public string? Description { get; private set; }

    public event Action? Pressed;

    public Task<bool> StartAsync(CancellationToken ct)
    {
        try
        {
            var spec = new EventTypeSpec { EventClass = EventClassKeyboard, EventKind = EventHotKeyPressed };
            IntPtr handler = IntPtr.Zero, hotKey = IntPtr.Zero;
            var target = GetApplicationEventTarget();
            var fn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)&OnHotKey;
            if (InstallEventHandler(target, fn, 1, &spec, IntPtr.Zero, &handler) != 0) return Task.FromResult(false);
            if (RegisterEventHotKey(KeyA, ModControl | ModOption, new EventHotKeyID { Signature = Signature, Id = 1 }, target, 0, &hotKey) != 0)
            {
                RemoveEventHandler(handler);
                return Task.FromResult(false); // outro app já tem esse atalho
            }
            _handlerRef = handler;
            _hotKeyRef = hotKey;
            _current = this;
            Description = "⌃⌥A";
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return Task.FromResult(false);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int OnHotKey(IntPtr nextHandler, IntPtr evt, IntPtr userData)
    {
        try { _current?.Pressed?.Invoke(); }
        catch { /* uma exceção aqui atravessaria o Carbon e derrubaria o app */ }
        return 0; // noErr
    }

    public void Dispose()
    {
        if (_current == this) _current = null;
        if (_hotKeyRef != IntPtr.Zero) UnregisterEventHotKey(_hotKeyRef);
        if (_handlerRef != IntPtr.Zero) RemoveEventHandler(_handlerRef);
        _hotKeyRef = _handlerRef = IntPtr.Zero;
    }
}
