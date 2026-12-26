using System;
using System.Linq;
using Android;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;
using Android.Service.Autofill;
using Android.Views.Autofill;
using Android.Widget;
using Vault.Core;

namespace Kavra.Android.Autofill;

/// <summary>
/// Serviço de preenchimento automático do Android. Sugere entradas de TODOS os bancos abertos
/// (diferente do "banco atual" do Keepass2Android). Bancos bloqueados ou nenhuma entrada que combine:
/// oferece "Desbloquear / Buscar no Kavra", que abre o app para escolher a conta.
///
/// Ativar: Configurações → Gerenciamento geral → Senhas e preenchimento automático → Serviço de
/// preenchimento automático → Kavra. No Chrome: Configurações → Serviços de preenchimento automático →
/// "Preencher automaticamente usando outro serviço".
/// </summary>
[Service(Label = "Kavra", Permission = Manifest.Permission.BindAutofillService, Exported = true)]
[IntentFilter(["android.service.autofill.AutofillService"])]
[MetaData("android.autofill", Resource = "@xml/autofill_service")]
public class KavraAutofillService : AutofillService
{
    public const int MaxSuggestions = 5;

    public override void OnFillRequest(FillRequest request, CancellationSignal cancellationSignal, FillCallback callback)
    {
        try
        {
            var structure = request.FillContexts?.LastOrDefault()?.Structure;
            var info = structure is null ? null : AutofillRequestReader.Read(structure, this);
            // Nunca preenche o próprio Kavra.
            if (info is null || info.Ids.Length == 0 || info.PackageName == PackageName)
            {
                callback.OnSuccess(null);
                return;
            }

            var vm = Kavra.App.SharedViewModel;
            vm.EnforceAutoLock(); // 5 min em segundo plano: bloqueia antes de sugerir qualquer coisa

            // Android 11+: o teclado pode mostrar as sugestões numa faixa acima dele (se o usuário deixou ligado).
            var inline = vm.InlineSuggestionsEnabled ? InlineSuggestions.From(request, this) : null;

            var response = new FillResponse.Builder();
            var count = 0;
            if (vm.HasVaults)
            {
                foreach (var entry in vm.FindForAutofill(info.Url, info.AppLabel).Take(MaxSuggestions))
                {
                    response.AddDataset(DatasetFor(this, info, entry, vm, inline?.Next(entry.Title,
                        $"{entry.UserName} · {entry.VaultName}")));
                    count++;
                }
            }

            // Sempre oferece abrir o app: para desbloquear ou escolher outra conta.
            var label = !vm.HasVaults ? "Desbloquear Kavra" : count == 0 ? "Buscar no Kavra" : "Outra conta…";
            response.AddDataset(AuthDataset(info, label, $"para {info.Label}", inline?.Next(label, $"para {info.Label}")));
            AddSaveInfo(response, info);
            callback.OnSuccess(response.Build());
        }
        catch (Exception)
        {
            // Nunca derrubar o app de origem; nada de detalhes no log (pode haver dado sensível).
            callback.OnSuccess(null);
        }
    }

    /// <summary>Pede ao Android para avisar o serviço quando o usuário enviar o formulário de login.</summary>
    private static void AddSaveInfo(FillResponse.Builder response, AutofillRequestInfo info)
    {
        if (info.PasswordId is not { } passwordId) return;
        var type = SaveDataType.Password | (info.UsernameId is not null ? SaveDataType.Username : 0);
        var save = new SaveInfo.Builder(type, [passwordId]);
        if (info.UsernameId is { } u) save.SetOptionalIds([u]);
        // Páginas de login de uma tela só (SPA) somem em vez de "enviar": também conta como envio.
        save.SetFlags(SaveFlags.SaveOnAllViewsInvisible);
        response.SetSaveInfo(save.Build());
    }

