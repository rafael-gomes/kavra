using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Views.Autofill;
using Kavra.ViewModels;

namespace Kavra.Android.Autofill;

/// <summary>
/// Aberta pelo Android quando o usuário toca em "Desbloquear/Buscar no Kavra" na lista do autofill.
/// Mostra a interface normal (mesmo ViewModel) no modo "escolher conta": desbloqueia (biometria ou senha),
/// busca pelo site/app e, ao tocar numa entrada, devolve os valores ao app de origem.
/// </summary>
[Activity(
    Label = "Kavra",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ExcludeFromRecents = true,
    LaunchMode = LaunchMode.Multiple, // "standard": uma instância por pedido de autofill
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
                           | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public class AutofillAuthActivity : KavraActivity
{
    public const string ExtraUrl = "kavra.autofill.url";
    public const string ExtraLabel = "kavra.autofill.label";
    public const string ExtraSearch = "kavra.autofill.search";
    public const string ExtraAppLabel = "kavra.autofill.applabel";
    public const string ExtraUsernameId = "kavra.autofill.username";
    public const string ExtraPasswordId = "kavra.autofill.password";

    private bool _finishedByUs;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var intent = Intent!;
        var info = new AutofillRequestInfo(
            GetId(intent, ExtraUsernameId), GetId(intent, ExtraPasswordId),
            intent.GetStringExtra(ExtraUrl) ?? "", intent.GetStringExtra(ExtraLabel) ?? "",
            intent.GetStringExtra(ExtraSearch) ?? "", intent.GetStringExtra(ExtraAppLabel), "");

        var vm = Kavra.App.SharedViewModel;
        vm.EnforceAutoLock();
        vm.BeginAutofillPicking(new AutofillTarget(info.Label, info.SearchQuery, info.Url),
            picked: entry =>
            {
                var dataset = KavraAutofillService.DatasetFor(this, info, entry, vm);
                var reply = new Intent();
                reply.PutExtra(AutofillManager.ExtraAuthenticationResult, dataset);
                Finish(Result.Ok, reply);
            },
            cancelled: () => Finish(Result.Canceled, null));
    }

    private void Finish(Result result, Intent? data)
    {
        _finishedByUs = true;
        SetResult(result, data);
        Finish();
    }

    protected override void OnDestroy()
    {
        // Fechada pelo sistema/gesto sem escolher: sai do modo autofill sem chamar ninguém.
        if (!_finishedByUs) Kavra.App.SharedViewModel.AbortAutofill();
        base.OnDestroy();
    }

    private static AutofillId? GetId(Intent intent, string key) =>
#pragma warning disable CA1422, CS0618 // GetParcelableExtra(string, Class) só no 33+
        intent.GetParcelableExtra(key) as AutofillId;
#pragma warning restore CA1422, CS0618
}
