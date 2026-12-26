using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Services;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>Alvo do autofill: o que mostrar ("github.com", "Nubank") e o texto inicial da busca.</summary>
/// <param name="Url">https://dominio ou androidapp://pacote do formulário (vazio = não associar).</param>
public sealed record AutofillTarget(string Label, string SearchQuery, string Url = "");

/// <summary>
/// Biometria (desbloqueio rápido), bloqueio automático por inatividade e o modo "escolher conta para
/// preencher" usado pelo serviço de autofill do Android.
/// </summary>
public partial class MainViewModel
{
    // ---- Biometria ----------------------------------------------------------------------------

    private IQuickUnlock? QuickUnlock => _services.QuickUnlock;

    public bool QuickUnlockAvailable => QuickUnlock?.State == QuickUnlockState.Available;

    /// <summary>O aparelho tem biometria, mas nada cadastrado (mostra dica).</summary>
    public bool QuickUnlockNeedsSetup => QuickUnlock?.State == QuickUnlockState.NotEnrolled;

    /// <summary>Marcado no formulário: depois de abrir com a senha, guarda para biometria.</summary>
    [ObservableProperty]
    public partial bool RememberWithBiometrics { get; set; } = true;

    /// <summary>Só biometria forte (digital). Padrão: digital ou rosto, o que estiver cadastrado.</summary>
    [ObservableProperty]
    public partial bool BiometricsStrongOnly { get; set; }

    /// <summary>Chaves ("provedor:caminho") com biometria; trocado por inteiro para a tela atualizar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlockAllWithBiometrics))]
    public partial IReadOnlySet<string> BiometricKeys { get; set; } = new HashSet<string>();

    public static string VaultKey(string providerId, string path) => $"{providerId}:{path}";

    private string? CurrentTargetKey =>
        string.IsNullOrWhiteSpace(CurrentOpenPath) ? null : VaultKey(CurrentProvider.ProviderId, CurrentOpenPath.Trim());

    public bool CurrentTargetHasBiometrics =>
        CurrentTargetKey is { } k && QuickUnlockAvailable && BiometricKeys.Contains(k);

    /// <summary>Mostra "Lembrar com biometria" só quando ainda não está cadastrado para este banco.</summary>
    public bool ShowRememberBiometrics => QuickUnlockAvailable && !CurrentTargetHasBiometrics;

    private void RefreshBiometricKeys()
    {
        if (QuickUnlock is not { } qu)
        {
            BiometricKeys = new HashSet<string>();
            return;
        }
        BiometricKeys = RecentVaults.Select(r => VaultKey(r.ProviderId, r.Path)).Where(qu.IsEnrolled).ToHashSet();
        NotifyBiometricTarget();
    }

