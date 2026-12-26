using System;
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

/// <summary>Origem possível da importação: nome, passos para o usuário e o que ela aceita.</summary>
public sealed record ImportSource(string Id, string Name, string Steps, bool AcceptsQr, bool AcceptsText, bool AcceptsFile = false);

/// <summary>Uma conta lida, com a caixa de seleção da tela. <see cref="Note"/> avisa de repetida ou algoritmo sem suporte.</summary>
public sealed partial class ImportRow(OtpAccount account) : ObservableObject
{
    public OtpAccount Account { get; } = account;
    public string Title => Account.DisplayName;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    [ObservableProperty]
    public partial string? Note { get; set; }
}

/// <summary>
/// Importar contas de verificação em lote (2FA): lê QR codes (imagem, área de transferência, câmera) ou texto
/// otpauth://, junta numa lista e cria uma entrada por conta no banco/pasta escolhidos. Lista de origens extensível.
/// </summary>
public partial class MainViewModel
{
    private readonly OtpImportSession _importSession = new();

    public static ImportSource[] ImportSources { get; } =
    [
        new("google", "Google Authenticator",
            "No Google Authenticator, toque em ⋮ › Transferir contas › Exportar contas, escolha as contas e mostre o QR. " +
            "Leia o QR aqui (câmera, imagem ou área de transferência). Se houver vários QR, leia todos: o app avisa quais faltam.",
            AcceptsQr: true, AcceptsText: true),
        new("otpauth", "Texto otpauth:// ou QR avulso",
            "Serve para qualquer app que mostre o QR da conta ao ativar o 2FA, ou exporte endereços otpauth://. " +
            "Leia o QR ou cole o texto (um endereço por linha).",
            AcceptsQr: true, AcceptsText: true),
        new("aegis", "Aegis (Android)",
            "No Aegis, abra ⋮ › Configurações › Exportar, escolha “Texto simples (JSON)” e salve o arquivo. Escolha-o aqui (ou cole o texto). " +
            "Esse arquivo guarda os segredos SEM proteção: apague-o assim que terminar. A exportação criptografada do Aegis não é aberta pelo Kavra.",
            AcceptsQr: false, AcceptsText: true, AcceptsFile: true),
        new("andotp", "andOTP (Android)",
            "No andOTP, abra ⋮ › Backups › Backup em texto simples, salve o arquivo .json e escolha-o aqui (ou cole o texto). " +
            "O arquivo guarda os segredos SEM proteção: apague-o assim que terminar. Backups criptografados (.json.aes) não são abertos.",
            AcceptsQr: false, AcceptsText: true, AcceptsFile: true),
        new("bitwarden", "Bitwarden (JSON)",
            "No Bitwarden, vá em Ferramentas › Exportar cofre, formato “.json” (sem criptografia), e escolha o arquivo aqui. " +
            "Só as contas com chave de autenticação (TOTP) são lidas; senhas e notas ficam de fora. Apague o arquivo depois: ele tem todas as suas senhas.",
            AcceptsQr: false, AcceptsText: true, AcceptsFile: true),
        new("authy", "Authy",
            "O Authy não tem exportação oficial e as ferramentas que existem põem sua conta em risco. O caminho seguro é " +
            "refazer o 2FA de cada serviço: nas configurações de segurança do serviço, gere um novo QR e leia aqui (opção " +
            "“Texto otpauth:// ou QR avulso”). Mantenha o Authy funcionando até conferir que os códigos batem.",
            AcceptsQr: false, AcceptsText: false),
    ];

    [ObservableProperty]
    public partial bool IsImportOpen { get; set; }

    [ObservableProperty]
    public partial ImportSource SelectedImportSource { get; set; } = ImportSources[0];

    public ObservableCollection<ImportRow> ImportRows { get; } = [];
    public ObservableCollection<GroupInfo> ImportGroups { get; } = [];

    [ObservableProperty]
    public partial OpenVault? ImportVault { get; set; }

    [ObservableProperty]
    public partial GroupInfo? ImportGroup { get; set; }

    [ObservableProperty]
    public partial string? ImportMessage { get; set; }

    [ObservableProperty]
    public partial string? ImportError { get; set; }

    [ObservableProperty]
    public partial string? ImportBatchNote { get; set; }

    [ObservableProperty]
    public partial bool IsImporting { get; set; }

