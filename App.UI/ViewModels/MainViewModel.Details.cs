using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>Campo personalizado exibido no detalhe; protegido fica oculto até o usuário pedir.</summary>
public sealed partial class CustomFieldItem(CustomFieldInfo info) : ObservableObject
{
    public string Name { get; } = info.Name;
    public bool IsProtected { get; } = info.IsProtected;
    public string? PlainValue { get; } = info.Value;

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    [ObservableProperty]
    public partial string Display { get; set; } = info.IsProtected ? "••••••••••" : info.Value ?? "";
}

/// <summary>
/// Detalhe completo da entrada (como no KeePassXC): grupo, tags, validade, TOTP com contagem regressiva,
/// campos personalizados, anexos e histórico. Segredos só são lidos quando o usuário pede.
/// </summary>
public partial class MainViewModel
{
    private const string FieldMask = "••••••••••";
    public const long MaxAttachmentBytes = 20 * 1024 * 1024;

    [ObservableProperty]
    public partial string DetailGroupPath { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> DetailTags { get; set; } = [];

    public bool DetailHasTags => DetailTags.Count > 0;

    [ObservableProperty]
    public partial string? DetailExpiryText { get; set; }

    /// <summary>Expirada ou vencendo em até 30 dias: destaca em vermelho.</summary>
    [ObservableProperty]
    public partial bool DetailExpiryWarn { get; set; }

    [ObservableProperty]
    public partial string DetailDatesText { get; set; } = "";

    public ObservableCollection<CustomFieldItem> DetailCustomFields { get; } = [];
    public bool DetailHasCustomFields => DetailCustomFields.Count > 0;

    [ObservableProperty]
    public partial IReadOnlyList<AttachmentInfo> DetailAttachments { get; set; } = [];

    public bool DetailHasAttachments => DetailAttachments.Count > 0;

    [ObservableProperty]
    public partial IReadOnlyList<HistoryItem> DetailHistory { get; set; } = [];

    public bool DetailHasHistory => DetailHistory.Count > 0;
    public string DetailHistoryTitle => $"Histórico ({DetailHistory.Count})";

    [ObservableProperty]
    public partial bool IsHistoryOpen { get; set; }

    private void RefreshDetailExtras()
    {
        DetailCustomFields.Clear();
        if (SelectedEntry is not { } entry)
        {
            DetailGroupPath = "";
            DetailTags = [];
            DetailExpiryText = null;
            DetailDatesText = "";
            DetailAttachments = [];
            DetailHistory = [];
            IsHistoryOpen = false;
            StopTotp();
            ResetHotp();
            NotifyDetailExtras();
            return;
        }

        var d = _vaults.GetDetails(entry);
        DetailGroupPath = d.GroupPath;
        DetailTags = d.Tags;
        foreach (var f in d.CustomFields) DetailCustomFields.Add(new CustomFieldItem(f));
        DetailAttachments = d.Attachments;
        DetailHistory = d.HistoryCount > 0 ? _vaults.GetHistory(entry) : [];
        DetailDatesText = $"Criada em {Fmt(d.CreatedUtc)} · alterada em {Fmt(d.ModifiedUtc)}";

        var now = _services.Time.GetUtcNow().UtcDateTime;
        if (d.Expires && d.ExpiryUtc is { } exp)
        {
            var days = (int)Math.Floor((exp - now).TotalDays);
            DetailExpiryWarn = days <= 30;
            DetailExpiryText = exp < now ? $"Expirada em {Fmt(exp)}"
                : days <= 30 ? $"Expira em {Fmt(exp)} ({(days <= 0 ? "hoje" : days == 1 ? "amanhã" : $"{days} dias")})"
                : $"Expira em {Fmt(exp)}";
        }
        else
        {
            DetailExpiryWarn = false;
            DetailExpiryText = null;
        }

        ResetHotp();
        DetailIsHotp = d.IsHotp;
        if (d.HasTotp && !d.IsHotp) StartTotp();
        else StopTotp();
        NotifyDetailExtras();
    }

    private static string Fmt(DateTime utc) => utc.ToLocalTime().ToString("dd/MM/yyyy");

    private void NotifyDetailExtras()
    {
        foreach (var name in new[]
                 {
                     nameof(DetailHasTags), nameof(DetailHasCustomFields), nameof(DetailHasAttachments),
                     nameof(DetailHasHistory), nameof(DetailHistoryTitle), nameof(DetailHasExpiry),
                 })
            OnPropertyChanged(name);
    }

    public bool DetailHasExpiry => DetailExpiryText is not null;

    partial void OnDetailExpiryTextChanged(string? value) => OnPropertyChanged(nameof(DetailHasExpiry));

    // ---- Campos personalizados --------------------------------------------------------------------

    [RelayCommand]
    private void ToggleRevealField(CustomFieldItem item)
    {
        if (SelectedEntry is not { } entry || !item.IsProtected) return;
        item.IsRevealed = !item.IsRevealed;
        item.Display = item.IsRevealed ? _vaults.ReadField(entry, item.Name) : FieldMask;
    }

    [RelayCommand]
    private async Task CopyField(CustomFieldItem item)
    {
        if (SelectedEntry is not { } entry) return;
        var value = item.IsProtected ? _vaults.ReadField(entry, item.Name) : item.PlainValue ?? "";
        if (value.Length == 0)
        {
            StatusMessage = "Campo vazio, nada copiado.";
            return;
        }
        await Clipboard.CopyAsync(value);
        StatusMessage = $"“{item.Name}” copiado." + ClipboardNote("apagado");
    }

    // ---- TOTP -------------------------------------------------------------------------------------

    private System.Threading.ITimer? _totpTimer;

    [ObservableProperty]
    public partial bool DetailHasTotp { get; set; }

    /// <summary>Código em dois blocos ("123 456"); vazio se não deu para calcular.</summary>
    [ObservableProperty]
    public partial string TotpDisplay { get; set; } = "";

    [ObservableProperty]
    public partial string TotpSecondsText { get; set; } = "";

    /// <summary>Fração do período que ainda resta (1 → 0), para a barra de contagem.</summary>
    [ObservableProperty]
    public partial double TotpProgress { get; set; }

    [ObservableProperty]
    public partial string? TotpError { get; set; }

    private string _totpCode = "";

    private void StartTotp()
    {
        DetailHasTotp = true;
        UpdateTotp();
        _totpTimer ??= _services.Time.CreateTimer(_ => Dispatcher.UIThread.Post(UpdateTotp), null,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    private void StopTotp()
    {
        _totpTimer?.Dispose();
        _totpTimer = null;
        _totpCode = "";
        DetailHasTotp = false;
        TotpDisplay = "";
        TotpError = null;
    }

    /// <summary>Recalcula o código (chamado a cada segundo enquanto a entrada com TOTP está aberta).</summary>
    internal void UpdateTotp()
    {
        if (SelectedEntry is not { } entry || !DetailHasTotp) return;
        try
        {
            var t = _vaults.GetTotp(entry, _services.Time.GetUtcNow());
            _totpCode = t.Code;
            TotpDisplay = t.Code.Length >= 6 ? $"{t.Code[..(t.Code.Length / 2)]} {t.Code[(t.Code.Length / 2)..]}" : t.Code;
            TotpSecondsText = $"{t.SecondsRemaining} s";
            TotpProgress = t.SecondsRemaining / (double)t.Period;
            TotpError = null;
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or InvalidOperationException)
        {
            _totpCode = "";
            TotpDisplay = "";
            TotpError = ex.Message;
        }
    }

    // ---- HOTP (código por contador) ---------------------------------------------------------------

    /// <summary>A entrada usa HOTP: o código só muda quando o usuário pede (cada pedido gasta um contador).</summary>
    [ObservableProperty]
    public partial bool DetailIsHotp { get; set; }

    [ObservableProperty]
    public partial string HotpDisplay { get; set; } = "";

    [ObservableProperty]
    public partial string? HotpInfo { get; set; }

    private string _hotpCode = "";

    private void ResetHotp()
    {
        DetailIsHotp = false;
        _hotpCode = "";
        HotpDisplay = "";
        HotpInfo = null;
    }

    /// <summary>Gera o próximo código, avança o contador da entrada e grava o banco (senão o código se repetiria).</summary>
    [RelayCommand]
    private async Task GenerateNextHotp()
    {
        if (SelectedEntry is not { } entry || !DetailIsHotp || IsBusy) return;
        try
        {
            var h = _vaults.NextHotp(entry);
            _hotpCode = h.Code;
            HotpDisplay = h.Code.Length >= 6 ? $"{h.Code[..(h.Code.Length / 2)]} {h.Code[(h.Code.Length / 2)..]}" : h.Code;
            HotpInfo = $"Contador usado: {h.Counter}. O próximo pedido gera outro código.";
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or InvalidOperationException)
        {
            _hotpCode = "";
            HotpDisplay = "";
            HotpInfo = ex.Message;
            return;
        }
        var report = await SaveVaultWithProgressAsync(entry.VaultId, "Gravando o contador do código…");
        if (report.Failed) HotpInfo += $" Atenção: não foi possível gravar o banco ({report.Error}); tente salvar de novo antes de usar o código em outro lugar.";
        else if (report.Suffix.Length > 0) StatusMessage = report.Suffix.Trim();
    }

    [RelayCommand]
    private async Task CopyHotp()
    {
        if (_hotpCode.Length == 0) return;
        await Clipboard.CopyAsync(_hotpCode);
        StatusMessage = "Código copiado." + ClipboardNote("apagado");
    }

    [RelayCommand]
    private async Task CopyTotp()
    {
        if (_totpCode.Length == 0) return;
        await Clipboard.CopyAsync(_totpCode);
        StatusMessage = "Código copiado." + ClipboardNote("apagado");
        if (SelectedEntry is { } e) RememberUse(e);
    }

    // ---- Anexos -----------------------------------------------------------------------------------

    /// <summary>Salva o anexo onde o usuário escolher ("salvar como" do sistema).</summary>
    [RelayCommand]
    private async Task SaveAttachment(AttachmentInfo attachment)
    {
        if (SelectedEntry is not { } entry || Ui is null) return;
        var ext = Path.GetExtension(attachment.Name).TrimStart('.');
        var target = await Ui.CreateFileAsync("Salvar anexo", attachment.Name, ext);
        if (target is null) return;

        var data = _vaults.ReadAttachment(entry, attachment.Name);
        try
        {
            IStorageProvider provider;
            string path;
            if (target.LocalPath is { } local) (provider, path) = (_services.Local, local);
            else if (target.DocumentUri is { } uri && _services.Documents is { } docs) (provider, path) = (docs, uri.ToString());
            else
            {
                StatusMessage = "Este tipo de local ainda não é suportado nesta plataforma.";
                return;
            }
            // O usuário já confirmou a substituição no seletor: grava sobre a versão atual (ou cria).
            var current = await provider.GetVersionAsync(path);
            await provider.UploadAsync(path, data, current);
            StatusMessage = $"Anexo “{attachment.Name}” salvo.";
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Não foi possível salvar o anexo: {ex.Message}";
        }
        finally
        {
            Array.Clear(data);
        }
    }

    // ---- Histórico --------------------------------------------------------------------------------

    [RelayCommand]
    private void ToggleHistory() => IsHistoryOpen = !IsHistoryOpen;

    [RelayCommand]
    private async Task CopyHistoryPassword(HistoryItem item)
    {
        if (SelectedEntry is not { } entry) return;
        var value = _vaults.ReadHistoryField(entry, item.Index);
        if (value.Length == 0)
        {
            StatusMessage = "Esta versão não tinha senha.";
            return;
        }
        await Clipboard.CopyAsync(value);
        StatusMessage = $"Senha de {item.ModifiedUtc.ToLocalTime():dd/MM/yyyy} copiada." + ClipboardNote("apagada");
    }

    [RelayCommand]
    private async Task RestoreHistory(HistoryItem item)
    {
        if (SelectedEntry is not { } entry || IsBusy) return;
        IsBusy = true;
        try
        {
            var restored = _vaults.RestoreHistory(entry, item.Index);
            var report = await SaveVaultWithProgressAsync(entry.VaultId,
                $"Restaurando a versão de {item.ModifiedUtc.ToLocalTime():dd/MM/yyyy}…");
            string message = $"Versão de {item.ModifiedUtc.ToLocalTime():dd/MM/yyyy} restaurada.{report.Suffix}";
            RebuildGroupTree();
            RefreshEntries();
            SelectedEntry = Entries.FirstOrDefault(e => e.VaultId == restored.VaultId && e.EntryId == restored.EntryId);
            IsPasswordRevealed = false;
            DetailPassword = Mask;
            RefreshDetail();
            StatusMessage = message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