    private void NotifyBiometricTarget()
    {
        OnPropertyChanged(nameof(CurrentTargetHasBiometrics));
        OnPropertyChanged(nameof(ShowRememberBiometrics));
        UnlockWithBiometricsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Recentes com biometria que ainda não estão abertos.</summary>
    private List<RecentVault> BiometricRecentsNotOpen() => RecentVaults
        .Where(r => BiometricKeys.Contains(VaultKey(r.ProviderId, r.Path)))
        .Where(r => !Vaults.Any(v => v.Location.Provider.ProviderId == r.ProviderId && v.Location.Path == r.Path))
        .ToList();

    public bool CanUnlockAllWithBiometrics => QuickUnlockAvailable && BiometricRecentsNotOpen().Count > 0;

    public string UnlockAllWithBiometricsLabel => BiometricRecentsNotOpen().Count switch
    {
        <= 1 => "Desbloquear com biometria",
        var n => $"Desbloquear {n} bancos com biometria",
    };

    private bool _openingWithBiometrics;

    [RelayCommand(CanExecute = nameof(CurrentTargetHasBiometrics))]
    private async Task UnlockWithBiometrics()
    {
        if (QuickUnlock is not { } qu || CurrentTargetKey is not { } key) return;
        var result = await qu.UnlockAsync([key], $"Desbloquear {OpenDisplayName}".Trim());
        if (HandleInvalidated(result)) return;
        if (!result.Passwords.TryGetValue(key, out var password)) return; // cancelou: segue com a senha digitada
        await OpenWithStoredPasswordAsync(key, password);
    }

    /// <summary>Um único prompt biométrico abre todos os recentes cadastrados.</summary>
    [RelayCommand]
    private async Task UnlockAllWithBiometrics()
    {
        if (QuickUnlock is not { } qu) return;
        var targets = BiometricRecentsNotOpen();
        if (targets.Count == 0) return;
        var result = await qu.UnlockAsync(targets.Select(r => VaultKey(r.ProviderId, r.Path)).ToList(),
            targets.Count == 1 ? $"Desbloquear {targets[0].DisplayName}" : $"Desbloquear {targets.Count} bancos");
        HandleInvalidated(result);

        var opened = 0;
        _unlockingAll = true;
        try
        {
        foreach (var recent in targets)
        {
            var key = VaultKey(recent.ProviderId, recent.Path);
            if (!result.Passwords.TryGetValue(key, out var password)) continue;
            OpenRecent(recent, requestBiometrics: false);
            await OpenWithStoredPasswordAsync(key, password);
            if (OpenError is null) opened++;
            else break; // mostra o erro no formulário deste banco
        }
        }
        finally
        {
            _unlockingAll = false;
        }
        TryStartPendingSave();
        if (opened > 1) StatusMessage = $"{opened} bancos desbloqueados.";
        OnPropertyChanged(nameof(CanUnlockAllWithBiometrics));
        OnPropertyChanged(nameof(UnlockAllWithBiometricsLabel));
    }

    private async Task OpenWithStoredPasswordAsync(string key, string password)
    {
        OpenPassword = password;
        _openingWithBiometrics = true;
        try
        {
            await OpenVaultCommand.ExecuteAsync(null);
        }
        finally
        {
            _openingWithBiometrics = false;
        }
        if (OpenError == "Senha ou keyfile incorretos.")
        {
            // A senha mudou em outro dispositivo: a guardada não serve mais.
            QuickUnlock?.Remove(key);
            RefreshBiometricKeys();
            OpenError = "A senha deste banco mudou. Digite a senha nova para cadastrar a biometria de novo.";
        }
    }

    private bool HandleInvalidated(QuickUnlockResult result)
    {
        if (result.Invalidated.Count == 0) return false;
        foreach (var k in result.Invalidated) QuickUnlock?.Remove(k);
        RefreshBiometricKeys();
        OpenError = "A biometria do aparelho mudou (nova digital/rosto). Por segurança, digite a senha uma vez para cadastrar de novo.";
        return true;
    }

    /// <summary>Depois de abrir com a senha digitada: cadastra a biometria, se pedido.</summary>
    private async Task AfterOpenedAsync(OpenVault vault, string typedPassword)
    {
        if (_openingWithBiometrics || !RememberWithBiometrics || QuickUnlock is not { } qu || !QuickUnlockAvailable)
            return;
        var key = VaultKey(vault.Location.Provider.ProviderId, vault.Location.Path);
        if (qu.IsEnrolled(key)) return;
        if (await qu.EnrollAsync(key, typedPassword, BiometricsStrongOnly))
        {
            RefreshBiometricKeys();
            StatusMessage = $"{StatusMessage} Da próxima vez, use a biometria.";
        }
    }


    // ---- Bloqueio automático por inatividade ---------------------------------------------------

    /// <summary>Tempo em segundo plano até bloquear tudo (spec 4.1).</summary>
    public TimeSpan AutoLockAfter { get; set; } = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _backgroundSince;

    public void OnAppDeactivated() => _backgroundSince ??= _services.Time.GetUtcNow();

    /// <summary>
    /// O app voltou ao primeiro plano. As Views refazem o layout inteiro: no Android o desenho para em segundo plano,
    /// e mudanças feitas nesse tempo (bloqueio automático, sincronização, lista de entradas) podiam deixar a lista
    /// "quebrada", com itens sobrepostos, até a próxima interação.
    /// </summary>
    public event EventHandler? ResumedFromBackground;

    public void NotifyResumedFromBackground() => ResumedFromBackground?.Invoke(this, EventArgs.Empty);

    /// <summary>Voltou ao primeiro plano: bloqueia se passou do tempo e zera o contador.</summary>
    public void OnAppActivatedForeground()
    {
        var locked = EnforceAutoLock();
        _backgroundSince = null;
        if (!locked) _ = SyncPendingAsync(); // voltou o app: tenta enviar o que ficou offline
    }

    /// <summary>Bloqueia se ficou tempo demais em segundo plano. Retorna true se bloqueou.</summary>
    public bool EnforceAutoLock()
    {
        if (_backgroundSince is not { } since || !HasVaults) return false;
        if (_services.Time.GetUtcNow() - since < AutoLockAfter) return false;
        _backgroundSince = null;
        _ = LockAllCommand.ExecuteAsync(null);
        StatusMessage = "Bancos bloqueados por inatividade.";
        return true;
    }

    // ---- Autofill: escolher a conta para preencher --------------------------------------------

    private Action<EntryRef>? _autofillPicked;
    private Action? _autofillCancelled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutofillPicking), nameof(AutofillBanner), nameof(CanRememberAutofillChoice),
        nameof(AutofillRememberLabel), nameof(CanAddEntry))]
    public partial AutofillTarget? AutofillPicking { get; set; }

    public bool IsAutofillPicking => AutofillPicking is not null;

    /// <summary>Lembrar a conta escolhida para este app/site (associa o endereço à entrada).</summary>
    [ObservableProperty]
    public partial bool AutofillRememberChoice { get; set; } = true;

    public bool CanRememberAutofillChoice => AutofillPicking is { Url.Length: > 0 };

    public string AutofillRememberLabel => AutofillPicking is { } t ? $"Lembrar esta conta para {t.Label}" : "";

    public string AutofillBanner => AutofillPicking is { } t ? $"Toque na conta para preencher em {t.Label}" : "";

    /// <summary>
    /// Entra no modo de escolha (chamado pela Activity de autofill). Se nenhum banco está aberto e há
    /// biometria cadastrada, já pede a biometria.
    /// </summary>
    public void BeginAutofillPicking(AutofillTarget target, Action<EntryRef> picked, Action cancelled)
    {
        _autofillPicked = picked;
        _autofillCancelled = cancelled;
        AutofillRememberChoice = true;
        GroupFilter = null; // escolher conta olha todos os grupos
        AutofillPicking = target;
        SelectedEntry = null;
        IsVaultsPageOpen = false;
        SearchText = target.SearchQuery;
        if (!HasVaults && CanUnlockAllWithBiometrics) _ = UnlockAllWithBiometricsCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void CancelAutofill()
    {
        var cancelled = _autofillCancelled;
        EndAutofill();
        cancelled?.Invoke();
    }

    /// <summary>Encerra o modo autofill sem avisar ninguém (a Activity de autofill foi fechada).</summary>
    public void AbortAutofill() => EndAutofill();

    /// <summary>
    /// Entradas sugeridas direto no teclado/lista do autofill: por endereço (site ou androidapp://pacote)
    /// em todos os bancos abertos; para apps sem endereço salvo, pelo nome do app no título.
    /// </summary>
    public IReadOnlyList<EntryRef> FindForAutofill(string url, string? appLabel)
    {
        var byUrl = _vaults.FindByUrl(url);
        if (byUrl.Count > 0 || string.IsNullOrWhiteSpace(appLabel)) return byUrl;
        return _vaults.Search(appLabel)
            .Where(e => e.Title.Contains(appLabel, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
    }

    public string ReadEntryField(EntryRef entry, string field) => _vaults.ReadField(entry, field);

    private void EndAutofill()
    {
        _autofillPicked = null;
        _autofillCancelled = null;
        AutofillPicking = null;
        SearchText = "";
    }

    /// <summary>Tocar numa entrada no modo autofill escolhe a conta em vez de abrir o detalhe.</summary>
    private bool TryPickForAutofill(EntryRef? entry)
    {
        if (entry is null || _autofillPicked is not { } picked) return false;
        var target = AutofillPicking;
        var remember = AutofillRememberChoice;
        EndAutofill();
        if (remember && target is { Url.Length: > 0 }) RememberAutofillChoice(entry, target);
        picked(entry);
        return true;
    }

    /// <summary>
    /// A conta escolhida passa a ser sugerida direto neste app/site. A gravação roda em segundo plano para
    /// não atrasar o preenchimento; se falhar, a alteração fica pendente para a próxima gravação.
    /// </summary>
    private void RememberAutofillChoice(EntryRef entry, AutofillTarget target)
    {
        if (!_vaults.AssociateUrl(entry, target.Url)) return; // já estava associado
        StatusMessage = $"“{entry.Title}” associada a {target.Label}.";
        _ = SaveQuietlyAsync(entry.VaultId);
    }

    private async Task SaveQuietlyAsync(Guid vaultId)
    {
        // Banco fechado ou sem rede: a mudança continua em memória/cópia offline e vai na próxima gravação.
        await SaveVaultAsync(vaultId);
    }
}
