using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Services.AutoType;
using Vault.Core.AutoType;

namespace Kavra.Desktop.AutoType;

/// <summary>Windows: digita com <c>SendInput</c>. Caracteres vão como Unicode (qualquer layout de teclado funciona).</summary>
public sealed class WindowsKeyInjector : IKeyInjector
{
    public Task EnsureReadyAsync(CancellationToken ct) => Task.CompletedTask;

    public Task SendCharAsync(int codePoint, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        if (modifiers == AutoTypeModifiers.None)
        {
            // Unicode: caracteres fora do BMP vão como par substituto.
            foreach (var unit in char.ConvertFromUtf32(codePoint))
            {
                Send(Key(0, unit, Native.KEYEVENTF_UNICODE));
                Send(Key(0, unit, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP));
            }
            return Task.CompletedTask;
        }

        // Com Ctrl/Alt é preciso a tecla de verdade (atalhos não aceitam Unicode): vk do layout atual.
        short scan = Native.VkKeyScanW((char)codePoint);
        if (scan == -1) throw new InvalidOperationException("Este caractere não existe no teclado atual para usar com Ctrl/Alt.");
        var vk = (ushort)(scan & 0xff);
        var mods = modifiers | ((scan & 0x100) != 0 ? AutoTypeModifiers.Shift : AutoTypeModifiers.None);
        Chord(vk, false, mods);
        return Task.CompletedTask;
    }

    public Task SendKeyAsync(AutoTypeKey key, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        Chord(Vk(key), IsExtended(key), modifiers);
        return Task.CompletedTask;
    }

    private static void Chord(ushort vk, bool extended, AutoTypeModifiers mods)
    {
        var held = new System.Collections.Generic.List<ushort>();
        try
        {
            if (mods.HasFlag(AutoTypeModifiers.Ctrl)) { Send(Key(0x11, 0, 0)); held.Add(0x11); }
            if (mods.HasFlag(AutoTypeModifiers.Alt)) { Send(Key(0x12, 0, 0)); held.Add(0x12); }
            if (mods.HasFlag(AutoTypeModifiers.Shift)) { Send(Key(0x10, 0, 0)); held.Add(0x10); }
            uint ext = extended ? Native.KEYEVENTF_EXTENDEDKEY : 0;
            Send(Key(vk, 0, ext));
            Send(Key(vk, 0, ext | Native.KEYEVENTF_KEYUP));
        }
        finally
        {
            // Nunca deixar modificador preso.
            for (int i = held.Count - 1; i >= 0; i--) Send(Key(held[i], 0, Native.KEYEVENTF_KEYUP));
        }
    }

    private static ushort Vk(AutoTypeKey k) => k switch
    {
        AutoTypeKey.Tab => 0x09, AutoTypeKey.Enter => 0x0D, AutoTypeKey.Backspace => 0x08, AutoTypeKey.Delete => 0x2E,
        AutoTypeKey.Insert => 0x2D, AutoTypeKey.Escape => 0x1B, AutoTypeKey.Home => 0x24, AutoTypeKey.End => 0x23,
        AutoTypeKey.PageUp => 0x21, AutoTypeKey.PageDown => 0x22, AutoTypeKey.Left => 0x25, AutoTypeKey.Up => 0x26,
        AutoTypeKey.Right => 0x27, AutoTypeKey.Down => 0x28,
        >= AutoTypeKey.F1 and <= AutoTypeKey.F12 => (ushort)(0x70 + (k - AutoTypeKey.F1)),
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    private static bool IsExtended(AutoTypeKey k) => k is AutoTypeKey.Delete or AutoTypeKey.Insert or AutoTypeKey.Home
        or AutoTypeKey.End or AutoTypeKey.PageUp or AutoTypeKey.PageDown or AutoTypeKey.Left or AutoTypeKey.Up
        or AutoTypeKey.Right or AutoTypeKey.Down;

    private static Native.INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = Native.INPUT_KEYBOARD,
        u = new Native.InputUnion { ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } },
    };

    private static void Send(Native.INPUT input)
    {
        if (Native.SendInput(1, [input], Marshal.SizeOf<Native.INPUT>()) != 1)
            throw new InvalidOperationException(
                "O Windows bloqueou o envio de teclas (uma janela com mais privilégios, como um programa de administrador, está em foco?).");
    }

    public void Dispose() { }
}

/// <summary>Windows: título da janela em primeiro plano.</summary>
public sealed class WindowsActiveWindow : IActiveWindowProvider
{
    public string? GetActiveWindowTitle()
    {
        var h = Native.GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        var sb = new StringBuilder(512);
        return Native.GetWindowTextW(h, sb, sb.Capacity) > 0 ? sb.ToString() : null;
    }
}

/// <summary>Windows: atalho global Ctrl+Alt+A via <c>RegisterHotKey</c> numa thread própria com laço de mensagens.</summary>
public sealed class WindowsHotkey : IGlobalHotkey
{
    private const int HotkeyId = 0x4D4B; // "MK"
    private Thread? _thread;
    private uint _threadId;

    public string? Description { get; private set; }

    public event Action? Pressed;

    public Task<bool> StartAsync(CancellationToken ct)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _thread = new Thread(() =>
        {
            _threadId = Native.GetCurrentThreadId();
            bool ok = Native.RegisterHotKey(IntPtr.Zero, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 'A');
            if (ok) Description = "Ctrl+Alt+A";
            ready.TrySetResult(ok);
            if (!ok) return;
            while (Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                if (msg.message == Native.WM_HOTKEY && msg.wParam == HotkeyId) Pressed?.Invoke();
            Native.UnregisterHotKey(IntPtr.Zero, HotkeyId);
        }) { IsBackground = true, Name = "Kavra.Hotkey" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return ready.Task;
    }

    public void Dispose()
    {
        if (_threadId != 0) Native.PostThreadMessageW(_threadId, Native.WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
    }
}

internal static class Native
{
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;
    public const uint WM_HOTKEY = 0x312, WM_QUIT = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    // A união precisa ter o tamanho do maior membro (MOUSEINPUT), senão o SendInput recusa o tamanho do INPUT.
    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public IntPtr hwnd; public uint message; public UIntPtr wParam; public IntPtr lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern short VkKeyScanW(char ch);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder text, int max);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PostThreadMessageW(uint thread, uint msg, UIntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
}
