using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>
/// "Senha e criptografia" de um banco aberto: trocar a senha mestra e o keyfile (com a senha atual como confirmação,
/// gerando um keyfile novo se quiser) e ajustar/medir o Argon2. Acessado em Configurações. Os segredos digitados e o
/// conteúdo do keyfile novo só existem enquanto a tela está aberta.
/// </summary>
public partial class MainViewModel
{
    private const int KfKeep = 0, KfRemove = 1, KfPick = 2, KfGenerate = 3;
    private static readonly int[] MemoryMiBOptions = [16, 32, 64, 128, 256, 512, 1024];
    private static readonly int[] IterationOptions = [1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 30, 40, 50, 75, 100];
    private static readonly int[] ParallelismOptions = [1, 2, 4, 8, 16];

    private byte[]? _secKeyFileData;
    private (string ProviderId, string Path)? _secKeyFileSource;
    private bool _secRevertingChoice;

    [ObservableProperty]
    public partial bool IsVaultSecurityOpen { get; set; }

    [ObservableProperty]
    public partial OpenVault? SecVault { get; set; }

    public bool ShowVaultSecurityPage => !IsExpanded && IsVaultSecurityOpen;
    public bool ShowVaultSecurityDialog => IsExpanded && IsVaultSecurityOpen;

    partial void OnIsVaultSecurityOpenChanged(bool value) => NotifyNavigation();

    [ObservableProperty]
    public partial string SecCurrentPassword { get; set; } = "";

    [ObservableProperty]
    public partial string SecNewPassword { get; set; } = "";

    [ObservableProperty]
    public partial string SecConfirmPassword { get; set; } = "";

    [ObservableProperty]
    public partial bool SecShowPasswords { get; set; }

    [ObservableProperty]
    public partial string? SecError { get; set; }

    [ObservableProperty]
    public partial bool SecBusy { get; set; }

