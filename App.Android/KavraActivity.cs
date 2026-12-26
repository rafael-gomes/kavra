using Android.OS;
using Android.Views;
using Avalonia.Android;

namespace Kavra.Android;

/// <summary>
/// Base das Activities com a interface Avalonia: aplica FLAG_SECURE e guarda qual está em primeiro plano
/// (o prompt biométrico precisa de uma Activity visível).
/// </summary>
public abstract class KavraActivity : AvaloniaMainActivity
{
    public static KavraActivity? Current { get; private set; }

    private static bool _keepScreenOn;

    /// <summary>Mantém a tela ligada na Activity atual (e nas que vierem a seguir, até desligar).</summary>
    public static void SetKeepScreenOn(bool on)
    {
        _keepScreenOn = on;
        var activity = Current;
        activity?.RunOnUiThread(() => activity.ApplyKeepScreenOn());
    }

    private void ApplyKeepScreenOn()
    {
        if (_keepScreenOn) Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        else Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // FLAG_SECURE: bloqueia capturas/gravação de tela e esconde o conteúdo na lista de apps recentes.
        // Só em builds de Debug, e só se pedido explicitamente pelo adb
        // (am start ... --ez allow_screenshots true), dá para desligar para conferir o layout.
        var allowScreenshots = false;
#if DEBUG
        allowScreenshots = Intent?.GetBooleanExtra("allow_screenshots", false) == true;
#endif
        if (!allowScreenshots)
            Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        base.OnCreate(savedInstanceState);
    }

    protected override void OnResume()
    {
        base.OnResume();
        Current = this;
        ApplyKeepScreenOn();
    }

    protected override void OnPause()
    {
        if (Current == this) Current = null;
        base.OnPause();
    }
}
