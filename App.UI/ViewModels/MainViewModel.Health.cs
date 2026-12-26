using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Uma entrada com problemas na tela de saúde: título, onde está e o resumo dos problemas.</summary>
public sealed record HealthRow(EntryRef Entry, string Problems, bool IsBreached);

/// <summary>
/// "Saúde dos bancos": senhas vazias, fracas, repetidas e vencidas (análise local) e, só quando o usuário pede e
/// confirma o aviso, senhas vazadas (Have I Been Pwned, k-anonimato: só o prefixo do hash sai do aparelho).
/// Ver docs/saude-do-banco.md.
/// </summary>
public partial class MainViewModel
{
    private BreachReport? _healthBreaches;
    private CancellationTokenSource? _healthCts;

    [ObservableProperty]
    public partial bool IsHealthOpen { get; set; }

    /// <summary>Banco analisado; null = todos os bancos abertos.</summary>
    [ObservableProperty]
    public partial OpenVault? HealthVault { get; set; }

    [ObservableProperty]
    public partial string HealthTitle { get; set; } = "";

    [ObservableProperty]
    public partial string HealthSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool HealthHasIssues { get; set; }

    public ObservableCollection<HealthRow> HealthRows { get; } = [];

    // ---- Vazamentos ----

    /// <summary>Mostra o aviso de privacidade antes da primeira consulta.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingBreachCheck { get; set; }

    [ObservableProperty]
    public partial bool IsBreachChecking { get; set; }

    [ObservableProperty]
    public partial int BreachProgress { get; set; }

    [ObservableProperty]
    public partial string? BreachResult { get; set; }

    [ObservableProperty]
    public partial string? BreachError { get; set; }

    public bool HasSeveralVaults => Vaults.Count > 1;

    public bool BreachCheckAvailable => _services.Pwned is not null;
    public bool ShowBreachStartButton => BreachCheckAvailable && !IsConfirmingBreachCheck && !IsBreachChecking;

    public bool ShowHealthPage => !IsExpanded && IsHealthOpen;
    public bool ShowHealthDialog => IsExpanded && IsHealthOpen && !HasVaults; // com bancos, a saúde é uma aba do trilho

    partial void OnIsHealthOpenChanged(bool value)
    {
        SyncTabFromPages();
        NotifyNavigation();
    }
    partial void OnIsConfirmingBreachCheckChanged(bool value) => OnPropertyChanged(nameof(ShowBreachStartButton));
    partial void OnIsBreachCheckingChanged(bool value) => OnPropertyChanged(nameof(ShowBreachStartButton));

    // ---- Abrir / fechar ----

    /// <summary>Abre a saúde de um banco, ou de todos quando <paramref name="vault"/> é null.</summary>
    [RelayCommand]
    private async Task OpenHealth(OpenVault? vault)
    {
        ResetHealthState();
        HealthVault = vault;
        HealthTitle = vault is null ? "Todos os bancos" : vault.DisplayName;
        IsHealthOpen = true;
        await RefreshHealthAsync();
    }

    [RelayCommand]
    private void CloseHealth()
    {
        _healthCts?.Cancel();
        IsHealthOpen = false;
        ResetHealthState();
    }

    private void ResetHealthState()
    {
        _healthCts?.Cancel();
        _healthBreaches = null;
        HealthRows.Clear();
        HealthSummary = "";
        HealthHasIssues = false;
        IsConfirmingBreachCheck = false;
        IsBreachChecking = false;
        BreachProgress = 0;
        BreachResult = null;
        BreachError = null;
    }

    private async Task RefreshHealthAsync()
    {
        var id = HealthVault?.Id;
        var report = await Task.Run(() => _vaults.AnalyzeHealth(id));
        if (!IsHealthOpen) return; // fechou enquanto analisava

        var problems = new Dictionary<(Guid, string), (EntryRef Entry, List<(int Order, string Text)> Items, bool Breached)>();
        void Add(EntryRef entry, int order, string text, bool breached = false)
        {
            var key = (entry.VaultId, entry.EntryId);
            if (!problems.TryGetValue(key, out var p)) p = (entry, [], false);
            p.Items.Add((order, text));
            problems[key] = (p.Entry, p.Items, p.Breached || breached);
        }

        foreach (var f in _healthBreaches?.Findings ?? [])
            Add(f.Entry, 0, $"Senha vazada ({f.Count:N0} ocorrências)", breached: true);
        foreach (var i in report.Issues)
            switch (i.Kind)
            {
                case HealthIssueKind.EmptyPassword: Add(i.Entry, 1, "Sem senha"); break;
                case HealthIssueKind.Reused: Add(i.Entry, 2, $"Senha repetida em {i.ReuseCount} entradas"); break;
                case HealthIssueKind.Weak: Add(i.Entry, 3, "Senha fraca"); break;
                case HealthIssueKind.Expired: Add(i.Entry, 4, "Validade vencida"); break;
            }

        HealthRows.Clear();
        foreach (var p in problems.Values
                     .OrderBy(p => p.Items.Min(x => x.Order))
                     .ThenBy(p => p.Entry.Title, StringComparer.CurrentCultureIgnoreCase))
            HealthRows.Add(new HealthRow(p.Entry, string.Join(" · ", p.Items.OrderBy(x => x.Order).Select(x => x.Text)), p.Breached));

        HealthHasIssues = HealthRows.Count > 0;
        var checkedText = report.EntriesChecked == 1 ? "1 entrada verificada" : $"{report.EntriesChecked} entradas verificadas";
        HealthSummary = HealthRows.Count == 0
            ? $"{checkedText} · nenhum problema encontrado."
            : $"{checkedText} · {HealthRows.Count} com problemas.";
    }

    /// <summary>Toque numa linha: fecha a saúde e as configurações e mostra a entrada.</summary>
    [RelayCommand]
    private void OpenHealthEntry(HealthRow row)
    {
        CloseHealth();
        IsSettingsOpen = false;
        SelectedEntry = row.Entry;
    }

    // ---- Verificação de vazamentos ----

    [RelayCommand]
    private void AskBreachCheck()
    {
        BreachError = null;
        IsConfirmingBreachCheck = true;
    }

    [RelayCommand]
    private void CancelBreachCheck()
    {
        _healthCts?.Cancel();
        IsConfirmingBreachCheck = false;
    }

    [RelayCommand]
    private async Task RunBreachCheck()
    {
        if (_services.Pwned is not { } source || IsBreachChecking) return;
        IsConfirmingBreachCheck = false;
        IsBreachChecking = true;
        BreachProgress = 0;
        BreachError = null;
        BreachResult = null;
        var cts = _healthCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<int>(p => BreachProgress = p);
            var report = await _vaults.FindBreachedAsync(source, HealthVault?.Id, progress, cts.Token);
            if (!IsHealthOpen) return;
            _healthBreaches = report;
            BreachResult = report.Findings.Count == 0
                ? $"Nenhuma das {report.EntriesChecked} senhas apareceu em vazamentos conhecidos."
                : $"{report.Findings.Count} de {report.EntriesChecked} senhas apareceram em vazamentos conhecidos. Troque-as.";
            await RefreshHealthAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException)
        {
            BreachError = "Não foi possível consultar o serviço (sem conexão?). Nada foi enviado além dos prefixos já consultados; tente de novo.";
        }
        finally
        {
            IsBreachChecking = false;
        }
    }
}