    public bool ShowImportPage => !IsExpanded && IsImportOpen;
    public bool ShowImportDialog => IsExpanded && IsImportOpen;
    public bool ImportAcceptsQr => SelectedImportSource.AcceptsQr;
    public bool ImportAcceptsText => SelectedImportSource.AcceptsText;
    public bool ImportAcceptsFile => SelectedImportSource.AcceptsFile;
    public bool ImportCanScanWithCamera => ImportAcceptsQr && CanScanQrWithCamera;
    public bool ImportCanRead => SelectedImportSource.AcceptsQr || SelectedImportSource.AcceptsText || SelectedImportSource.AcceptsFile;
    public bool ImportHasRows => ImportRows.Count > 0;
    public int ImportSelectedCount => ImportRows.Count(r => r.IsSelected);
    public string ImportButtonText => ImportSelectedCount == 1 ? "Importar 1 conta" : $"Importar {ImportSelectedCount} contas";
    public bool ImportCanRun => !IsImporting && ImportVault is not null && ImportSelectedCount > 0;

    partial void OnIsImportOpenChanged(bool value) => NotifyNavigation();

    partial void OnSelectedImportSourceChanged(ImportSource value)
    {
        OnPropertyChanged(nameof(ImportAcceptsQr));
        OnPropertyChanged(nameof(ImportAcceptsText));
        OnPropertyChanged(nameof(ImportAcceptsFile));
        OnPropertyChanged(nameof(ImportCanScanWithCamera));
        OnPropertyChanged(nameof(ImportCanRead));
    }

    partial void OnIsImportingChanged(bool value) => OnPropertyChanged(nameof(ImportCanRun));

    partial void OnImportVaultChanged(OpenVault? value)
    {
        ImportGroups.Clear();
        ImportGroup = null;
        if (value is not null)
        {
            foreach (var g in _vaults.GetGroups(value.Id)) ImportGroups.Add(g);
            ImportGroup = ImportGroups.FirstOrDefault();
        }
        MarkImportRows();
        OnPropertyChanged(nameof(ImportCanRun));
    }

    [RelayCommand]
    private void OpenImport()
    {
        ResetImport();
        ImportVault = Vaults.FirstOrDefault();
        IsImportOpen = true;
    }

    [RelayCommand]
    private void CloseImport()
    {
        IsImportOpen = false;
        ResetImport();
    }

    private void ResetImport()
    {
        _importSession.Clear();
        ImportRows.Clear();
        ImportMessage = ImportError = ImportBatchNote = null;
        NotifyImportRows();
    }

    private void NotifyImportRows()
    {
        OnPropertyChanged(nameof(ImportHasRows));
        OnPropertyChanged(nameof(ImportSelectedCount));
        OnPropertyChanged(nameof(ImportButtonText));
        OnPropertyChanged(nameof(ImportCanRun));
    }

    /// <summary>Marca (e desmarca) as contas que o banco de destino já tem, e as de algoritmo sem suporte.</summary>
    private void MarkImportRows()
    {
        var existing = ImportVault is { } v ? _vaults.GetExistingTotpSecrets(v.Id) : [];
        foreach (var r in ImportRows)
        {
            var dup = existing.Contains(r.Account.SecretBase32);
            if (dup) r.IsSelected = false;
            r.Note = dup ? "Já existe neste banco"
                : r.Account.Algorithm != "SHA1" ? $"Algoritmo {r.Account.Algorithm}: o código ainda não é gerado pelo app"
                : null;
        }
        NotifyImportRows();
    }

    // ---- Leitura ----------------------------------------------------------------------------------------

