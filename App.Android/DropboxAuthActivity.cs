using Android.App;
using Android.Content;
using Android.OS;

namespace Kavra.Android;

/// <summary>
/// Recebe db-&lt;APP_KEY&gt;://oauth2redirect?code=...&amp;state=... vindo do navegador, repassa ao
/// <see cref="OAuthRedirectBroker"/> e traz o app de volta para a frente. Só existe no manifesto
/// quando o build foi feito com DropboxAndroidRedirect=true (redirect cadastrado no Dropbox).
/// </summary>
[Activity(NoHistory = true, Exported = true, LaunchMode = global::Android.Content.PM.LaunchMode.SingleTask,
    Theme = "@style/MyTheme.NoActionBar")]
[IntentFilter([Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = DropboxBuildConfig.RedirectScheme, DataHost = "oauth2redirect")]
public class DropboxAuthActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (Intent?.DataString is { } data && System.Uri.TryCreate(data, System.UriKind.Absolute, out var uri))
            OAuthRedirectBroker.Deliver(uri);

        var main = new Intent(this, typeof(MainActivity));
        main.AddFlags(ActivityFlags.ReorderToFront | ActivityFlags.SingleTop);
        StartActivity(main);
        Finish();
    }
}