    public bool SecUsesKeyFile { get; private set; }
    public bool SecUsesPassword { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice> SecKeyFileChoices { get; set; } = [];

    [ObservableProperty]
    public partial Choice? SelectedSecKeyFileChoice { get; set; }

    /// <summary>Texto sobre o keyfile novo escolhido/gerado ("Keyfile novo salvo em …").</summary>
    [ObservableProperty]
    public partial string SecKeyFileInfo { get; set; } = "";

    public bool SecHasKeyFileInfo => SecKeyFileInfo.Length > 0;
    partial void OnSecKeyFileInfoChanged(string value) => OnPropertyChanged(nameof(SecHasKeyFileInfo));

    // ---- KDF ----

    [ObservableProperty]
    public partial string SecKdfCurrent { get; set; } = "";

    public bool SecKdfIsAes { get; private set; }

    public IReadOnlyList<Choice> SecKdfAlgorithmChoices { get; } = [new("Argon2id (recomendado)", 0), new("Argon2d", 1)];

    [ObservableProperty]
    public partial Choice SelectedSecKdfAlgorithm { get; set; } = null!;

    [ObservableProperty]
    public partial IReadOnlyList<Choice> SecKdfMemoryChoices { get; set; } = [];

    [ObservableProperty]
    public partial Choice? SelectedSecKdfMemory { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice> SecKdfIterationChoices { get; set; } = [];

    [ObservableProperty]
    public partial Choice? SelectedSecKdfIterations { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice> SecKdfParallelismChoices { get; set; } = [];

    [ObservableProperty]
    public partial Choice? SelectedSecKdfParallelism { get; set; }

    [ObservableProperty]
    public partial string SecMeasureText { get; set; } = "";

    [ObservableProperty]
    public partial string SecKdfMessage { get; set; } = "";

    /// <summary>Aviso quando a memória é alta: pode não abrir em celulares simples.</summary>
    public string SecKdfWarning => (SelectedSecKdfMemory?.Value ?? 0) >= 256
        ? "Memória alta: em celulares com pouca RAM o banco pode demorar muito ou nem abrir. Meça o tempo antes de aplicar."
        : "";

    public bool SecHasKdfWarning => SecKdfWarning.Length > 0;

    partial void OnSelectedSecKdfMemoryChanged(Choice? value)
    {
        OnPropertyChanged(nameof(SecKdfWarning));
        OnPropertyChanged(nameof(SecHasKdfWarning));
        SecMeasureText = "";
    }

    partial void OnSelectedSecKdfIterationsChanged(Choice? value) => SecMeasureText = "";
    partial void OnSelectedSecKdfParallelismChanged(Choice? value) => SecMeasureText = "";
    partial void OnSelectedSecKdfAlgorithmChanged(Choice value) => SecMeasureText = "";

    // ---- Abrir / fechar ----

    public bool HasOpenVaults => Vaults.Count > 0;

    [RelayCommand]
    private void OpenVaultSecurity(OpenVault vault)
    {
        ClearVaultSecurityState();
        SecVault = vault;
        SecUsesKeyFile = _vaults.UsesKeyFile(vault.Id);
        SecUsesPassword = _vaults.UsesPassword(vault.Id);
        OnPropertyChanged(nameof(SecUsesKeyFile));
        OnPropertyChanged(nameof(SecUsesPassword));

        SecKeyFileChoices = SecUsesKeyFile
            ? [new("Manter o keyfile atual", KfKeep), new("Remover o keyfile (abrir só com a senha)", KfRemove),
               new("Usar outro keyfile…", KfPick), new("Gerar um keyfile novo…", KfGenerate)]
            : [new("Sem keyfile (só a senha)", KfKeep), new("Usar um keyfile existente…", KfPick),
               new("Gerar um keyfile novo…", KfGenerate)];
        SelectedSecKeyFileChoice = SecKeyFileChoices[0];

        LoadKdfChoices(_vaults.GetKdf(vault.Id));
        IsVaultSecurityOpen = true;
    }

    [RelayCommand]
    private void CloseVaultSecurity()
    {
        IsVaultSecurityOpen = false;
        ClearVaultSecurityState();
    }

    private void ClearVaultSecurityState()
    {
        SecCurrentPassword = "";
        SecNewPassword = "";
        SecConfirmPassword = "";
        SecShowPasswords = false;
        SecError = null;
        SecKeyFileInfo = "";
        SecMeasureText = "";
        SecKdfMessage = "";
        if (_secKeyFileData is not null) Array.Clear(_secKeyFileData);
        _secKeyFileData = null;
        _secKeyFileSource = null;
    }

    private void LoadKdfChoices(KdfSettings kdf, bool isCurrent = true)
    {
        if (isCurrent)
        {
            SecKdfIsAes = !kdf.IsArgon2;
            OnPropertyChanged(nameof(SecKdfIsAes));
            SecKdfCurrent = kdf.ToString();
        }
        // O valor atual sempre aparece na lista (um banco do KeePassXC pode usar, por exemplo, 17 passagens).
        static IReadOnlyList<Choice> Build(IEnumerable<int> options, int current, Func<int, string> label) =>
            options.Append(current).Distinct().Order().Select(v => new Choice(label(v), v)).ToList();

        SecKdfMemoryChoices = Build(MemoryMiBOptions, (int)Math.Clamp(kdf.MemoryMiB, 1, 4096), v => v >= 1024 ? $"{v / 1024} GiB" : $"{v} MiB");
        SecKdfIterationChoices = Build(IterationOptions, (int)Math.Clamp(kdf.Iterations, 1, 100000), v => v == 1 ? "1 passagem" : $"{v} passagens");
        SecKdfParallelismChoices = Build(ParallelismOptions, (int)kdf.Parallelism, v => v == 1 ? "1 thread" : $"{v} threads");
        var def = VaultManager.DefaultKdf;
        var shown = kdf.IsArgon2 ? kdf : def; // AES-KDF: mostra o padrão do Argon2 (aplicar converte)
        SelectedSecKdfAlgorithm = SecKdfAlgorithmChoices[shown.Algorithm == "Argon2d" ? 1 : 0];
        SelectedSecKdfMemory = SecKdfMemoryChoices.First(c => c.Value == (int)shown.MemoryMiB);
        SelectedSecKdfIterations = SecKdfIterationChoices.First(c => c.Value == (int)shown.Iterations);
        SelectedSecKdfParallelism = SecKdfParallelismChoices.FirstOrDefault(c => c.Value == (int)shown.Parallelism)
                                    ?? SecKdfParallelismChoices[0];
    }

    private KdfSettings SelectedKdf() => new(SelectedSecKdfAlgorithm.Value == 1 ? "Argon2d" : "Argon2id",
        (ulong)(SelectedSecKdfIterations?.Value ?? 2), (ulong)(SelectedSecKdfMemory?.Value ?? 64) * 1024 * 1024,
        (uint)(SelectedSecKdfParallelism?.Value ?? 2));

    // ---- Keyfile ----

    partial void OnSelectedSecKeyFileChoiceChanged(Choice? value)
    {
        if (_secRevertingChoice || value is null) return;
        if (value.Value is KfKeep or KfRemove)
        {
            DropNewKeyFile();
            return;
        }
        _ = ChooseNewKeyFileAsync(value.Value);
    }

    private void DropNewKeyFile()
    {
        if (_secKeyFileData is not null) Array.Clear(_secKeyFileData);
        _secKeyFileData = null;
        _secKeyFileSource = null;
        SecKeyFileInfo = "";
    }

    private void RevertKeyFileChoice()
    {
        _secRevertingChoice = true;
        try
        {
            SelectedSecKeyFileChoice = SecKeyFileChoices.FirstOrDefault();
        }
        finally
        {
            _secRevertingChoice = false;
        }
        DropNewKeyFile();
    }

    /// <summary>"Usar outro keyfile…" abre o seletor; "Gerar um keyfile novo…" pede onde salvá-lo (antes de usá-lo).</summary>
    private async Task ChooseNewKeyFileAsync(int choice)
    {
        if (Ui is null) { RevertKeyFileChoice(); return; }
        SecError = null;
        try
        {
            if (choice == KfPick)
            {
                var picked = await Ui.PickFileAsync("Keyfile", "*.keyx", "*.key");
                if (picked is null) { RevertKeyFileChoice(); return; }
                var (provider, path, display) = ResolveTarget(picked);
                var data = (await provider.DownloadAsync(path)).Content;
                if (data.Length == 0) throw new InvalidDataException("O keyfile está vazio.");
                SetNewKeyFile(data, provider.ProviderId, path, $"Keyfile escolhido: {display}");
                return;
            }

            // Gerar: o arquivo precisa ser salvo ANTES (sem ele o banco não abriria mais).
            var suggested = (SecVault?.DisplayName ?? "banco") + ".keyx";
            var target = await Ui.CreateFileAsync("Salvar o keyfile novo", suggested, "keyx");
            if (target is null) { RevertKeyFileChoice(); return; }
            var (prov, p, shown) = ResolveTarget(target);
            var bytes = VaultManager.GenerateKeyFile();
            await prov.UploadAsync(p, bytes, await prov.GetVersionAsync(p));
            SetNewKeyFile(bytes, prov.ProviderId, p, $"Keyfile novo salvo em {shown}. Guarde-o em lugar seguro: sem ele o banco não abre.");
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException
                                       or InvalidDataException or InvalidOperationException)
        {
            SecError = $"Não foi possível usar o keyfile: {ex.Message}";
            RevertKeyFileChoice();
        }
    }

    private (IStorageProvider Provider, string Path, string Display) ResolveTarget(Services.PickedFile file)
    {
        if (file.LocalPath is { } local) return (_services.Local, local, local);
        if (file.DocumentUri is { } uri && _services.Documents is { } docs)
            return (docs, uri.ToString(), docs.DescribePath(uri.ToString()));
        throw new InvalidOperationException("Este tipo de local ainda não é suportado nesta plataforma.");
    }

    private void SetNewKeyFile(byte[] data, string providerId, string path, string info)
    {
        if (_secKeyFileData is not null) Array.Clear(_secKeyFileData);
        _secKeyFileData = data;
        _secKeyFileSource = (providerId, path);
        SecKeyFileInfo = info;
    }

    // ---- Trocar a senha ----

    [RelayCommand]
    private async Task ChangeMasterKey()
    {
        if (SecVault is not { } vault || SecBusy) return;
        SecError = null;
        var choice = SelectedSecKeyFileChoice?.Value ?? KfKeep;

        if (SecUsesPassword && !_vaults.VerifyPassword(vault.Id, SecCurrentPassword))
        {
            SecError = "A senha atual não confere.";
            return;
        }
        if (SecNewPassword != SecConfirmPassword)
        {
            SecError = "As senhas novas não conferem.";
            return;
        }
        var change = choice switch
        {
            KfRemove => KeyFileChange.Remove,
            KfPick or KfGenerate => KeyFileChange.Replace,
            _ => KeyFileChange.Keep,
        };
        if (change == KeyFileChange.Replace && _secKeyFileData is null)
        {
            SecError = "Escolha o keyfile novo (ou mude a opção do keyfile).";
            return;
        }
        if (SecNewPassword.Length == 0 && !(SecUsesKeyFile && change == KeyFileChange.Keep) && change != KeyFileChange.Replace)
        {
            SecError = "Informe a senha nova (o banco precisa de uma senha, de um keyfile ou dos dois).";
            return;
        }
        if (change == KeyFileChange.Keep && SecNewPassword.Length > 0 && SecUsesPassword
            && _vaults.VerifyPassword(vault.Id, SecNewPassword))
        {
            SecError = "A senha nova é igual à atual.";
            return;
        }
        if (change == KeyFileChange.Keep && SecNewPassword.Length == 0)
        {
            SecError = "Nada para trocar: informe a senha nova ou mude o keyfile.";
            return;
        }

        SecBusy = true;
        var newPassword = SecNewPassword;
        try
        {
            var outcome = await _vaults.ChangeMasterKeyAsync(vault.Id, newPassword, change, _secKeyFileData);
            await AfterMasterKeyChangedAsync(vault, newPassword, change, outcome);
            CloseVaultSecurity();
        }
        catch (Exception ex) when (ex is StorageException or VaultAuthenticationException or InvalidOperationException
                                       or ArgumentException or IOException)
        {
            // A troca é desfeita pelo núcleo: o banco continua abrindo com a senha de antes.
            SecError = ex is VaultAuthenticationException
                ? "O arquivo no serviço foi alterado com outra senha. Reabra o banco com a senha atual dele e tente de novo."
                : ex.Message;
        }
        finally
        {
            SecBusy = false;
            SecCurrentPassword = SecNewPassword = SecConfirmPassword = "";
        }
    }

    /// <summary>Biometria e recentes acompanham a chave nova (a senha/keyfile guardados deixaram de servir).</summary>
    private async Task AfterMasterKeyChangedAsync(OpenVault vault, string newPassword, KeyFileChange change, SaveOutcome outcome)
    {
        var loc = vault.Location;
        string message = $"Senha de “{vault.DisplayName}” trocada.";

        // Recentes: o keyfile pode ter mudado de lugar (ou deixado de existir).
        if (change == KeyFileChange.Remove) UpdateRecentKeyFile(vault, null, null);
        else if (change == KeyFileChange.Replace && _secKeyFileSource is { } src) UpdateRecentKeyFile(vault, src.ProviderId, src.Path);

        // Biometria: a senha guardada está velha. Regrava com a nova (um toque na biometria) no mesmo modo.
        if (_services.QuickUnlock is { } qu && qu.IsEnrolled(VaultKey(loc.Provider.ProviderId, loc.Path)))
        {
            var key = VaultKey(loc.Provider.ProviderId, loc.Path);
            var strong = qu.IsStrongOnly(key);
            qu.Remove(key);
            if (newPassword.Length > 0 && await qu.EnrollAsync(key, newPassword, strong))
                message += " A biometria foi atualizada.";
            else
                message += " A biometria deste banco foi desativada: ative de novo ao desbloquear com a senha.";
            RefreshBiometricKeys();
        }
        message += loc.Provider.ProviderId == "local" ? "" : " Nos outros aparelhos, use a senha nova.";
        StatusMessage = message;
    }

    private void UpdateRecentKeyFile(OpenVault vault, string? providerId, string? path)
    {
        var loc = vault.Location;
        var recent = RecentVaults.FirstOrDefault(r => r.ProviderId == loc.Provider.ProviderId && r.Path == loc.Path);
        if (recent is null) return;
        try
        {
            ReplaceRecent(_services.Recent.Remember(recent with { KeyFilePath = path, KeyFileProviderId = providerId }));
        }
        catch (IOException)
        {
            // Sem conseguir gravar os recentes: o banco continua usável (o keyfile é pedido de novo).
        }
    }

    // ---- KDF: medir, aplicar, padrão ----

    [RelayCommand]
    private async Task MeasureKdf()
    {
        if (SecVault is not { } vault || SecBusy) return;
        SecBusy = true;
        SecMeasureText = "Medindo…";
        try
        {
            var t = await _vaults.MeasureUnlockAsync(vault.Id, SelectedKdf());
            SecMeasureText = $"Abrir este banco leva cerca de {t.TotalSeconds:0.0#} s neste aparelho com estes valores.";
        }
        catch (Exception ex) when (ex is OutOfMemoryException or InvalidOperationException or ArgumentException)
        {
            SecMeasureText = "Não foi possível medir: " + (ex is OutOfMemoryException ? "memória insuficiente para estes valores." : ex.Message);
        }
        finally
        {
            SecBusy = false;
        }
    }

    [RelayCommand]
    private void ResetKdfDefaults()
    {
        var def = VaultManager.DefaultKdf;
        LoadKdfChoices(def, isCurrent: false); // mostra o padrão nas listas, sem aplicar
        SecKdfMessage = "Valores padrão do app selecionados. Toque em “Aplicar” para gravar.";
    }

    [RelayCommand]
    private async Task ApplyKdf()
    {
        if (SecVault is not { } vault || SecBusy) return;
        SecError = null;
        SecBusy = true;
        try
        {
            _vaults.SetKdf(vault.Id, SelectedKdf());
            var report = await SaveVaultAsync(vault.Id);
            var now = _vaults.GetKdf(vault.Id);
            SecKdfCurrent = now.ToString();
            SecKdfIsAes = false;
            OnPropertyChanged(nameof(SecKdfIsAes));
            SecKdfMessage = report.Failed ? $"Alterado.{report.Suffix}" : $"Criptografia atualizada.{report.Suffix}";
            StatusMessage = $"Criptografia de “{vault.DisplayName}” atualizada: {now}.{report.Suffix}";
        }
        catch (ArgumentException ex)
        {
            SecError = ex.Message;
        }
        finally
        {
            SecBusy = false;
        }
    }
}
