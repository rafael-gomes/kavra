using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>
/// Origem do banco (arquivo/documento ou Dropbox), conexão com o Dropbox e o navegador de pastas
/// do Dropbox — usado tanto para escolher o banco quanto o keyfile.
/// </summary>
public partial class MainViewModel
{
    private CancellationTokenSource? _connectCts;

    public bool DropboxAvailable => _services.Dropbox is not null;

    public string DropboxUnavailableHint =>
        "Esta compilação não tem o App key do Dropbox. Quem compila o app precisa "
        + "preencher secrets.props (veja docs/dropbox.md).";

    public string? SecretsWarning => _services.SecretsArePersistent
        ? null
        : "Nenhum cofre de senhas do sistema disponível: a conexão com o Dropbox valerá só até fechar o app.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocalSource), nameof(ShowDropboxConnect), nameof(ShowDropboxFiles), nameof(ShowDropboxCodeEntry))]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    public partial bool IsDropboxSource { get; set; }

    public bool IsLocalSource
    {
        get => !IsDropboxSource;
        set => IsDropboxSource = !value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDropboxConnect), nameof(ShowDropboxFiles), nameof(ShowDropboxCodeEntry), nameof(CanUseDropboxKeyFile),
        nameof(ShowDropboxKeyFileHint))]
    [NotifyCanExecuteChangedFor(nameof(BrowseKeyFileInDropboxCommand))]
    public partial bool DropboxConnected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectDropboxCommand), nameof(SubmitDropboxCodeCommand))]
    public partial bool IsConnectingDropbox { get; set; }

    public bool ShowDropboxConnect => IsDropboxSource && DropboxAvailable && !DropboxConnected && !IsAwaitingDropboxCode;
    public bool ShowDropboxCodeEntry => IsDropboxSource && DropboxAvailable && !DropboxConnected && IsAwaitingDropboxCode;

    /// <summary>Conectado: mostra o arquivo escolhido e o botão "Escolher no Dropbox".</summary>
    public bool ShowDropboxFiles => IsDropboxSource && DropboxAvailable && DropboxConnected;

    /// <summary>Banco escolhido no Dropbox (null = nenhum ainda).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenVaultCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedDropboxPathDisplay))]
    public partial StorageFileInfo? SelectedDropboxFile { get; set; }

    public string SelectedDropboxPathDisplay => SelectedDropboxFile?.Path ?? "Nenhum arquivo escolhido";

    private IStorageProvider CurrentProvider =>
        IsDropboxSource ? _services.Dropbox!
        : _pickedVault is not null ? _services.Documents!
        : _services.Local;

    private string? CurrentOpenPath => IsDropboxSource
        ? SelectedDropboxFile is { IsFolder: false } f ? f.Path : null
        : _pickedVault?.DocumentUri?.ToString() ?? OpenPath;

    partial void OnDropboxConnectedChanged(bool value) => NotifyCreateForm();

    partial void OnDropboxFolderChanged(string value) => NotifyCreateForm();

    partial void OnIsDropboxSourceChanged(bool value)
    {
        NotifyCreateForm();
        NotifyBiometricTarget();
        if (value && DropboxAvailable) _ = RefreshDropboxConnectionAsync();
    }

    partial void OnSelectedDropboxFileChanged(StorageFileInfo? value)
    {
        NotifyBiometricTarget();
        if (value is { IsFolder: false } && string.IsNullOrWhiteSpace(OpenDisplayName))
            OpenDisplayName = System.IO.Path.GetFileNameWithoutExtension(value.Name);
    }

    /// <summary>Atualiza "conectado?" a partir do token salvo (sem rede).</summary>
    private async Task RefreshDropboxConnectionAsync()
    {
        if (_services.Dropbox is { } dropbox)
            DropboxConnected = await dropbox.Auth.IsConnectedAsync();
    }

    // ---- Navegador de pastas do Dropbox (tela inteira) ----------------------------------------

    /// <summary>Itens da pasta atual, já filtrados pelo modo (bancos ou keyfiles).</summary>
    public ObservableCollection<StorageFileInfo> DropboxFiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnlockPage), nameof(ShowDropboxBrowserPage), nameof(ShowUnlockDialogForm),
        nameof(ShowDropboxBrowserInDialog))]
    public partial bool IsDropboxBrowserOpen { get; set; }

    /// <summary>True: escolhendo keyfile (mostra qualquer arquivo, menos .kdbx). False: escolhendo banco.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DropboxBrowserTitle), nameof(DropboxEmptyFolderText))]
    public partial bool IsBrowsingForKeyFile { get; set; }

    /// <summary>True: escolhendo a pasta onde criar um banco novo (só pastas; "Usar esta pasta" confirma).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DropboxBrowserTitle), nameof(DropboxEmptyFolderText))]
    public partial bool IsBrowsingForFolder { get; set; }

    public string DropboxBrowserTitle =>
        IsBrowsingForFolder ? "Escolher pasta" : IsBrowsingForKeyFile ? "Escolher keyfile" : "Escolher banco";

    public string DropboxEmptyFolderText =>
        IsBrowsingForFolder ? "Nenhuma subpasta aqui."
        : IsBrowsingForKeyFile ? "Nenhuma pasta ou arquivo aqui."
        : "Nenhuma pasta ou arquivo .kdbx aqui.";

    [ObservableProperty]
    public partial bool IsLoadingDropbox { get; set; }

    public bool ShowDropboxEmpty => !IsLoadingDropbox && DropboxFiles.Count == 0;

    /// <summary>Pasta sendo exibida ("" = raiz). Mantida entre aberturas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DropboxFolderDisplay))]
    [NotifyCanExecuteChangedFor(nameof(DropboxUpCommand))]
    public partial string DropboxFolder { get; set; } = "";

    public string DropboxFolderDisplay => DropboxFolder.Length == 0 ? "Dropbox" : "Dropbox" + DropboxFolder;

    /// <summary>Item tocado na lista: pasta entra; arquivo é escolhido e o navegador fecha.</summary>
    [ObservableProperty]
    public partial StorageFileInfo? BrowserSelection { get; set; }

    partial void OnBrowserSelectionChanged(StorageFileInfo? value)
    {
        if (value is null) return;
        if (value.IsFolder)
        {
            _ = NavigateDropboxAsync(value.Path);
            return;
        }
        if (IsBrowsingForKeyFile)
            SetKeyFile("dropbox", value.Path, "Dropbox" + value.Path);
        else
            SelectedDropboxFile = value;
        IsDropboxBrowserOpen = false;
        BrowserSelection = null;
        RequestPasswordFocus(); // arquivo escolhido: o próximo passo é a senha
    }

    [RelayCommand]
    private Task OpenDropboxBrowser() => ShowDropboxBrowserAsync(forKeyFile: false);

    public bool CanUseDropboxKeyFile => DropboxAvailable && DropboxConnected;
    public bool ShowDropboxKeyFileHint => DropboxAvailable && !DropboxConnected;

    [RelayCommand(CanExecute = nameof(CanUseDropboxKeyFile))]
    private Task BrowseKeyFileInDropbox() => ShowDropboxBrowserAsync(forKeyFile: true);

    [RelayCommand]
    private void CloseDropboxBrowser()
    {
        IsDropboxBrowserOpen = false;
        IsBrowsingForFolder = false;
    }

    private async Task ShowDropboxBrowserAsync(bool forKeyFile)
    {
        IsBrowsingForKeyFile = forKeyFile;
        IsDropboxBrowserOpen = true;
        await RefreshDropboxFilesAsync();
    }

    private bool CanGoUp() => DropboxFolder.Length > 0;

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private Task DropboxUp()
    {
        var i = DropboxFolder.LastIndexOf('/');
        return NavigateDropboxAsync(i <= 0 ? "" : DropboxFolder[..i]);
    }

    private async Task NavigateDropboxAsync(string folder)
    {
        DropboxFolder = folder.TrimEnd('/');
        BrowserSelection = null;
        await RefreshDropboxFilesAsync();
    }

    /// <summary>Voltar dentro do navegador: sobe uma pasta; na raiz, fecha.</summary>
    private bool DropboxBrowserBack()
    {
        if (!IsDropboxBrowserOpen) return false;
        if (CanGoUp()) _ = DropboxUpCommand.ExecuteAsync(null);
        else CloseDropboxBrowser();
        return true;
    }

    [RelayCommand]
    private Task RefreshDropboxFiles() => RefreshDropboxFilesAsync();

    private async Task RefreshDropboxFilesAsync()
    {
        if (_services.Dropbox is not { } dropbox) return;
        IsLoadingDropbox = true;
        OpenError = null;
        try
        {
            var items = await dropbox.ListAsync(DropboxFolder.Length == 0 ? "/" : DropboxFolder);
            DropboxFiles.Clear();
            var forKeyFile = IsBrowsingForKeyFile;
            var foldersOnly = IsBrowsingForFolder;
            foreach (var f in items
                         .Where(f => f.IsFolder || (!foldersOnly && IsKdbx(f.Name) != forKeyFile))
                         .OrderBy(f => !f.IsFolder)
                         .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
                DropboxFiles.Add(f);
        }
        catch (StorageAuthRequiredException ex)
        {
            DropboxConnected = false;
            IsDropboxBrowserOpen = false;
            OpenError = ex.Message;
        }
        catch (StorageException ex)
        {
            OpenError = ex.Message;
        }
        finally
        {
            IsLoadingDropbox = false;
            OnPropertyChanged(nameof(ShowDropboxEmpty));
        }
    }

    private static bool IsKdbx(string name) => name.EndsWith(".kdbx", StringComparison.OrdinalIgnoreCase);

    // ---- Conexão (OAuth) ------------------------------------------------------------------------

    private bool CanConnectDropbox() => !IsConnectingDropbox;

    /// <summary>
    /// Abre o navegador na página de autorização do Dropbox e espera o retorno (redirect cadastrado)
    /// ou, sem redirect, o código que o usuário copia.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanConnectDropbox))]
    private async Task ConnectDropbox()
    {
        if (_services.Dropbox is not { } dropbox || Ui is null) return;
        OpenError = null;
        var request = dropbox.Auth.BeginAuthorization();
        var redirect = dropbox.Auth.Options.RedirectUri;

        if (redirect is null)
        {
            // Fluxo "colar código": o Dropbox mostra um código; o app o detecta ao voltar (ou o usuário cola).
            _pendingDropboxRequest = request;
            DropboxCodeInput = "";
            IsAwaitingDropboxCode = true;
            if (!await Ui.OpenBrowserAsync(request.AuthorizeUri))
                StatusMessage = "Abra no navegador: " + request.AuthorizeUri;
            return;
        }

        IsConnectingDropbox = true;
        _connectCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            // Começa a escutar ANTES de abrir o navegador, para não perder o retorno.
            var callbackTask = _services.WaitForOAuthCallback(redirect, _connectCts.Token);
            StatusMessage = "Autorize o acesso no navegador…";
            if (!await Ui.OpenBrowserAsync(request.AuthorizeUri))
                StatusMessage = "Abra no navegador: " + request.AuthorizeUri;

            var callback = await callbackTask;
            await dropbox.Auth.CompleteFromCallbackAsync(request, callback, _connectCts.Token);
            await OnDropboxConnectedAsync();
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Conexão com o Dropbox cancelada.";
        }
        catch (Exception ex) when (ex is StorageAuthRequiredException or StorageException
                                       or System.Net.HttpListenerException)
        {
            OpenError = ex.Message;
        }
        finally
        {
            IsConnectingDropbox = false;
            _connectCts?.Dispose();
            _connectCts = null;
        }
    }

    // ---- Fluxo "colar código" (sem redirect cadastrado) ----------------------------------------

    private Vault.Storage.Dropbox.DropboxAuthorizationRequest? _pendingDropboxRequest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDropboxConnect), nameof(ShowDropboxCodeEntry))]
    public partial bool IsAwaitingDropboxCode { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitDropboxCodeCommand))]
    public partial string DropboxCodeInput { get; set; } = "";

    private bool CanSubmitDropboxCode() => DropboxCodeInput.Trim().Length >= 10 && !IsConnectingDropbox;

    [RelayCommand(CanExecute = nameof(CanSubmitDropboxCode))]
    private async Task SubmitDropboxCode()
    {
        if (_services.Dropbox is not { } dropbox || _pendingDropboxRequest is null) return;
        IsConnectingDropbox = true;
        OpenError = null;
        var code = DropboxCodeInput.Trim();
        try
        {
            await dropbox.Auth.CompleteWithCodeAsync(_pendingDropboxRequest, code);
            _pendingDropboxRequest = null;
            IsAwaitingDropboxCode = false;
            DropboxCodeInput = "";
            // O código já foi usado; não deixa na área de transferência.
            if (Ui is not null && await Ui.GetClipboardTextAsync() is { } clip && clip.Trim() == code)
                await Ui.ClearClipboardAsync();
            await OnDropboxConnectedAsync();
        }
        catch (Exception ex) when (ex is StorageAuthRequiredException or StorageException)
        {
            OpenError = "Código inválido ou expirado. Toque em Conectar para gerar outro.";
        }
        finally
        {
            IsConnectingDropbox = false;
        }
    }

    [RelayCommand]
    private async Task PasteDropboxCode()
    {
        if (Ui is null) return;
        var clip = (await Ui.GetClipboardTextAsync())?.Trim();
        if (string.IsNullOrEmpty(clip)) return;
        DropboxCodeInput = clip;
        if (SubmitDropboxCodeCommand.CanExecute(null)) await SubmitDropboxCodeCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// O app voltou ao primeiro plano. Se estamos esperando o código do Dropbox e há um texto com cara
    /// de código na área de transferência, usa automaticamente.
    /// </summary>
    public async Task OnAppActivatedAsync()
    {
        if (!IsAwaitingDropboxCode || IsConnectingDropbox || Ui is null) return;
        var clip = (await Ui.GetClipboardTextAsync())?.Trim();
        if (clip is null || !LooksLikeDropboxCode(clip)) return;
        DropboxCodeInput = clip;
        await SubmitDropboxCodeCommand.ExecuteAsync(null);
    }

    internal static bool LooksLikeDropboxCode(string s) =>
        s.Length is >= 20 and <= 128 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Botão "Reconectar" do cartão de um banco cuja autorização do Dropbox caiu.</summary>
    [RelayCommand]
    private async Task ReconnectDropbox()
    {
        if (!CanConnectDropbox()) return;
        await ConnectDropboxCommand.ExecuteAsync(null);
        // Sem redirect cadastrado: o código é colado no formulário de abrir banco (aba Dropbox).
        if (IsAwaitingDropboxCode)
        {
            IsDropboxSource = true;
            IsOpenFormVisible = true;
        }
    }

    /// <summary>Recém-conectado: reenvia o que ficou guardado; abre o navegador para escolher o banco se for o caso.</summary>
    private async Task OnDropboxConnectedAsync()
    {
        DropboxConnected = true;
        StatusMessage = "Dropbox conectado.";
        if (Vaults.Any(v => v.NeedsReconnect))
        {
            _reconnectWarned.Clear();
            await SyncPendingAsync();
        }
        if (IsOpenFormVisible && SelectedDropboxFile is null && !IsCreatingVault)
            await ShowDropboxBrowserAsync(forKeyFile: false);
    }

    [RelayCommand]
    private void CancelConnectDropbox() => _connectCts?.Cancel();

    [RelayCommand]
    private async Task DisconnectDropbox()
    {
        if (_services.Dropbox is not { } dropbox) return;
        await dropbox.Auth.SignOutAsync();
        DropboxConnected = false;
        DropboxFiles.Clear();
        SelectedDropboxFile = null;
        IsDropboxBrowserOpen = false;
        StatusMessage = "Dropbox desconectado neste dispositivo.";
    }
}
