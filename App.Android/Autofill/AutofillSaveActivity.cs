using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Kavra.ViewModels;

namespace Kavra.Android.Autofill;

/// <summary>
/// Aberta pelo Android depois que o usuário entrou num site/app ("Salvar senha?"). Mostra a interface normal
/// no modo "salvar senha": desbloqueia (biometria ou senha) e abre o formulário já preenchido, como entrada
/// nova ou como atualização da senha de uma entrada existente. Salvar ou voltar fecha a Activity.
/// </summary>
[Activity(
    Label = "Salvar senha",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ExcludeFromRecents = true,
    LaunchMode = LaunchMode.Multiple,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
                           | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public class AutofillSaveActivity : KavraActivity
{
    /// <summary>Credencial a salvar, entregue pelo serviço no mesmo processo (nunca em extras do Intent).</summary>
    internal static SaveCandidateInfo? Pending { get; set; }

    private bool _finishedByUs;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var pending = Pending;
        Pending = null;
        if (pending is null)
        {
            // Processo reiniciado ou Activity recriada: não há mais o que salvar.
            _finishedByUs = true;
            Finish();
            return;
        }

        var vm = Kavra.App.SharedViewModel;
        vm.EnforceAutoLock();
        vm.BeginSaveFromAutofill(new SaveCandidate(pending.Url, pending.Label, pending.UserName, pending.Password),
            done: _ =>
            {
                _finishedByUs = true;
                Finish();
            });
    }

    protected override void OnDestroy()
    {
        if (!_finishedByUs) Kavra.App.SharedViewModel.AbortSaveFromAutofill();
        base.OnDestroy();
    }
}
