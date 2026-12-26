using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Services;
using Kavra.Services.AutoType;
using Vault.Core;
using Vault.Core.AutoType;

namespace Kavra.ViewModels;

/// <summary>
/// Auto-type no desktop: digitar usuário/senha na janela em foco (botão na entrada ou atalho global).
/// Nada disso existe no Android (lá é o autofill do sistema).
/// </summary>
public partial class MainViewModel
{
    private AutoTypeService? _autoTypeService;
    private readonly CancellationTokenSource _autoTypeLifetime = new();

    private AutoTypePlatform? AutoTypePlatform => _services.AutoType;

    public bool AutoTypeAvailable => AutoTypePlatform is not null;

    /// <summary>Texto sobre o atalho global (para as configurações). Vazio se não houver.</summary>
    [ObservableProperty]
    public partial string? AutoTypeHotkeyInfo { get; set; }

    [ObservableProperty]
    public partial bool IsAutoTyping { get; set; }

    private AutoTypeService AutoType =>
        _autoTypeService ??= new AutoTypeService(_vaults, AutoTypePlatform!.Injector, _services.Time);

    // ---- Botão "Digitar" no detalhe ----------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task AutoTypeSelectedAsync() =>
        SelectedEntry is { } e && AutoTypeAvailable
            ? RunAutoTypeAsync(e, null, TimeSpan.FromSeconds(SelectedAutoTypeDelay.Value), announce: true)
            : Task.CompletedTask;

    private async Task RunAutoTypeAsync(EntryRef entry, string? windowTitle, TimeSpan delay, bool announce = false)
    {
        if (!AutoTypeAvailable || IsAutoTyping) return;
        IsAutoTyping = true;
        try
        {
            if (announce)
                StatusMessage = $"Vou digitar “{entry.Title}” em {Math.Max(1, (int)delay.TotalSeconds)} s: clique no campo de destino.";
            await AutoType.TypeAsync(entry, windowTitle, delay, _autoTypeLifetime.Token);
            StatusMessage = $"“{entry.Title}” digitada.";
        }
        catch (Exception ex) when (ex is AutoTypeSequenceException or AutoTypeUnavailableException
                                       or InvalidOperationException or KeyNotFoundException)
        {
            // Mensagens do auto-type não carregam dados da entrada (só nomes de comandos/campos).
            StatusMessage = ex.Message;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsAutoTyping = false;
        }
    }

    // ---- Atalho global ------------------------------------------------------------------------------

    public async Task StartAutoTypeHotkeyAsync()
    {
        var platform = AutoTypePlatform;
        if (platform?.Hotkey is not { } hotkey) return;
        hotkey.Pressed += () =>
        {
            // O título da janela precisa ser lido AGORA, antes de o app aparecer e tomar o foco.
            var title = platform.ActiveWindow?.GetActiveWindowTitle();
            Dispatcher.UIThread.Post(() => OnAutoTypeHotkey(title));
        };
        try
        {
            AutoTypeHotkeyInfo = await hotkey.StartAsync(_autoTypeLifetime.Token)
                ? $"Atalho global: {hotkey.Description}."
                : "Atalho global indisponível neste ambiente; use o botão “Digitar” na entrada.";
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Atalho acionado: digita direto se só uma entrada combina com a janela; senão deixa escolher.</summary>
    public void OnAutoTypeHotkey(string? windowTitle)
    {
        if (!HasVaults)
        {
            Ui?.ShowMainWindow();
            StatusMessage = "Desbloqueie um banco para usar o auto-type.";
            return;
        }

        var matches = windowTitle is null ? [] : _vaults.FindByWindow(windowTitle);
        if (matches.Count == 1)
        {
            _ = RunAutoTypeAsync(matches[0], windowTitle, TimeSpan.FromMilliseconds(300));
            return;
        }

        Ui?.ShowMainWindow();
        // Reaproveita o modo "escolher conta" do autofill: tocar numa entrada chama o retorno e sai do modo.
        BeginAutofillPicking(new AutofillTarget("outra janela", "", ""),
            picked: entry =>
            {
                // Some com o app para o foco voltar à janela de destino antes de digitar.
                Ui?.HideMainWindow();
                _ = RunAutoTypeAsync(entry, windowTitle, TimeSpan.FromMilliseconds(700));
            },
            cancelled: () => { });
    }

    public void DisposeAutoType()
    {
        _autoTypeLifetime.Cancel();
        if (AutoTypePlatform is { } p)
        {
            p.Hotkey?.Dispose();
            p.Injector.Dispose();
        }
    }

    // ---- Formulário: configuração por entrada --------------------------------------------------------

    [ObservableProperty]
    public partial bool EditAutoTypeEnabled { get; set; } = true;

    /// <summary>Sequência própria da entrada; vazia = a padrão.</summary>
    [ObservableProperty]
    public partial string EditAutoTypeSequence { get; set; } = "";

    /// <summary>Uma associação por linha: <c>título da janela | sequência</c> (sequência vazia = a da entrada).</summary>
    [ObservableProperty]
    public partial string EditAutoTypeWindows { get; set; } = "";

    public string AutoTypeDefaultHint => "Padrão: " + AutoTypeSequence.DefaultSequence;

    private void LoadEditAutoType(EntryRef? existing)
    {
        var s = existing is null ? AutoTypeSettings.Default : _vaults.GetAutoType(existing);
        EditAutoTypeEnabled = s.Enabled;
        EditAutoTypeSequence = s.Sequence;
        EditAutoTypeWindows = string.Join("\n", s.Associations.Select(a => a.Sequence.Length == 0 ? a.Window : $"{a.Window} | {a.Sequence}"));
    }

    /// <summary>Só envia a configuração onde o campo aparece (desktop): no Android a entrada fica como está.</summary>
    private AutoTypeSettings? BuildEditAutoType()
    {
        if (!AutoTypeAvailable) return null;
        var rules = new List<AutoTypeWindowRule>();
        foreach (var raw in EditAutoTypeWindows.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int bar = raw.IndexOf('|');
            rules.Add(bar < 0 ? new(raw, "") : new(raw[..bar].Trim(), raw[(bar + 1)..].Trim()));
        }
        return new AutoTypeSettings(EditAutoTypeEnabled, EditAutoTypeSequence.Trim(), rules);
    }
}
