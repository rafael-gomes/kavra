using System;
using System.Collections.Generic;
using Vault.Core.AutoType;

namespace Kavra.Services.AutoType;

/// <summary>
/// Tabelas do auto-type do macOS (sem chamadas ao sistema, para poder testar): códigos de tecla virtuais do CoreGraphics
/// (<c>kVK_*</c>) e as máscaras de modificadores. Os códigos de caractere são da posição das teclas no layout ANSI (EUA):
/// só valem para atalhos com Ctrl/Alt; o texto comum vai como Unicode e não depende de layout.
/// </summary>
public static class MacKeyMap
{
    // CGEventFlags
    public const ulong FlagShift = 0x20000, FlagControl = 0x40000, FlagOption = 0x80000, FlagFn = 0x800000;

    /// <summary>Ctrl do KeePass = Control do Mac; Alt = Option. (Command não existe nas sequências.)</summary>
    public static ulong Flags(AutoTypeModifiers m) =>
        (m.HasFlag(AutoTypeModifiers.Ctrl) ? FlagControl : 0)
        | (m.HasFlag(AutoTypeModifiers.Alt) ? FlagOption : 0)
        | (m.HasFlag(AutoTypeModifiers.Shift) ? FlagShift : 0);

    // (sem Shift, com Shift, código). Mesma ordem física do teclado ANSI.
    private static readonly (char Plain, char Shifted, ushort Code)[] Table =
    [
        ('a', 'A', 0x00), ('s', 'S', 0x01), ('d', 'D', 0x02), ('f', 'F', 0x03), ('h', 'H', 0x04), ('g', 'G', 0x05),
        ('z', 'Z', 0x06), ('x', 'X', 0x07), ('c', 'C', 0x08), ('v', 'V', 0x09), ('b', 'B', 0x0B), ('q', 'Q', 0x0C),
        ('w', 'W', 0x0D), ('e', 'E', 0x0E), ('r', 'R', 0x0F), ('y', 'Y', 0x10), ('t', 'T', 0x11),
        ('1', '!', 0x12), ('2', '@', 0x13), ('3', '#', 0x14), ('4', '$', 0x15), ('6', '^', 0x16), ('5', '%', 0x17),
        ('=', '+', 0x18), ('9', '(', 0x19), ('7', '&', 0x1A), ('-', '_', 0x1B), ('8', '*', 0x1C), ('0', ')', 0x1D),
        (']', '}', 0x1E), ('o', 'O', 0x1F), ('u', 'U', 0x20), ('[', '{', 0x21), ('i', 'I', 0x22), ('p', 'P', 0x23),
        ('l', 'L', 0x25), ('j', 'J', 0x26), ('\'', '"', 0x27), ('k', 'K', 0x28), (';', ':', 0x29), ('\\', '|', 0x2A),
        (',', '<', 0x2B), ('/', '?', 0x2C), ('n', 'N', 0x2D), ('m', 'M', 0x2E), ('.', '>', 0x2F), ('`', '~', 0x32),
        (' ', ' ', 0x31),
    ];

    private static readonly Dictionary<char, (ushort Code, bool Shift)> ByChar = Build();

    private static Dictionary<char, (ushort, bool)> Build()
    {
        var d = new Dictionary<char, (ushort, bool)>();
        foreach (var (plain, shifted, code) in Table)
        {
            d[plain] = (code, false);
            if (shifted != plain) d[shifted] = (code, true);
        }
        return d;
    }

    /// <summary>Tecla (e se precisa de Shift) que produz o caractere no layout ANSI; false se não existe nele.</summary>
    public static bool TryGetChar(int codePoint, out ushort code, out bool shift)
    {
        if (codePoint is >= 0 and <= 0xFFFF && ByChar.TryGetValue((char)codePoint, out var v))
        {
            (code, shift) = v;
            return true;
        }
        code = 0;
        shift = false;
        return false;
    }

    /// <summary>Código da tecla especial. Teclas de navegação e F1..F12 também levam o flag Fn, como no teclado real.</summary>
    public static ushort Special(AutoTypeKey k, out bool fn)
    {
        fn = k is AutoTypeKey.Delete or AutoTypeKey.Insert or AutoTypeKey.Home or AutoTypeKey.End or AutoTypeKey.PageUp
            or AutoTypeKey.PageDown or AutoTypeKey.Left or AutoTypeKey.Right or AutoTypeKey.Up or AutoTypeKey.Down;
        return k switch
        {
            AutoTypeKey.Tab => 0x30, AutoTypeKey.Enter => 0x24, AutoTypeKey.Backspace => 0x33, AutoTypeKey.Delete => 0x75,
            AutoTypeKey.Insert => 0x72, // "Help" no Mac
            AutoTypeKey.Escape => 0x35, AutoTypeKey.Home => 0x73, AutoTypeKey.End => 0x77, AutoTypeKey.PageUp => 0x74,
            AutoTypeKey.PageDown => 0x79, AutoTypeKey.Left => 0x7B, AutoTypeKey.Right => 0x7C, AutoTypeKey.Down => 0x7D,
            AutoTypeKey.Up => 0x7E,
            AutoTypeKey.F1 => 0x7A, AutoTypeKey.F2 => 0x78, AutoTypeKey.F3 => 0x63, AutoTypeKey.F4 => 0x76,
            AutoTypeKey.F5 => 0x60, AutoTypeKey.F6 => 0x61, AutoTypeKey.F7 => 0x62, AutoTypeKey.F8 => 0x64,
            AutoTypeKey.F9 => 0x65, AutoTypeKey.F10 => 0x6D, AutoTypeKey.F11 => 0x67, AutoTypeKey.F12 => 0x6F,
            _ => throw new ArgumentOutOfRangeException(nameof(k)),
        };
    }
}
