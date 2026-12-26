using System;
using System.Collections.Generic;
using System.Linq;
using Android.App.Assist;
using Android.Content;
using Android.Content.PM;
using Android.Views;
using Android.Views.Autofill;
using Vault.Core.Autofill;

namespace Kavra.Android.Autofill;

/// <summary>Formulário de login encontrado na tela de outro app e para onde ele aponta.</summary>
/// <param name="Url">https://dominio (navegador) ou androidapp://pacote (app nativo).</param>
/// <param name="Label">Texto mostrado ao usuário: o domínio ou o nome do app.</param>
/// <param name="SearchQuery">Busca inicial ao escolher manualmente.</param>
/// <param name="AppLabel">Nome do app (só para apps nativos), para achar entradas pelo título.</param>
public sealed record AutofillRequestInfo(
    AutofillId? UsernameId, AutofillId? PasswordId, string Url, string Label, string SearchQuery,
    string? AppLabel, string PackageName)
{
    public AutofillId[] Ids => new[] { UsernameId, PasswordId }.OfType<AutofillId>().ToArray();
}

/// <summary>Credencial digitada pelo usuário, capturada para "salvar senha".</summary>
public sealed record SaveCandidateInfo(string Url, string Label, string UserName, string Password);

/// <summary>
/// Lê o AssistStructure (a "árvore" da tela que o Android entrega ao serviço de autofill) e usa o
/// <see cref="FieldClassifier"/> para achar os campos de usuário e senha.
/// </summary>
public static class AutofillRequestReader
{
    public static AutofillRequestInfo? Read(AssistStructure structure, Context context)
    {
        var fields = new List<FormField>();
        string? webDomain = null, webScheme = null;
        for (var i = 0; i < structure.WindowNodeCount; i++)
        {
            if (structure.GetWindowNodeAt(i)?.RootViewNode is { } root)
                Walk(root, fields, ref webDomain, ref webScheme);
        }

        var form = FieldClassifier.Parse(fields);
        if (!form.IsLoginForm) return null;

        var package = structure.ActivityComponent?.PackageName ?? "";
        string url, label, search;
        string? appLabel = null;
        if (!string.IsNullOrEmpty(webDomain))
        {
            // Site aberto num navegador (ou WebView): o domínio vem do próprio Android.
            url = $"{(string.IsNullOrEmpty(webScheme) ? "https" : webScheme)}://{webDomain}";
            label = webDomain;
            search = StripCommonPrefixes(webDomain);
        }
        else
        {
            url = $"androidapp://{package}";
            appLabel = AppLabel(context, package);
            label = appLabel ?? package;
            search = appLabel ?? package;
        }
        return new AutofillRequestInfo(form.Username?.Id as AutofillId, form.Password?.Id as AutofillId,
            url, label, search, appLabel, package);
    }

    /// <summary>
    /// Depois do login (SaveRequest): lê os valores digitados nos campos de usuário e senha.
    /// Devolve null se não há senha para salvar.
    /// </summary>
    public static SaveCandidateInfo? ReadSaved(AssistStructure structure, Context context)
    {
        var info = Read(structure, context);
        if (info?.PasswordId is not { } passwordId) return null;

        var values = new Dictionary<AutofillId, string>();
        for (var i = 0; i < structure.WindowNodeCount; i++)
        {
            if (structure.GetWindowNodeAt(i)?.RootViewNode is { } root) CollectValues(root, values);
        }
        var password = values.GetValueOrDefault(passwordId, "");
        if (password.Length == 0) return null;
        var user = info.UsernameId is { } u ? values.GetValueOrDefault(u, "") : "";
        return new SaveCandidateInfo(info.Url, info.Label, user, password);
    }

    private static void CollectValues(AssistStructure.ViewNode node, Dictionary<AutofillId, string> values)
    {
        if (node.AutofillId is { } id && node.AutofillValue is { IsText: true } v && v.TextValue?.ToString() is { } text)
            values[id] = text;
        for (var i = 0; i < node.ChildCount; i++)
        {
            if (node.GetChildAt(i) is { } child) CollectValues(child, values);
        }
    }

    private static void Walk(AssistStructure.ViewNode node, List<FormField> fields, ref string? webDomain,
        ref string? webScheme)
    {
        if (string.IsNullOrEmpty(webDomain) && !string.IsNullOrEmpty(node.WebDomain))
        {
            webDomain = node.WebDomain;
            webScheme = OperatingSystem.IsAndroidVersionAtLeast(28) ? node.WebScheme : null;
        }

        if (node.AutofillId is { } id && node.AutofillType == AutofillType.Text && node.Visibility == ViewStates.Visible)
        {
            Dictionary<string, string>? attrs = null;
            string? htmlType = null;
            if (node.HtmlInfo is { } html)
            {
                attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in html.Attributes ?? [])
                {
                    if (pair.First?.ToString() is { } k && pair.Second?.ToString() is { } v) attrs[k] = v;
                }
                if (string.Equals(html.Tag, "input", StringComparison.OrdinalIgnoreCase))
                    htmlType = attrs.GetValueOrDefault("type", "text");
            }
            fields.Add(new FormField(id, node.GetAutofillHints() ?? [], (int)node.InputType, htmlType, attrs,
                node.IdEntry, node.Hint, node.IsFocused));
        }

        for (var i = 0; i < node.ChildCount; i++)
        {
            if (node.GetChildAt(i) is { } child) Walk(child, fields, ref webDomain, ref webScheme);
        }
    }

    private static string StripCommonPrefixes(string domain)
    {
        foreach (var p in new[] { "www.", "m.", "mobile.", "login.", "accounts.", "auth.", "signin." })
        {
            if (domain.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return domain[p.Length..];
        }
        return domain;
    }

    private static string? AppLabel(Context context, string package)
    {
        try
        {
            var pm = context.PackageManager!;
            var info = pm.GetApplicationInfo(package, PackageInfoFlags.MetaData);
            return pm.GetApplicationLabel(info)?.ToString();
        }
        catch (PackageManager.NameNotFoundException)
        {
            return null; // Android 11+: sem <queries> o app pode não "enxergar" outros pacotes
        }
    }
}