    private void AddImportText(string? text)
    {
        ImportMessage = ImportError = null;
        if (text is null) { ImportError = "Não encontrei um QR code."; return; }
        try
        {
            var before = ImportRows.Count;
            var r = _importSession.AddText(text);
            foreach (var a in _importSession.Accounts.Skip(before))
            {
                var row = new ImportRow(a);
                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ImportRow.IsSelected)) NotifyImportRows();
                };
                ImportRows.Add(row);
            }
            MarkImportRows();
            ImportBatchNote = _importSession.MissingBatchNote;
            var parts = new System.Collections.Generic.List<string> { r.Added == 1 ? "1 conta lida" : $"{r.Added} contas lidas" };
            if (r.Format is not null) parts[0] += $" ({r.Format})";
            if (r.Duplicates > 0) parts.Add($"{r.Duplicates} já lida(s) antes");
            if (r.Unsupported > 0) parts.Add($"{r.Unsupported} pulada(s): tipo sem suporte (ex.: Steam) ou chave inválida");
            var hotp = _importSession.Accounts.Skip(before).Count(a => !a.IsTotp);
            if (hotp > 0) parts.Add($"{hotp} por contador (HOTP): o app guarda o contador na entrada e o avança a cada código gerado");
            ImportMessage = string.Join(" · ", parts) + ".";
        }
        catch (FormatException ex)
        {
            ImportError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ImportFromImage()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Escolher imagem do QR code", ImagePatterns);
        if (picked is null) return;
        try
        {
            byte[] data;
            if (picked.LocalPath is { } path)
            {
                if (new FileInfo(path).Length > MaxQrImageBytes) { ImportError = "Imagem grande demais."; return; }
                data = await File.ReadAllBytesAsync(path);
            }
            else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
            {
                data = (await docs.DownloadAsync(uri.ToString())).Content;
                if (data.Length > MaxQrImageBytes) { ImportError = "Imagem grande demais."; return; }
            }
            else { ImportError = "Este tipo de arquivo ainda não é suportado nesta plataforma."; return; }

            AddImportText(await Task.Run(() => QrImage.Decode(data)));
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ImportError = $"Não foi possível ler a imagem: {ex.Message}";
        }
    }

    private const long MaxImportFileBytes = 5 * 1024 * 1024;

    /// <summary>Lê um arquivo de exportação (JSON do Aegis, andOTP ou Bitwarden; ou texto com otpauth://).</summary>
    [RelayCommand]
    private async Task ImportFromFile()
    {
        if (Ui is null) return;
        var picked = await Ui.PickFileAsync("Escolher arquivo de exportação", "*.json", "*.txt");
        if (picked is null) return;
        try
        {
            byte[] data;
            if (picked.LocalPath is { } path)
            {
                if (new FileInfo(path).Length > MaxImportFileBytes) { ImportError = "Arquivo grande demais para ser uma exportação de 2FA."; return; }
                data = await File.ReadAllBytesAsync(path);
            }
            else if (picked.DocumentUri is { } uri && _services.Documents is { } docs)
            {
                data = (await docs.DownloadAsync(uri.ToString())).Content;
                if (data.Length > MaxImportFileBytes) { ImportError = "Arquivo grande demais para ser uma exportação de 2FA."; return; }
            }
            else { ImportError = "Este tipo de arquivo ainda não é suportado nesta plataforma."; return; }

            AddImportText(System.Text.Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
            Array.Clear(data);
        }
        catch (Exception ex) when (ex is StorageException or IOException or UnauthorizedAccessException)
        {
            ImportError = $"Não foi possível ler o arquivo: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ImportFromClipboardImage()
    {
        if (Ui is null) return;
        var png = await Ui.GetClipboardImageAsync();
        if (png is null) { ImportError = "Não há imagem na área de transferência."; ImportMessage = null; return; }
        try { AddImportText(await Task.Run(() => QrImage.Decode(png))); }
        catch (InvalidDataException ex) { ImportError = ex.Message; }
    }

    [RelayCommand]
    private async Task ImportFromCamera()
    {
        if (_services.ScanQr is not { } scan) return;
        try
        {
            var text = await scan();
            if (text is not null) AddImportText(text);
        }
        catch (InvalidOperationException ex) { ImportError = ex.Message; }
    }

    [RelayCommand]
    private async Task ImportFromClipboardText()
    {
        if (Ui is null) return;
        var text = await Ui.GetClipboardTextAsync();
        AddImportText(string.IsNullOrWhiteSpace(text) ? "" : text);
    }

    [RelayCommand]
    private void SelectAllImportRows(bool selected)
    {
        foreach (var r in ImportRows.Where(r => r.Note != "Já existe neste banco")) r.IsSelected = selected;
    }

    // ---- Importar ---------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task RunImport()
    {
        if (ImportVault is not { } vault || !ImportCanRun) return;
        IsImporting = true;
        ImportError = null;
        try
        {
            var chosen = ImportRows.Where(r => r.IsSelected).Select(r => r.Account).ToList();
            var result = _vaults.ImportOtpAccounts(vault.Id, ImportGroup?.Id, chosen);
            var report = await SaveVaultAsync(vault.Id);
            RebuildGroupTree();
            RefreshEntries();
            var msg = result.Created == 1 ? "1 conta importada" : $"{result.Created} contas importadas";
            if (result.SkippedExisting > 0) msg += $" ({result.SkippedExisting} já existiam)";
            StatusMessage = msg + "." + report.Suffix;
            CloseImport();
        }
        finally
        {
            IsImporting = false;
        }
    }
}
