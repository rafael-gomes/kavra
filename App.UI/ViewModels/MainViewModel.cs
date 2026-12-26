using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Services;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>
/// Tela mínima da Fase 1: abrir vários bancos, listar entradas de todos, buscar,
/// copiar usuário e senha (com limpeza automática da área de transferência).
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly VaultManager _vaults;

    public MainViewModel() : this(AppServices.CreateDefault())
    {
    }

    public MainViewModel(AppServices services)
    {
        _services = services;
        _vaults = services.Vaults;
        Kavra.Controls.ItemIcon.CustomIconLoader = (vaultId, id) =>
        {
            try { return _vaults.GetCustomIcon(vaultId, id); }
            catch (System.Collections.Generic.KeyNotFoundException) { return null; } // banco já fechado
            catch (InvalidOperationException) { return null; }
        };
        SelectedIconMode = IconModeChoices[0];
        Clipboard = new ClipboardGuard(() => Ui, services.Time);
        foreach (var r in services.Recent.Load()) RecentVaults.Add(r);
        RefreshBiometricKeys();
        LoadSettings();
    }

    /// <summary>Preenchido pela View quando ela entra na árvore visual.</summary>
    public IUiServices? Ui { get; set; }

    public ClipboardGuard Clipboard { get; }

    public ObservableCollection<OpenVault> Vaults { get; } = [];
    public ObservableCollection<EntryRef> Entries { get; } = [];

    public bool HasVaults => Vaults.Count > 0;
    public bool ShowEmptyState => !HasVaults && !IsOpenFormVisible;

    public ObservableCollection<RecentVault> RecentVaults { get; } = [];
    public bool HasRecentVaults => RecentVaults.Count > 0;
    /// <summary>"Nenhuma entrada encontrada": só na lista inteira ou na busca (nas pastas vale "pasta vazia").</summary>
    public bool ShowNoResults => HasVaults && Entries.Count == 0 && ShowFlatList;

    /// <summary>Pasta sem subpastas e sem entradas.</summary>
    public bool ShowFolderEmpty => HasVaults && ShowFolderBar && Entries.Count == 0 && FolderRows.Count == 0;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopySelectedUserNameCommand), nameof(CopySelectedPasswordCommand), nameof(EditSelectedCommand),
        nameof(MoveSelectedEntryCommand), nameof(CopySelectedEntryToCommand), nameof(AutoTypeSelectedCommand))]
    public partial EntryRef? SelectedEntry { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    // ---- Formulário "abrir banco" -------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsOpenFormVisible { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    public partial string OpenPath { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    public partial string OpenPassword { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    public partial string OpenKeyFile { get; set; } = "";

    [ObservableProperty]
    public partial string OpenDisplayName { get; set; } = "";

    [ObservableProperty]
    public partial string? OpenError { get; set; }

    [ObservableProperty]
    public partial bool IsOpenPasswordRevealed { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    public partial bool IsBusy { get; set; }

    partial void OnSearchTextChanged(string value)
    {
        RefreshEntries();
        NotifyFolderUi();
    }

    /// <summary>
    /// Pede à tela para focar a senha (abre o teclado no celular). Só quando o próximo passo é mesmo
    /// digitar a senha: ao abrir o formulário ou depois de escolher o arquivo — não ao cancelar o navegador.
    /// </summary>
    public event EventHandler? PasswordFocusRequested;

    private void RequestPasswordFocus() => PasswordFocusRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ShowOpenForm()
    {
        ResetOpenForm();
        IsOpenFormVisible = true;
        RequestPasswordFocus();
        _ = RefreshDropboxConnectionAsync(); // para saber se dá para escolher keyfile no Dropbox
    }

    [RelayCommand]
    private void CancelOpen()
    {
        ResetOpenForm();
        IsOpenFormVisible = false;
        IsOpenPasswordRevealed = false;
    }

    // ---- Arquivo do banco: caminho digitado, seletor do sistema (caminho ou documento) ------------

    /// <summary>Arquivo escolhido no seletor do Android (URI content://); null = caminho local em OpenPath.</summary>
    private PickedFile? _pickedVault;

    partial void OnOpenPathChanged(string value)
    {
        // Editou o texto à mão: deixa de ser o documento escolhido no seletor.
        if (_pickedVault is not null && value != _pickedVault.Name) _pickedVault = null;
        NotifyBiometricTarget();
    }

    [RelayCommand]
    private async Task BrowseVaultFile()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Banco KeePass", "*.kdbx");
        if (picked is null) return;
        OpenError = null;
        if (picked.LocalPath is { } path)
        {
            _pickedVault = null;
            OpenPath = path;
        }
        else if (picked.DocumentUri is not null && _services.Documents is not null)
        {
            _pickedVault = picked;
            OpenPath = picked.Name;
        }
        else
        {
            OpenError = "Este tipo de arquivo ainda não é suportado nesta plataforma.";
            return;
        }
        if (string.IsNullOrWhiteSpace(OpenDisplayName))
            OpenDisplayName = Path.GetFileNameWithoutExtension(picked.Name);
    }

    // ---- Keyfile: caminho local, documento do seletor ou Dropbox --------------------------------

    private (string ProviderId, string Path)? _keyFile;
    private string _keyFileShown = "";

    /// <summary>Keyfile que não é um caminho digitável (Dropbox ou documento): mostra como cartão.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyFileIsTyped))]
    public partial bool KeyFileIsRemote { get; set; }

    public bool KeyFileIsTyped => !KeyFileIsRemote;
    public bool HasKeyFile => _keyFile is not null;

    partial void OnOpenKeyFileChanged(string value)
    {
        if (value == _keyFileShown) return;
        // Digitado à mão: caminho local.
        _keyFileShown = value;
        _keyFile = string.IsNullOrWhiteSpace(value) ? null : ("local", value.Trim());
        KeyFileIsRemote = false;
        OnPropertyChanged(nameof(HasKeyFile));
    }

    private void SetKeyFile(string providerId, string path, string shown)
    {
        _keyFile = (providerId, path);
        _keyFileShown = shown;
        OpenKeyFile = shown;
        KeyFileIsRemote = providerId != "local";
        OnPropertyChanged(nameof(HasKeyFile));
        OpenVaultCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ClearKeyFile()
    {
        _keyFile = null;
        _keyFileShown = "";
        OpenKeyFile = "";
        KeyFileIsRemote = false;
        OnPropertyChanged(nameof(HasKeyFile));
    }

    [RelayCommand]
    private async Task BrowseKeyFile()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Keyfile", "*.keyx", "*.key");
        if (picked is null) return;
        if (picked.LocalPath is { } path)
            SetKeyFile("local", path, path);
        else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
            SetKeyFile(docs.ProviderId, uri.ToString(), docs.DescribePath(uri.ToString()));
    }

    /// <summary>Monta as credenciais; keyfile remoto é baixado para a memória (nunca para o disco).</summary>
    private async Task<VaultCredentials> BuildCredentialsAsync()
    {
        switch (_keyFile)
        {
            case null:
                return new VaultCredentials(OpenPassword);
            case ("local", var path):
                return new VaultCredentials(OpenPassword, path);
            case var (providerId, path):
                var provider = _services.GetProvider(providerId)
                               ?? throw new StorageException($"Origem do keyfile indisponível: {providerId}.");
                var data = await LoadRemoteKeyFileAsync(providerId, path, provider);
                try
                {
                    return VaultCredentials.WithKeyFileData(OpenPassword, data);
                }
                finally
                {
                    Array.Clear(data);
                }
        }
    }

    /// <summary>
    /// Baixa o keyfile para a memória e guarda uma cópia no cofre do sistema (Keystore); sem internet (ou sem
    /// autorização) usa essa cópia, para o banco abrir offline como o resto.
    /// </summary>
    private async Task<byte[]> LoadRemoteKeyFileAsync(string providerId, string path, IStorageProvider provider)
    {
        var cache = _services.KeyFiles;
        try
        {
            var data = (await provider.DownloadAsync(path)).Content;
            if (cache is not null) await cache.StoreAsync(providerId, path, data); // sempre a versão mais recente
            return data;
        }
        catch (Exception ex) when (ex is StorageUnavailableException or StorageAuthRequiredException
                                       || NetworkErrors.IsNetworkFailure(ex))
        {
            if (cache is not null && await cache.LoadAsync(providerId, path) is { } saved) return saved;
            if (ex is StorageAuthRequiredException) throw; // sem cópia: o aviso certo é "reconecte", não "sem conexão"
            var onde = providerId == "dropbox" ? "no Dropbox" : "num serviço online";
            throw new StorageUnavailableException(
                $"Sem conexão: o keyfile está {onde} e ainda não há uma cópia segura dele neste aparelho. " +
                "Abra o banco uma vez com internet (a cópia é guardada no cofre do sistema) ou use um keyfile guardado no aparelho.", ex);
        }
    }

    private bool CanOpenVault() =>
        !IsBusy && !string.IsNullOrWhiteSpace(CurrentOpenPath) &&
        (OpenPassword.Length > 0 || _keyFile is not null);

    [RelayCommand(CanExecute = nameof(CanOpenVault))]
    private async Task OpenVault()
    {
        OpenError = null;
        IsBusy = true;
        var typedPassword = OpenPassword; // para cadastrar a biometria depois, se pedido
        try
        {
            using var credentials = await BuildCredentialsAsync();
            var location = new VaultLocation(CurrentProvider, CurrentOpenPath!.Trim());
            var name = string.IsNullOrWhiteSpace(OpenDisplayName) ? null : OpenDisplayName.Trim();

            var vault = await _vaults.OpenAsync(location, credentials, name);
            await RegisterOpenedAsync(vault, typedPassword, "aberto");
        }
        catch (VaultAuthenticationException)
        {
            OpenError = "Senha ou keyfile incorretos.";
        }
        catch (InvalidOperationException ex)
        {
            OpenError = ex.Message; // banco já aberto
        }
        catch (StorageAuthRequiredException ex)
        {
            DropboxConnected = false;
            OpenError = ex.Message;
        }
        catch (StorageException ex)
        {
            OpenError = ex.Message;
        }
        catch (InvalidDataException ex)
        {
            OpenError = ex.Message; // ex.: escolheu um .kdbx como keyfile
        }
        catch (Exception ex) when (NetworkErrors.IsNetworkFailure(ex))
        {
            OpenError = "Sem conexão com a internet. Se o banco ou o keyfile estão online, conecte-se e tente de novo.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = $"Não foi possível ler o arquivo: {ex.Message}";
        }
        catch (Exception ex)
        {
            // Mensagem do KeePassLib (arquivo corrompido, formato desconhecido...). Nunca contém a senha.
            OpenError = $"Falha ao abrir o banco: {ex.Message}";
        }
        finally
        {
            OpenPassword = "";
            IsBusy = false;
        }
    }

    /// <summary>Banco recém-aberto ou criado: entra na lista, nos recentes, e oferece a biometria.</summary>
    private async Task RegisterOpenedAsync(OpenVault vault, string typedPassword, string verb)
    {
        Vaults.Add(vault);
        RememberRecent(vault);
        RebuildVaultFilters();
        IsVaultsPageOpen = false;
        CancelOpen();
        RefreshEntries();
        // Único banco aberto: já cai na raiz dele, com as pastas primeiro (e as entradas soltas), e se navega para
        // dentro. Com vários bancos a lista "Todos" continua sendo a visão inicial. No modo "escolher conta" do
        // autofill a busca olha todos os grupos, então não mexe.
        if (!IsAutofillPicking && Vaults.Count == 1 && _vaults.GetGroups(vault.Id) is { Count: > 0 } groups)
            SetLocation(vault, groups[0]);
        else if (!IsAutofillPicking && Vaults.Count > 1 && SelectedVaultFilter?.VaultId is not null)
            SelectedVaultFilter = VaultFilters[0]; // segundo banco: volta para "Todos" (também sai da pasta do primeiro)
        StatusMessage = $"Banco “{vault.DisplayName}” {verb}.";
        await AfterOpenedAsync(vault, typedPassword);
        TryStartPendingSave();
        if (vault.HasPendingChanges) _ = SyncPendingAsync(); // sobrou alteração offline de antes: tenta enviar já
    }

    [RelayCommand]
    private async Task CloseVault(OpenVault vault)
    {
        if (IsEditing && EditVault?.Id == vault.Id) EndEdit();
        if (IsHealthOpen) CloseHealth(); // a análise mostrava este banco (ou todos)
        if (IsRecycleBinOpen) CloseRecycleBin(); // mostrava a lixeira deste banco também
        _vaults.Close(vault.Id);
        Vaults.Remove(vault);
        RebuildVaultFilters();
        RefreshEntries();
        NotifyNavigation();
        if (Vaults.Count == 0) await Clipboard.ClearIfOursAsync();
        StatusMessage = $"Banco “{vault.DisplayName}” fechado.";
    }

    /// <summary>Fecha todos os bancos e limpa a área de transferência.</summary>
    [RelayCommand]
    private async Task LockAll()
    {
        CloseHealth();
        CloseRecycleBin();
        _vaults.CloseAll();
        Vaults.Clear();
        EndEdit();
        SelectedEntry = null;
        StopTotp();
        IsVaultsPageOpen = false;
        RebuildVaultFilters();
        RefreshEntries();
        NotifyNavigation();
        await Clipboard.ClearIfOursAsync();
        StatusMessage = "Todos os bancos foram fechados.";
    }

    [RelayCommand]
    private Task CopyUserName(EntryRef entry) =>
        CopyFieldAsync(entry, "UserName", $"Usuário de “{entry.Title}” copiado.", "apagado");

    [RelayCommand]
    private Task CopyPassword(EntryRef entry) =>
        CopyFieldAsync(entry, "Password", $"Senha de “{entry.Title}” copiada.", "apagada");

    private bool HasSelection() => SelectedEntry is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopySelectedUserName() => CopyUserName(SelectedEntry!);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopySelectedPassword() => CopyPassword(SelectedEntry!);

    private async Task CopyFieldAsync(EntryRef entry, string field, string message, string cleared)
    {
        var value = _vaults.ReadField(entry, field);
        if (value.Length == 0)
        {
            StatusMessage = "Campo vazio, nada copiado.";
            return;
        }
        await Clipboard.CopyAsync(value);
        StatusMessage = message + ClipboardNote(cleared);
        RememberUse(entry);
    }

    private void RefreshEntries()
    {
        var selected = SelectedEntry;
        // Esvaziar a lista desfaz a seleção e zera o detalhe por um instante. O código HOTP não pode se perder nisso (o contador
        // já foi gasto): uma sincronização de fundo remonta a lista logo depois de o usuário pedir o código.
        var hotp = (Code: _hotpCode, Display: HotpDisplay, Info: HotpInfo);
        Entries.Clear();
        var vaultId = SelectedVaultFilter?.VaultId;
        // No modo pastas a lista é o nível atual; com texto na busca, procura em todos os grupos.
        var found = GroupFilter is { } g && string.IsNullOrEmpty(SearchText)
            ? _vaults.SearchIn(SearchText, g.Vault.Id, g.GroupId, GroupIncludeSub)
            : _vaults.Search(SearchText);
        foreach (var e in found
                     .Where(e => vaultId is null || e.VaultId == vaultId)
                     .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(e => e.VaultName, StringComparer.CurrentCultureIgnoreCase))
            Entries.Add(e);
        SelectedEntry = selected is null
            ? null
            : Entries.FirstOrDefault(e => e.VaultId == selected.VaultId && e.EntryId == selected.EntryId);
        OnPropertyChanged(nameof(ShowNoResults));
        OnPropertyChanged(nameof(ShowFolderEmpty));
        RebuildFolderList();
        RefreshRecentEntries();
        if (hotp.Code.Length > 0 && SelectedEntry?.EntryId == selected?.EntryId && DetailIsHotp)
            (_hotpCode, HotpDisplay, HotpInfo) = hotp;
    }

    /// <summary>
    /// Abre o formulário já preenchido com um banco recente (só falta a senha). Se o banco tem biometria
    /// cadastrada, já pede a biometria.
    /// </summary>
    [RelayCommand]
    private void OpenRecent(RecentVault recent)
    {
        OpenRecent(recent, requestBiometrics: true);
        if (CurrentTargetHasBiometrics) _ = UnlockWithBiometricsCommand.ExecuteAsync(null);
    }

    private void OpenRecent(RecentVault recent, bool requestBiometrics)
    {
        ResetOpenForm();
        var fileName = recent.ShownPath.Split('/', '\\').Last();
        switch (recent.ProviderId)
        {
            case "dropbox":
                var i = recent.Path.LastIndexOf('/');
                DropboxFolder = i <= 0 ? "" : recent.Path[..i]; // o navegador abre na pasta do banco
                IsDropboxSource = true;
                SelectedDropboxFile = new StorageFileInfo(recent.Path, fileName, new RemoteVersion(""), null);
                break;
            case "local":
                OpenPath = recent.Path;
                break;
            default: // documento escolhido no seletor (Android)
                _pickedVault = new PickedFile(null, new Uri(recent.Path), fileName);
                OpenPath = fileName;
                break;
        }
        if (recent.KeyFilePath is { } kf && recent.EffectiveKeyFileProviderId is { } kfProvider)
        {
            var shown = kfProvider switch
            {
                "local" => kf,
                "dropbox" => "Dropbox" + kf,
                _ => _services.GetProvider(kfProvider)?.DescribePath(kf) ?? kf,
            };
            SetKeyFile(kfProvider, kf, shown);
        }
        OpenDisplayName = recent.DisplayName;
        IsOpenFormVisible = true;
        NotifyBiometricTarget();
        if (requestBiometrics && !CurrentTargetHasBiometrics) RequestPasswordFocus();
        _ = RefreshDropboxConnectionAsync();
    }

    [RelayCommand]
    private void ForgetRecent(RecentVault recent)
    {
        // Sai dos recentes = esquece também a senha guardada para biometria.
        _services.QuickUnlock?.Remove(VaultKey(recent.ProviderId, recent.Path));
        // A cópia offline também sai, a menos que tenha alterações que nunca foram enviadas.
        _ = _vaults.OfflineCache?.DeleteAsync(recent.ProviderId, recent.Path, keepPending: true);
        // E a cópia do keyfile online guardada no cofre do sistema.
        if (recent.KeyFilePath is { } kfPath && recent.EffectiveKeyFileProviderId is { } kfProvider && kfProvider != "local")
            _ = _services.KeyFiles?.RemoveAsync(kfProvider, kfPath);
        ReplaceRecent(_services.Recent.Forget(recent));
        RecentEntryStore.ForgetVault(recent.ProviderId, recent.Path);
        RefreshRecentEntries();
    }

    private void RememberRecent(OpenVault vault)
    {
        try
        {
            var loc = vault.Location;
            ReplaceRecent(_services.Recent.Remember(new RecentVault(loc.Provider.ProviderId, loc.Path,
                vault.DisplayName, _keyFile?.Path, _services.Time.GetUtcNow(), _keyFile?.ProviderId,
                loc.DisplayPath == loc.Path ? null : loc.DisplayPath)));
        }
        catch (IOException)
        {
            // Não conseguir gravar a lista de recentes não impede o uso.
        }
    }

    private void ReplaceRecent(System.Collections.Generic.IReadOnlyList<RecentVault> list)
    {
        RecentVaults.Clear();
        foreach (var r in list) RecentVaults.Add(r);
        OnPropertyChanged(nameof(HasRecentVaults));
        RefreshBiometricKeys();
    }

    private void ResetOpenForm()
    {
        IsDropboxSource = false;
        IsDropboxBrowserOpen = false;
        SelectedDropboxFile = null;
        _pickedVault = null;
        OpenPath = "";
        OpenPassword = "";
        ClearKeyFile();
        OpenDisplayName = "";
        OpenError = null;
        IsCreatingVault = false;
        CreatePasswordConfirm = "";
        _createTarget = null;
        IsBrowsingForFolder = false;
        NotifyCreateForm();
    }
}
