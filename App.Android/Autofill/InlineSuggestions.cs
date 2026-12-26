using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Service.Autofill;
using Android.Widget.Inline;
using AndroidX.AutoFill.Inline;
using AndroidX.AutoFill.Inline.V1;

namespace Kavra.Android.Autofill;

/// <summary>
/// Sugestões de autofill na faixa do teclado (Android 11+). O teclado informa quantas sugestões cabem e o
/// estilo de cada uma (<c>InlinePresentationSpec</c>); cada conta vira um <see cref="InlinePresentation"/> no
/// formato do androidx.autofill (v1). Qualquer falha aqui só tira a faixa do teclado: a lista normal do
/// autofill continua funcionando.
/// </summary>
internal sealed class InlineSuggestions
{
    private readonly Context _context;
    private readonly IList<InlinePresentationSpec> _specs;
    private readonly int _max;
    private int _used;

    private InlineSuggestions(Context context, IList<InlinePresentationSpec> specs, int max)
    {
        _context = context;
        _specs = specs;
        _max = max;
    }

    /// <summary>null se o teclado/sistema não pede sugestões inline (ou não suporta o formato v1).</summary>
    public static InlineSuggestions? From(FillRequest request, Context context)
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return null;
            var req = request.InlineSuggestionsRequest;
            var specs = req?.InlinePresentationSpecs;
            if (req is null || specs is null || specs.Count == 0 || req.MaxSuggestionCount <= 0) return null;
            return new InlineSuggestions(context, specs, req.MaxSuggestionCount);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Próxima sugestão (usa o estilo correspondente; o último serve para as que sobrarem). Null = sem espaço.</summary>
    public InlinePresentation? Next(string title, string subtitle)
    {
        try
        {
            if (_used >= _max) return null;
            var spec = _specs[Math.Min(_used, _specs.Count - 1)];
            // O teclado só entende o formato v1: confere se o estilo dele declara suporte.
            if (!UiVersions.GetVersions(spec.Style).Contains(UiVersions.InlineUiVersion1)) return null;

            // "Atribuição": o teclado mostra um ícone que abre isto (quem é o serviço). Abre o próprio app.
            var launch = _context.PackageManager!.GetLaunchIntentForPackage(_context.PackageName!) ?? new Intent();
            var attribution = PendingIntent.GetActivity(_context, 0, launch, PendingIntentFlags.Immutable)!;

            var built = InlineSuggestionUi.NewContentBuilder(attribution)!
                .SetTitle(title)!
                .SetSubtitle(subtitle)!
                .Build()!;
            var content = global::Android.Runtime.Extensions.JavaCast<UiVersions.IContent>(built)!;
            _used++;
            return new InlinePresentation(content.Slice!, spec, false);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
