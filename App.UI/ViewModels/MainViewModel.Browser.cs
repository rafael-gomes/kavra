using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core.Browser;

namespace Kavra.ViewModels;

/// <summary>Uma extensão de navegador pareada (para listar e remover nas configurações).</summary>
public sealed record PairedBrowser(string Id, string Name);

/// <summary>
/// Integração com o navegador (desktop): escuta o socket local, onde o host nativo da extensão se conecta, e pede
/// aprovação do usuário para parear uma extensão nova. Desligada por padrão. Ver docs/navegador.md.
/// </summary>
public partial class MainViewModel : IPairingApprover, IBrowserSaveSink
{
    private static readonly TimeSpan PairingTimeout = TimeSpan.FromSeconds(90);

    private BrowserListener? _browserListener;
    private readonly List<BrowserListener> _sandboxListeners = [];
    private TaskCompletionSource<bool>? _pairingAnswer;

    public bool BrowserIntegrationAvailable => _services.Paired is not null && _services.BrowserHost is not null;

    [ObservableProperty]
    public partial bool BrowserIntegrationEnabled { get; set; }

    [ObservableProperty]
    public partial string? BrowserIntegrationInfo { get; set; }

    /// <summary>Pasta da extensão que vem com o instalador (para "Carregar sem compactação" no navegador); null se não achou.</summary>
    public string? BrowserExtensionFolder { get; } = FindExtensionFolder();
    public bool HasBrowserExtensionFolder => BrowserExtensionFolder is not null;

    /// <summary>Onde está a cópia da extensão que cada navegador em Flatpak consegue abrir (a pasta normal ele não enxerga).</summary>
    [ObservableProperty]
    public partial string? SandboxedExtensionFolders { get; set; }

    private static string? FindExtensionFolder()
    {
        // No AppImage a pasta ao lado do executável é temporária: a cópia é feita ao ligar a integração.
        if (Services.AppImage.Current is not null) return Services.NativeHostRegistration.ExtensionCopy(Vault.Core.AppPaths.DataDirectory);
        var exeDir = System.IO.Path.GetDirectoryName(Environment.ProcessPath ?? "");
        string?[] candidates =
        [
            exeDir is null ? null : System.IO.Path.Combine(exeDir, "extensao-navegador"), // Windows, /opt/kavra, ~/.local/opt/kavra
            System.IO.Path.Combine(AppContext.BaseDirectory, "extensao-navegador"),
        ];
        return candidates.FirstOrDefault(c => c is not null && System.IO.File.Exists(System.IO.Path.Combine(c, "manifest.json")));
    }

    public ObservableCollection<PairedBrowser> PairedBrowsers { get; } = [];
    public bool HasPairedBrowsers => PairedBrowsers.Count > 0;

    // Pedido de pareamento em andamento (diálogo por cima de tudo).
    [ObservableProperty]
    public partial bool IsPairingRequestVisible { get; set; }

    [ObservableProperty]
    public partial string PairingClientName { get; set; } = "";

    [ObservableProperty]
    public partial string PairingCode { get; set; } = "";

    partial void OnBrowserIntegrationEnabledChanged(bool value)
    {
        if (_applyingSettings) return;
        PersistSettings();
        ApplyBrowserIntegration();
    }

