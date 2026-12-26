using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;

namespace Kavra.Controls;

/// <summary>
/// Liga/desliga as animações do app (Styles/Animations.axaml) e o ✓ dos botões de copiar.
/// Desligadas quando o usuário pede (Configurações) ou quando o sistema pede menos movimento
/// (Android: "Remover animações", que zera a escala de animação).
/// </summary>
public static class Motion
{
    private static StyleInclude? _styles;
    private static bool _copyHandlerRegistered;
    private static bool _visibilityHandlerRegistered;

    /// <summary>Opção do usuário (Configurações › Aparência). Padrão: ligadas.</summary>
    public static bool UserEnabled { get; private set; } = true;

    /// <summary>O sistema pediu para não animar (Android: escala de animação 0). Preenchido pela plataforma.</summary>
    public static Func<bool>? SystemReducesMotion { get; set; }

    /// <summary>Testes desligam para as capturas não pegarem tela no meio da animação.</summary>
    public static bool ForcedOff { get; set; }

    public static bool IsActive
    {
        get
        {
            if (ForcedOff || !UserEnabled) return false;
            try { return SystemReducesMotion?.Invoke() != true; }
            catch { return true; }
        }
    }

    public static void SetUserEnabled(bool enabled)
    {
        UserEnabled = enabled;
        Apply();
    }

    /// <summary>Inclui ou tira o arquivo de animações conforme <see cref="IsActive"/>.</summary>
    public static void Apply()
    {
        var app = Application.Current;
        if (app is null) return;
        RegisterCopyFeedback();
        RegisterEntrances();
        _styles ??= new StyleInclude(new Uri("avares://Kavra.UI/")) { Source = new Uri("avares://Kavra.UI/Styles/Animations.axaml") };
        bool present = app.Styles.Contains(_styles);
        if (IsActive && !present) app.Styles.Add(_styles);
        else if (!IsActive && present) app.Styles.Remove(_styles);
    }

    // Entradas de tela. Por código, e não por Style.Animations com [IsVisible=True]: no Avalonia 12 a animação de estilo
    // ativada por essa troca de propriedade não dispara (conferido no teste Telas_entram_com_animacao_quando_ligadas).
    private static readonly Animation PushIn = Build(180,
        (0, [(Visual.OpacityProperty, 0.0), (TranslateTransform.XProperty, 28.0)]),
        (1, [(Visual.OpacityProperty, 1.0), (TranslateTransform.XProperty, 0.0)]));
    private static readonly Animation FadeIn = Build(150,
        (0, [(Visual.OpacityProperty, 0.0)]),
        (1, [(Visual.OpacityProperty, 1.0)]));
    private static readonly Animation ZoomIn = Build(180,
        (0, [(ScaleTransform.ScaleXProperty, 0.96), (ScaleTransform.ScaleYProperty, 0.96)]),
        (1, [(ScaleTransform.ScaleXProperty, 1.0), (ScaleTransform.ScaleYProperty, 1.0)]));
    private static readonly Animation RiseIn = Build(200,
        (0, [(Visual.OpacityProperty, 0.0), (TranslateTransform.YProperty, 16.0)]),
        (1, [(Visual.OpacityProperty, 1.0), (TranslateTransform.YProperty, 0.0)]));

    private static Animation Build(int ms, params (double Cue, (AvaloniaProperty Property, double Value)[] Setters)[] frames)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(ms),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Backward,
        };
        foreach (var (cue, setters) in frames)
        {
            var frame = new KeyFrame { Cue = new Cue(cue) };
            foreach (var (property, value) in setters) frame.Setters.Add(new Setter(property, value));
            animation.Children.Add(frame);
        }
        return animation;
    }

    private static void RegisterEntrances()
    {
        if (_visibilityHandlerRegistered) return;
        _visibilityHandlerRegistered = true;
        Visual.IsVisibleProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.NewValue is true && IsActive) Enter(control);
        });
    }

    /// <summary>Anima a entrada da tela/diálogo/aviso que acabou de aparecer (se for um dos marcados por classe).</summary>
    public static void Enter(Control control)
    {
        var classes = control.Classes;
        if (classes.Contains("push")) _ = PushIn.RunAsync(control);
        else if (classes.Contains("tabPage")) _ = FadeIn.RunAsync(control);
        else if (classes.Contains("snackbar")) _ = RiseIn.RunAsync(control);
        else if (classes.Contains("dialog"))
        {
            _ = FadeIn.RunAsync(control);
            if (control is Border { Child: Control card }) _ = ZoomIn.RunAsync(card);
        }
    }

    /// <summary>Qualquer botão "Copiar…": o ícone vira ✓ por um instante (o aviso embaixo continua dizendo o quê).</summary>
    private static void RegisterCopyFeedback()
    {
        if (_copyHandlerRegistered) return;
        _copyHandlerRegistered = true;
        Button.ClickEvent.AddClassHandler<Button>(OnButtonClick, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static void OnButtonClick(Button button, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, button)) return;
        var name = Avalonia.Automation.AutomationProperties.GetName(button);
        if (name is null || !name.StartsWith("Copiar", StringComparison.Ordinal)) return;
        if (FindIcon(button) is not { } icon || icon.Tag is "copy-feedback") return;
        if (!button.TryFindResource("IconCheck", button.ActualThemeVariant, out var check) || check is not Geometry g) return;
        var original = icon.Data;
        icon.Tag = "copy-feedback";
        icon.Data = g;
        DispatcherTimer.RunOnce(() =>
        {
            icon.Data = original;
            icon.Tag = null;
        }, TimeSpan.FromSeconds(1.2));
    }

    private static PathIcon? FindIcon(Button button) => button.Content switch
    {
        PathIcon p => p,
        Panel panel => FirstIcon(panel),
        _ => null,
    };

    private static PathIcon? FirstIcon(Panel panel)
    {
        foreach (var child in panel.Children)
        {
            if (child is PathIcon p && p.IsVisible) return p;
            if (child is Panel inner && FirstIcon(inner) is { } found) return found;
            if (child is Border { Child: PathIcon bp }) return bp;
        }
        return null;
    }
}
