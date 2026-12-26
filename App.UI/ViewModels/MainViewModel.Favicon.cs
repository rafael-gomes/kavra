using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;
using Vault.Core.Icons;

namespace Kavra.ViewModels;

/// <summary>
/// "Baixar ícone do site" no seletor de ícones da entrada: só por toque, depois de um aviso (uma vez, gravado nas
/// configurações) de que o site fica sabendo do pedido. O resultado é a prévia e só vira ícone da entrada ao salvar.
/// </summary>
public partial class MainViewModel
{
    private bool _faviconNoticeAccepted;
    private CancellationTokenSource? _faviconCts;

    [ObservableProperty] public partial bool IsConfirmingFavicon { get; set; }
    [ObservableProperty] public partial bool IsFetchingFavicon { get; set; }

    /// <summary>"Ícone do site baixado": confirmação visível (null = nada a dizer).</summary>
    [ObservableProperty] public partial string? IconPickerNotice { get; set; }

    /// <summary>Disparado quando o ícone do site chegou: a tela volta ao topo, onde está a prévia.</summary>
    public event EventHandler? FaviconDownloaded;

    /// <summary>A entrada tem URL http/https e o app sabe buscar (pastas não têm site).</summary>
    public bool FaviconAvailable => _services.Favicons is not null && _iconGroup is null
        && Uri.TryCreate(EditUrl?.Trim(), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    public bool ShowFaviconButton => FaviconAvailable && !IsConfirmingFavicon && !IsFetchingFavicon;

    partial void OnIsConfirmingFaviconChanged(bool value) => OnPropertyChanged(nameof(ShowFaviconButton));
    partial void OnIsFetchingFaviconChanged(bool value) => OnPropertyChanged(nameof(ShowFaviconButton));

    private void ResetFavicon()
    {
        _faviconCts?.Cancel();
        _faviconCts = null;
        IsConfirmingFavicon = false;
        IsFetchingFavicon = false;
        IconPickerNotice = null;
        OnPropertyChanged(nameof(FaviconAvailable));
        OnPropertyChanged(nameof(ShowFaviconButton));
    }

    [RelayCommand]
    private async Task AskFavicon()
    {
        if (!FaviconAvailable) return;
        if (_faviconNoticeAccepted) await RunFavicon();
        else IsConfirmingFavicon = true;
    }

    [RelayCommand]
    private void CancelFavicon() => IsConfirmingFavicon = false;

    [RelayCommand]
    private async Task ConfirmFavicon()
    {
        _faviconNoticeAccepted = true;
        PersistSettings();
        IsConfirmingFavicon = false;
        await RunFavicon();
    }

    private async Task RunFavicon()
    {
        if (_services.Favicons is not { } source || IsFetchingFavicon || !FaviconAvailable) return;
        var vaultId = IconPickerVaultId;
        var cts = _faviconCts = new CancellationTokenSource();
        IsFetchingFavicon = true;
        IconPickerError = null;
        IconPickerNotice = null;
        try
        {
            var image = await source.FetchAsync(EditUrl.Trim(), cts.Token);
            if (cts.IsCancellationRequested) return;
            byte[] png;
            try
            {
                png = ToIconPng(image.Format == "ico" && IcoReader.ExtractBestPng(image.Data) is { } embedded ? embedded : image.Data);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                IconPickerError = "Não foi possível abrir a imagem do site neste aparelho";
                return;
            }
            IconPickerCustomId = _vaults.AddCustomIcon(vaultId, png);
            IconPickerNotice = "Ícone do site baixado. Toque em “Usar este ícone” para aplicar.";
            FaviconDownloaded?.Invoke(this, EventArgs.Empty);
        }
        catch (FaviconException ex)
        {
            if (!cts.IsCancellationRequested) IconPickerError = ex.Message;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or KeyNotFoundException)
        {
            IconPickerError = "Não foi possível usar a imagem do site";
        }
        finally
        {
            if (ReferenceEquals(_faviconCts, cts))
            {
                _faviconCts = null;
                IsFetchingFavicon = false;
            }
        }
    }
}