    /// <summary>Liga ou desliga o servidor local conforme a configuração (chamado na abertura do app e ao mudar a opção).</summary>
    public void ApplyBrowserIntegration()
    {
        if (!BrowserIntegrationAvailable) return;
        StopBrowserListeners();
        BrowserIntegrationInfo = null;
        SandboxedExtensionFolders = null;
        if (BrowserIntegrationEnabled)
        {
            try
            {
                _services.BrowserHost!.Register();
                var server = new BrowserServer(_vaults, _services.Paired!, this, _services.Time, this);
                _browserListener = BrowserListener.TryStart(_services.BrowserSocketPath ?? BrowserListener.DefaultPath(), server);
                if (_browserListener is null)
                    BrowserIntegrationInfo = "Outra janela do Kavra já está atendendo o navegador.";
                else
                    StartSandboxListeners(_browserListener.Path);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
            {
                BrowserIntegrationInfo = "Não foi possível ativar a integração com o navegador.";
            }
        }
        else
        {
            try { _services.BrowserHost!.Unregister(); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        }
        _ = RefreshPairedBrowsersAsync();
    }

    private void StartSandboxListeners(string appSocket)
    {
        var browsers = _services.BrowserHost!.Sandboxed?.Invoke() ?? [];
        foreach (var b in browsers)
        {
            try
            {
                if (BrowserListener.TryStartRelay(b.SocketPath, appSocket) is { } l) _sandboxListeners.Add(l);
            }
            // ArgumentException: caminho maior do que um socket aceita.
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException or ArgumentException)
            {
                BrowserIntegrationInfo = $"Não foi possível ativar a integração com o {b.Name} em Flatpak.";
            }
        }
        if (browsers.Count > 0) SandboxedExtensionFolders = string.Join("\n", browsers.Select(b => $"{b.Name}: {b.ExtensionFolder}"));
    }

    private void StopBrowserListeners()
    {
        foreach (var l in _sandboxListeners) l.Dispose();
        _sandboxListeners.Clear();
        _browserListener?.Dispose();
        _browserListener = null;
    }

    public void DisposeBrowserIntegration()
    {
        StopBrowserListeners();
        _pairingAnswer?.TrySetResult(false);
    }

    private async Task RefreshPairedBrowsersAsync()
    {
        if (_services.Paired is not { } paired) return;
        var list = await paired.ListAsync();
        void Apply()
        {
            PairedBrowsers.Clear();
            foreach (var c in list) PairedBrowsers.Add(new PairedBrowser(c.Id, c.Name));
            OnPropertyChanged(nameof(HasPairedBrowsers));
        }
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) Apply();
        else await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(Apply);
    }

    /// <summary>Chamado pelo servidor (thread de fundo): mostra o diálogo e espera a resposta.</summary>
    async Task<bool> IPairingApprover.ApproveAsync(string clientName, string code, CancellationToken ct)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool busy = false;
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_pairingAnswer is not null) { busy = true; return; } // um pedido por vez
            _pairingAnswer = answer;
            PairingClientName = clientName;
            PairingCode = code;
            IsPairingRequestVisible = true;
        });
        if (busy) return false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PairingTimeout);
        await using (timeout.Token.Register(() => answer.TrySetResult(false)))
        {
            var ok = await answer.Task;
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsPairingRequestVisible = false;
                _pairingAnswer = null;
            });
            if (ok) _ = RefreshPairedBrowsersAfterPairingAsync();
            return ok;
        }
    }

    private async Task RefreshPairedBrowsersAfterPairingAsync()
    {
        await Task.Delay(200); // o servidor grava o pareamento logo depois da resposta
        await RefreshPairedBrowsersAsync();
    }

    /// <summary>"Salvar login" vindo da extensão: abre o formulário de entrada preenchido (o usuário escolhe o banco e confirma).</summary>
    async Task<bool> IBrowserSaveSink.OfferAsync(string url, string title, string userName, string password, CancellationToken ct)
    {
        return await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (IsEditing || IsSavingFromAutofill || !HasVaults) return false;
            BeginSaveFromAutofill(new SaveCandidate(url, title, userName, password), saved =>
                StatusMessage = saved ? "Login do navegador salvo." : "Login do navegador não salvo.");
            return IsSavingFromAutofill;
        });
    }

    [RelayCommand]
    private void ApprovePairing() => _pairingAnswer?.TrySetResult(true);

    [RelayCommand]
    private void DenyPairing() => _pairingAnswer?.TrySetResult(false);

    [RelayCommand]
    private async Task RemovePairedBrowserAsync(PairedBrowser? browser)
    {
        if (browser is null || _services.Paired is not { } paired) return;
        await paired.RemoveAsync(browser.Id);
        await RefreshPairedBrowsersAsync();
        StatusMessage = $"Extensão “{browser.Name}” removida.";
    }
}
