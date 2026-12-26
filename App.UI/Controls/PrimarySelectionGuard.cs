using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Kavra.Controls;

/// <summary>
/// Desde o Avalonia 12.2, selecionar texto com o mouse no Linux (X11) já o copia para a "seleção primária" (a do botão do
/// meio). Num gerenciador de senhas isso vazaria uma senha revelada para outros programas e para o histórico da área de
/// transferência, sem ninguém pedir para copiar e sem a limpeza automática. O Avalonia não tem opção para desligar: a cópia
/// acontece no <c>OnPointerReleased</c> do controle, se houver seleção. Aqui a seleção é recolhida antes dele (túnel) e
/// devolvida depois (bolha). Vale para todo o app, para nenhum campo ficar de fora; copiar com Ctrl+C ou pelo menu continua igual.
/// </summary>
public static class PrimarySelectionGuard
{
    private sealed record Selection(int Start, int End);

    private static readonly ConditionalWeakTable<Control, Selection> Hidden = [];
    private static bool s_installed;

    public static void Install()
    {
        if (s_installed) return; // os testes inicializam o App várias vezes no mesmo processo
        s_installed = true;
        InputElement.PointerReleasedEvent.AddClassHandler<TextBox>(Hide, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TextBox>(Restore, RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<SelectableTextBlock>(Hide, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<SelectableTextBlock>(Restore, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static void Hide(Control control, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || e.InitialPressMouseButton != MouseButton.Left) return;
        var (start, end) = Get(control);
        if (start == end) return;
        Hidden.AddOrUpdate(control, new Selection(start, end));
        Set(control, end, end);
    }

    private static void Restore(Control control, PointerReleasedEventArgs e)
    {
        if (!Hidden.TryGetValue(control, out var s)) return;
        Hidden.Remove(control);
        Set(control, s.Start, s.End);
    }

    private static (int Start, int End) Get(Control c) => c switch
    {
        TextBox t => (t.SelectionStart, t.SelectionEnd),
        SelectableTextBlock b => (b.SelectionStart, b.SelectionEnd),
        _ => (0, 0),
    };

    private static void Set(Control c, int start, int end)
    {
        if (c is TextBox t) { t.SelectionStart = start; t.SelectionEnd = end; }
        else if (c is SelectableTextBlock b) { b.SelectionStart = start; b.SelectionEnd = end; }
    }
}
