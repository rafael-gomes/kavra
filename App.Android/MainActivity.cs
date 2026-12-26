using Android.App;
using Android.Content.PM;
using Android.Views;

namespace Kavra.Android;

[Activity(
    Label = "Kavra",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    // AdjustResize: o teclado encolhe a janela, então o botão "Desbloquear" fica visível acima dele.
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
                           | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public class MainActivity : KavraActivity
{
}