    /// <summary>
    /// O usuário entrou num site/app: abre o app (AutofillSaveActivity) para confirmar e gravar a senha.
    /// O segredo não vai em extras do Intent: fica num campo estático e é consumido pela Activity.
    /// </summary>
    public override void OnSaveRequest(SaveRequest request, SaveCallback callback)
    {
        try
        {
            var structure = request.FillContexts?.LastOrDefault()?.Structure;
            var saved = structure is null ? null : AutofillRequestReader.ReadSaved(structure, this);
            var package = structure?.ActivityComponent?.PackageName;
            if (saved is null || package == PackageName || !OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                callback.OnSuccess();
                return;
            }

            AutofillSaveActivity.Pending = saved;
            var intent = new Intent(this, typeof(AutofillSaveActivity));
            var pending = PendingIntent.GetActivity(this, Random.Shared.Next(), intent,
                PendingIntentFlags.CancelCurrent | PendingIntentFlags.Immutable)!;
            callback.OnSuccess(pending.IntentSender);
        }
        catch (Exception)
        {
            callback.OnSuccess(); // nunca derrubar o app de origem; nada de detalhes no log
        }
    }

    /// <summary>Sugestão que preenche direto, sem abrir o app.</summary>
    internal static Dataset DatasetFor(Context ctx, AutofillRequestInfo info, EntryRef entry,
        Kavra.ViewModels.MainViewModel vm, InlinePresentation? inlinePresentation = null)
    {
        var view = Presentation(ctx, entry.Title, $"{entry.UserName} · {entry.VaultName}");
#pragma warning disable CA1422, CS0618 // API com Presentation por campo: obsoleta no 33+, mas funciona e cobre o Android 8+
        var builder = new Dataset.Builder(view);
        if (info.UsernameId is { } u)
            builder.SetValue(u, AutofillValue.ForText(entry.UserName), view);
        if (info.PasswordId is { } p)
            builder.SetValue(p, AutofillValue.ForText(vm.ReadEntryField(entry, "Password")), view);
        if (inlinePresentation is not null && OperatingSystem.IsAndroidVersionAtLeast(30))
            builder.SetInlinePresentation(inlinePresentation);
#pragma warning restore CA1422, CS0618
        return builder.Build();
    }

    /// <summary>Item que abre o app (AutofillAuthActivity) para desbloquear e escolher a conta.</summary>
    private Dataset AuthDataset(AutofillRequestInfo info, string title, string subtitle,
        InlinePresentation? inlinePresentation = null)
    {
        var intent = new Intent(this, typeof(AutofillAuthActivity));
        intent.PutExtra(AutofillAuthActivity.ExtraUrl, info.Url);
        intent.PutExtra(AutofillAuthActivity.ExtraLabel, info.Label);
        intent.PutExtra(AutofillAuthActivity.ExtraSearch, info.SearchQuery);
        intent.PutExtra(AutofillAuthActivity.ExtraAppLabel, info.AppLabel);
        if (info.UsernameId is { } u) intent.PutExtra(AutofillAuthActivity.ExtraUsernameId, u);
        if (info.PasswordId is { } p) intent.PutExtra(AutofillAuthActivity.ExtraPasswordId, p);

        // Mutable (Android 12+ exige declarar): o Android acrescenta extras (AssistStructure) ao abrir a Activity.
        var flags = PendingIntentFlags.CancelCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) flags |= PendingIntentFlags.Mutable;
        var pending = PendingIntent.GetActivity(this, Random.Shared.Next(), intent, flags)!;

        var view = Presentation(this, title, subtitle);
#pragma warning disable CA1422, CS0618
        var builder = new Dataset.Builder(view);
        foreach (var id in info.Ids) builder.SetValue(id, null, view);
        if (inlinePresentation is not null && OperatingSystem.IsAndroidVersionAtLeast(30))
            builder.SetInlinePresentation(inlinePresentation);
#pragma warning restore CA1422, CS0618
        builder.SetAuthentication(pending.IntentSender);
        return builder.Build();
    }

    private static RemoteViews Presentation(Context ctx, string title, string subtitle)
    {
        var view = new RemoteViews(ctx.PackageName, Resource.Layout.autofill_item);
        view.SetTextViewText(Resource.Id.autofill_title, title);
        view.SetTextViewText(Resource.Id.autofill_subtitle, subtitle);
        return view;
    }
}
