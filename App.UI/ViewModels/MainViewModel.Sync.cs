using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>Resultado de gravar um banco, pronto para virar mensagem na tela.</summary>
public readonly record struct SaveReport(SaveOutcome Outcome, string? Error, bool NeedsReconnect = false)
{
    public bool Failed => Error is not null;

    /// <summary>Texto a acrescentar à mensagem de sucesso ("" quando gravou normalmente).</summary>
    public string Suffix => Error is not null
        ? $" Não foi possível gravar: {Error}"
        : Outcome == SaveOutcome.SavedOffline && NeedsReconnect
            ? " O Dropbox precisa ser reconectado: guardado neste aparelho, será enviado depois de reconectar."
        : Outcome == SaveOutcome.SavedOffline ? " Sem conexão: guardado neste aparelho, será enviado depois." : "";
}

/// <summary>Gravar e sincronizar bancos, com o cache offline (sem conexão, guarda no aparelho e envia depois).</summary>
public partial class MainViewModel
{
    /// <summary>Grava o banco sem lançar exceção: erros viram texto em <see cref="SaveReport.Error"/>.</summary>
    private async Task<SaveReport> SaveVaultAsync(Guid vaultId)
    {
        try
        {
            var outcome = await _vaults.SaveAsync(vaultId);
            return new SaveReport(outcome, null, Vaults.FirstOrDefault(v => v.Id == vaultId)?.NeedsReconnect == true);
        }
        catch (StorageAuthRequiredException ex)
        {
            // Sem cópia offline para guardar (cache desligado): a alteração continua em memória.
            DropboxConnected = false;
            return new SaveReport(SaveOutcome.NothingToDo, ex.Message, NeedsReconnect: true);
        }
        catch (Exception ex) when (ex is StorageException or VaultAuthenticationException or InvalidOperationException
                                       or KeyNotFoundException or System.IO.IOException)
        {
            // A alteração continua em memória; o usuário pode tentar de novo.
            return new SaveReport(SaveOutcome.NothingToDo, ex.Message);
        }
    }

    /// <summary>
    /// <see cref="SaveVaultAsync"/> com o aviso de trabalho em andamento (barra de progresso) enquanto grava.
    /// Dentro de outro trabalho com aviso, troca o texto e depois devolve o anterior.
    /// </summary>
    private async Task<SaveReport> SaveVaultWithProgressAsync(Guid vaultId, string message)
    {
        var previous = WorkingMessage;
        WorkingMessage = message;
        try
        {
            return await SaveVaultAsync(vaultId);
        }
        finally
        {
            WorkingMessage = previous;
        }
    }

    /// <summary>Botão "Sincronizar" do banco: tenta enviar as alterações guardadas e buscar as novidades.</summary>
    [RelayCommand]
    private async Task SyncVault(OpenVault vault)
    {
        var report = await SaveVaultWithProgressAsync(vault.Id, $"Sincronizando “{vault.DisplayName}”…");
        RefreshEntries();
        RebuildGroupTreeKeepingEdits();
        StatusMessage = report.Failed ? $"Não foi possível sincronizar: {report.Error}"
            : vault.NeedsReconnect ? "O Dropbox precisa ser reconectado. Tudo continua guardado neste aparelho."
            : vault.IsOffline ? "Ainda sem conexão. Tudo continua guardado neste aparelho."
            : $"“{vault.DisplayName}” sincronizado.";
    }

    /// <summary>
    /// Sincroniza todos os bancos (Dropbox, documentos do Android, arquivo local numa pasta sincronizada) ao voltar ao primeiro plano e depois de abrir:
    /// envia o que ficou offline e busca o que outro dispositivo gravou. Silencioso quando nada mudou ou continua
    /// sem conexão.
    /// </summary>
    public Task SyncPendingAsync()
    {
        if (_syncingAll)
        {
            // O foco vai e volta com frequência: uma rodada por vez. Mas o pedido não se perde: a rodada atual pode ter
            // começado sem rede, então outra vem logo depois (uma só, por mais pedidos que cheguem). Quem aguarda espera as duas.
            _syncAgain = true;
            return _syncRun;
        }
        return _syncRun = RunSyncAsync();
    }

    private async Task RunSyncAsync()
    {
        _syncingAll = true;
        try
        {
            do
            {
                _syncAgain = false;
                await SyncAllVaultsAsync();
            } while (_syncAgain && HasVaults);
        }
        finally
        {
            _syncingAll = false;
        }
    }

    private Task _syncRun = Task.CompletedTask;
    private bool _syncingAll;
    private bool _syncAgain;

    /// <summary>
    /// A janela do desktop voltou ao foco: bloqueia se ficou tempo demais fora (bloqueio automático) e, se não
    /// bloqueou, sincroniza os bancos abertos.
    /// </summary>
    public void OnWindowActivated()
    {
        if (HasVaults) OnAppActivatedForeground();
    }

    /// <summary>A janela do desktop perdeu o foco: começa a contar o tempo do bloqueio automático.</summary>
    public void OnWindowDeactivated()
    {
        if (HasVaults) OnAppDeactivated();
    }

    /// <summary>Verificação periódica de reserva (o evento de foco nem sempre chega, ex.: alguns gerenciadores de janela).</summary>
    public void OnSyncTimerTick()
    {
        if (HasVaults) _ = SyncPendingAsync();
    }

    private readonly HashSet<string> _syncErrorsShown = [];

    private async Task SyncAllVaultsAsync()
    {
        foreach (var vault in Vaults.ToList())
        {
            var report = await SaveVaultAsync(vault.Id);
            if (vault.NeedsReconnect || report.NeedsReconnect)
            {
                // Avisa uma vez por banco (a cada volta ao app seria insistente); o cartão do banco mostra o botão.
                if (_reconnectWarned.Add(vault.Id))
                    StatusMessage = $"“{vault.DisplayName}”: o Dropbox precisa ser reconectado (toque em Reconectar no banco).";
                continue;
            }
            if (report.Failed)
            {
                // Avisa uma vez por erro diferente (a verificação periódica repetiria a mesma mensagem).
                if (_syncErrorsShown.Add($"{vault.Id}|{report.Error}"))
                    StatusMessage = $"Não foi possível sincronizar “{vault.DisplayName}”: {report.Error}";
                continue;
            }
            _syncErrorsShown.RemoveWhere(k => k.StartsWith(vault.Id.ToString()));
            if (vault.IsOffline) continue;
            // Vale o resultado DESTA sincronização, não o estado do banco antes dela: uma gravação do próprio usuário ao mesmo
            // tempo também muda a versão do arquivo, e não é novidade de outro dispositivo.
            if (report.Outcome == SaveOutcome.NothingToDo) continue; // nada mudou: sem barulho
            RefreshEntries(); // pode ter chegado coisa nova do outro dispositivo
            RebuildGroupTreeKeepingEdits();
            StatusMessage = report.Outcome == SaveOutcome.Synced ? $"Alterações de “{vault.DisplayName}” enviadas." : $"“{vault.DisplayName}” atualizado com novidades de outro dispositivo.";
        }
    }

    private readonly HashSet<Guid> _reconnectWarned = [];

    /// <summary>Total de bancos com alterações que só existem neste aparelho (para avisar antes de apagar o cache).</summary>
    public bool HasPendingChanges => Vaults.Any(v => v.HasPendingChanges) || (_vaults.OfflineCache?.HasPending() ?? false);
}
