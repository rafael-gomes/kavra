using System;
using System.Linq;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>Credencial capturada pelo autofill do Android depois que o usuário entrou num site/app.</summary>
/// <param name="Url">https://dominio ou androidapp://pacote.</param>
/// <param name="Label">Nome legível: domínio ou nome do app (vira o título sugerido).</param>
public sealed record SaveCandidate(string Url, string Label, string UserName, string Password);

/// <summary>
/// "Salvar senha" do autofill: depois de um login, o Android avisa o serviço, que abre o app neste modo.
/// Desbloqueia (se preciso) e abre o formulário de entrada já preenchido — como nova entrada, ou como
/// atualização da senha se já existe uma entrada do mesmo site/app com o mesmo usuário.
/// </summary>
public partial class MainViewModel
{
    private SaveCandidate? _pendingSave;
    private Action<bool>? _saveDone;
    private bool _unlockingAll;

    public bool IsSavingFromAutofill => _pendingSave is not null;

    /// <summary>Entra no modo "salvar senha". <paramref name="done"/> recebe true se gravou, false se cancelou.</summary>
    public void BeginSaveFromAutofill(SaveCandidate candidate, Action<bool> done)
    {
        _pendingSave = candidate;
        _saveDone = done;
        SelectedEntry = null;
        IsVaultsPageOpen = false;
        if (HasVaults) TryStartPendingSave();
        else if (CanUnlockAllWithBiometrics) _ = UnlockAllWithBiometricsCommand.ExecuteAsync(null);
        // Sem biometria: o app mostra a tela de bancos/desbloqueio e TryStartPendingSave roda ao abrir um banco.
    }

    /// <summary>Sai do modo sem chamar ninguém (a Activity foi fechada pelo sistema).</summary>
    public void AbortSaveFromAutofill()
    {
        bool editing = IsSavingFromAutofill && IsEditing;
        _pendingSave = null;
        _saveDone = null;
        if (editing) EndEdit();
    }

    private void TryStartPendingSave()
    {
        if (_pendingSave is not { } c || !HasVaults || IsEditing || IsOpenFormVisible || _unlockingAll) return;

        // Já existe entrada deste site/app com este usuário?
        var existing = _vaults.FindByUrl(c.Url)
            .FirstOrDefault(e => string.Equals(e.UserName, c.UserName, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            if (_vaults.ReadField(existing, "Password") == c.Password)
            {
                StatusMessage = $"A senha de “{existing.Title}” já está salva.";
                FinishSave(false);
                return;
            }
            _editingEntry = existing;
            IsNewEntry = false;
            EditVault = Vaults.FirstOrDefault(v => v.Id == existing.VaultId);
            BeginEdit(existing.Title, existing.UserName, c.Password, existing.Url,
                _vaults.ReadField(existing, "Notes"), _vaults.GetExtraUrls(existing));
            StatusMessage = $"Confirme para atualizar a senha de “{existing.Title}”.";
            return;
        }

        _editingEntry = null;
        IsNewEntry = true;
        EditVault = Vaults.FirstOrDefault(v => v.Id == SelectedVaultFilter?.VaultId) ?? Vaults.FirstOrDefault();
        BeginEdit(c.Label, c.UserName, c.Password, c.Url, "");
    }

    /// <summary>Chamado quando o formulário fecha (salvou ou cancelou) durante o modo "salvar senha".</summary>
    private void FinishSave(bool saved)
    {
        var done = _saveDone;
        _pendingSave = null;
        _saveDone = null;
        done?.Invoke(saved);
    }
}
