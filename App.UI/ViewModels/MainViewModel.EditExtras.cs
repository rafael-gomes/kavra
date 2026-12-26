using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kavra.Services;
using Vault.Core;
using Vault.Core.Totp;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>Linha editável de campo personalizado.</summary>
public sealed partial class CustomFieldRow : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial bool IsProtected { get; set; }

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }
}

/// <summary>Anexo no formulário: <see cref="Data"/> null = já existe na entrada (não relido até gravar).</summary>
public sealed record AttachmentRow(string Name, long Size, byte[]? Data);

/// <summary>
/// Campos avançados do formulário de entrada: grupo, tags, validade, TOTP, campos personalizados e anexos.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<GroupInfo> EditGroups { get; } = [];

    [ObservableProperty]
    public partial GroupInfo? EditGroup { get; set; }

    [ObservableProperty]
    public partial string NewGroupName { get; set; } = "";

    /// <summary>Tags separadas por vírgula ou ponto e vírgula.</summary>
    [ObservableProperty]
    public partial string EditTags { get; set; } = "";

    [ObservableProperty]
    public partial bool EditExpires { get; set; }

    [ObservableProperty]
    public partial DateTime? EditExpiryDate { get; set; }

    [ObservableProperty]
    public partial string EditTotp { get; set; } = "";

    public ObservableCollection<CustomFieldRow> EditCustomFields { get; } = [];
    public ObservableCollection<AttachmentRow> EditAttachments { get; } = [];

    public bool EditHasAttachments => EditAttachments.Count > 0;

    private string _editTotpInitial = "";
    private DateTime? _editExpiryInitial;

    partial void OnEditVaultChanged(OpenVault? value)
    {
        LoadEditGroups(keepGroupId: null);
        OnPropertyChanged(nameof(ShowVaultPicker));
    }

    private void LoadEditGroups(string? keepGroupId)
    {
        EditGroups.Clear();
        EditGroup = null;
        if (EditVault is null) return;
        foreach (var g in _vaults.GetGroups(EditVault.Id)) EditGroups.Add(g);
        EditGroup = EditGroups.FirstOrDefault(g => g.Id == keepGroupId) ?? EditGroups.FirstOrDefault();
    }

    /// <summary>Preenche os campos avançados (de uma entrada existente ou vazios para uma nova).</summary>
    private void LoadEditExtras(EntryRef? existing)
    {
        EditCustomFields.Clear();
        EditAttachments.Clear();
        NewGroupName = "";
        _editTotpInitial = "";
        EditTotp = "";
        EditTags = "";
        EditExpires = false;
        _editExpiryInitial = null;
        EditExpiryDate = null;
        LoadEditAutoType(existing);
        if (existing is null)
        {
            LoadEditGroups(keepGroupId: null);
            OnPropertyChanged(nameof(EditHasAttachments));
            return;
        }

        var d = _vaults.GetDetails(existing);
        LoadEditGroups(d.GroupId);
        EditTags = string.Join(", ", d.Tags);
        EditExpires = d.Expires;
        _editExpiryInitial = d.ExpiryUtc?.ToLocalTime().Date;
        EditExpiryDate = _editExpiryInitial;
        _editTotpInitial = _vaults.GetTotpSetup(existing) ?? "";
        EditTotp = _editTotpInitial;
        foreach (var f in d.CustomFields)
            EditCustomFields.Add(new CustomFieldRow
            {
                Name = f.Name,
                IsProtected = f.IsProtected,
                Value = f.IsProtected ? _vaults.ReadField(existing, f.Name) : f.Value ?? "",
            });
        foreach (var a in d.Attachments) EditAttachments.Add(new AttachmentRow(a.Name, a.Size, null));
        OnPropertyChanged(nameof(EditHasAttachments));
    }

    private void ClearEditExtras()
    {
        // Valores protegidos e conteúdo de anexos não ficam pendurados no ViewModel.
        EditTotp = "";
        _editTotpInitial = "";
        TotpChoices.Clear();
        OnPropertyChanged(nameof(HasTotpChoices));
        EditCustomFields.Clear();
        EditAttachments.Clear();
        EditGroups.Clear();
        EditGroup = null;
        OnPropertyChanged(nameof(EditHasAttachments));
    }

    /// <summary>Monta a edição completa. Campos que não mudaram vão como "não mexer" (null).</summary>
    private EntryEdit BuildEntryEdit()
    {
        var tags = EditTags.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Só manda a validade se mudou ou se está ligada com data (evita reescrever à toa).
        DateTime? expiryUtc = null;
        if (EditExpires && EditExpiryDate is { } date)
            expiryUtc = _editExpiryInitial == date.Date && !IsNewEntry
                ? null
                : DateTime.SpecifyKind(date.Date.AddHours(23).AddMinutes(59), DateTimeKind.Local).ToUniversalTime();

        return new EntryEdit(
            EditTitle.Trim(), EditUserName.Trim(), EditPassword, EditUrl.Trim(), EditNotes,
            ExtraUrls: EditExtraUrls.ToList(),
            CustomFields: EditCustomFields.Select(r => new CustomFieldEdit(r.Name, r.Value, r.IsProtected)).ToList(),
            Tags: tags,
            Expires: EditExpires,
            ExpiryUtc: expiryUtc,
            GroupId: EditGroup?.Id,
            Totp: EditTotp.Trim() == _editTotpInitial ? null : EditTotp.Trim(),
            Attachments: EditAttachments.Select(a => new AttachmentEdit(a.Name, a.Data)).ToList(),
            AutoType: BuildEditAutoType(),
            Icon: EditIcon,
            Color: EditColor);
    }

    // ---- Grupo ------------------------------------------------------------------------------------

    [RelayCommand]
    private void CreateGroup()
    {
        if (EditVault is null) return;
        try
        {
            var parent = EditGroup?.Id;
            var id = _vaults.CreateGroup(EditVault.Id, NewGroupName, parent);
            NewGroupName = "";
            RebuildGroupTree();
            LoadEditGroups(id);
        }
        catch (ArgumentException ex)
        {
            EditError = ex.Message;
        }
    }

    // ---- Campos personalizados ----------------------------------------------------------------------

    [RelayCommand]
    private void AddCustomField() => EditCustomFields.Add(new CustomFieldRow());

    [RelayCommand]
    private void RemoveCustomField(CustomFieldRow row) => EditCustomFields.Remove(row);

    [RelayCommand]
    private void ToggleCustomFieldReveal(CustomFieldRow row) => row.IsRevealed = !row.IsRevealed;

    // ---- Anexos -----------------------------------------------------------------------------------

    [RelayCommand]
    private async Task AddAttachment()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Anexar arquivo");
        if (picked is null) return;
        try
        {
            byte[] data;
            if (picked.LocalPath is { } path)
            {
                if (new FileInfo(path).Length > MaxAttachmentBytes) { EditError = TooBig(); return; }
                data = await File.ReadAllBytesAsync(path);
            }
            else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
            {
                data = (await docs.DownloadAsync(uri.ToString())).Content;
                if (data.Length > MaxAttachmentBytes) { EditError = TooBig(); return; }
            }
            else
            {
                EditError = "Este tipo de arquivo ainda não é suportado nesta plataforma.";
                return;
            }

            EditError = null;
            var name = picked.Name;
            var old = EditAttachments.FirstOrDefault(a => a.Name == name);
            if (old is not null) EditAttachments.Remove(old); // mesmo nome: substitui
            EditAttachments.Add(new AttachmentRow(name, data.Length, data));
            OnPropertyChanged(nameof(EditHasAttachments));
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException)
        {
            EditError = $"Não foi possível ler o arquivo: {ex.Message}";
        }

        static string TooBig() => $"Anexo grande demais (máximo {MaxAttachmentBytes / 1024 / 1024} MB).";
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentRow row)
    {
        EditAttachments.Remove(row);
        OnPropertyChanged(nameof(EditHasAttachments));
    }

    // ---- QR code do TOTP --------------------------------------------------------------------------

    /// <summary>Contas de um QR de migração do Google Authenticator, para o usuário escolher qual vai nesta entrada.</summary>
    public ObservableCollection<OtpAccount> TotpChoices { get; } = [];

    public bool HasTotpChoices => TotpChoices.Count > 0;

    private static readonly string[] ImagePatterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.gif"];

    /// <summary>Lê o QR code de uma imagem escolhida no seletor de arquivos e preenche a chave TOTP.</summary>
    [RelayCommand]
    private async Task ScanTotpQrFromImage()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Escolher imagem do QR code", ImagePatterns);
        if (picked is null) return;
        try
        {
            byte[] data;
            if (picked.LocalPath is { } path)
            {
                if (new FileInfo(path).Length > MaxQrImageBytes) { EditError = "Imagem grande demais."; return; }
                data = await File.ReadAllBytesAsync(path);
            }
            else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
            {
                data = (await docs.DownloadAsync(uri.ToString())).Content;
                if (data.Length > MaxQrImageBytes) { EditError = "Imagem grande demais."; return; }
            }
            else
            {
                EditError = "Este tipo de arquivo ainda não é suportado nesta plataforma.";
                return;
            }

            var text = await Task.Run(() => QrImage.Decode(data));
            ApplyScannedQr(text);
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EditError = $"Não foi possível ler a imagem: {ex.Message}";
        }
    }

    /// <summary>Lê o QR code da imagem que está na área de transferência (captura de tela) e preenche a chave TOTP.</summary>
    [RelayCommand]
    private async Task ScanTotpQrFromClipboard()
    {
        if (Ui is null) return;
        var png = await Ui.GetClipboardImageAsync();
        if (png is null) { EditError = "Não há imagem na área de transferência."; return; }
        try { ApplyScannedQr(await Task.Run(() => QrImage.Decode(png))); }
        catch (InvalidDataException ex) { EditError = ex.Message; }
    }

    /// <summary>Esta plataforma lê QR code pela câmera (Android).</summary>
    public bool CanScanQrWithCamera => _services.ScanQr is not null;

    /// <summary>Abre a câmera para ler o QR code do TOTP.</summary>
    [RelayCommand]
    private async Task ScanTotpQrFromCamera()
    {
        if (_services.ScanQr is not { } scan) return;
        try
        {
            var text = await scan();
            if (text is null) return; // cancelado
            ApplyScannedQr(text);
        }
        catch (InvalidOperationException ex)
        {
            EditError = ex.Message;
        }
    }

    private const long MaxQrImageBytes = 20 * 1024 * 1024;

    /// <summary>
    /// Trata o texto de um QR code lido (de imagem ou da câmera): <c>otpauth://</c> preenche a chave;
    /// migração do Google Authenticator preenche se tiver uma conta, ou abre a lista para escolher.
    /// </summary>
    internal void ApplyScannedQr(string? text)
    {
        TotpChoices.Clear();
        OnPropertyChanged(nameof(HasTotpChoices));
        switch (QrReader.Classify(text))
        {
            case QrContentKind.OtpAuth:
                EditTotp = text!.Trim();
                EditError = null;
                StatusMessage = "Chave TOTP lida do QR code.";
                break;

            case QrContentKind.Migration:
                try
                {
                    var batch = OtpMigration.Parse(text!);
                    var totps = batch.Accounts.ToList(); // TOTP e HOTP: o app gera os dois
                    EditError = batch.BatchSize > 1
                        ? $"Este é o QR {batch.BatchIndex + 1} de {batch.BatchSize} da exportação; as outras contas estão nos demais QR codes."
                        : null;
                    if (totps.Count == 1) ChooseTotpAccount(totps[0]);
                    else
                    {
                        foreach (var a in totps) TotpChoices.Add(a);
                        OnPropertyChanged(nameof(HasTotpChoices));
                    }
                }
                catch (FormatException ex) { EditError = ex.Message; }
                break;

            default:
                EditError = text is null
                    ? "Não encontrei um QR code nesta imagem."
                    : "Este QR code não é de verificação em duas etapas (otpauth://).";
                break;
        }
    }

    [RelayCommand]
    private void ChooseTotpAccount(OtpAccount account)
    {
        EditTotp = account.ToUri();
        TotpChoices.Clear();
        OnPropertyChanged(nameof(HasTotpChoices));
        StatusMessage = $"Chave TOTP de {account.DisplayName} lida do QR code.";
    }

    [RelayCommand]
    private void DismissTotpChoices()
    {
        TotpChoices.Clear();
        OnPropertyChanged(nameof(HasTotpChoices));
    }
}
