using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vault.Core;
using Vault.Storage;

namespace Kavra.ViewModels;

/// <summary>
/// Criar, editar e excluir entradas. O formulário ocupa a tela inteira no layout compacto e o painel de
/// detalhe no expandido. Gravar = <c>VaultManager.SaveAsync</c> (condicional + merge).
/// </summary>
public partial class MainViewModel
{
    private EntryRef? _editingEntry;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    /// <summary>true = criando uma entrada nova; false = editando a selecionada.</summary>
    [ObservableProperty]
    public partial bool IsNewEntry { get; set; }

    [ObservableProperty]
    public partial OpenVault? EditVault { get; set; }

    [ObservableProperty]
    public partial string EditTitle { get; set; } = "";

    [ObservableProperty]
    public partial string EditUserName { get; set; } = "";

    [ObservableProperty]
    public partial string EditPassword { get; set; } = "";

    [ObservableProperty]
    public partial string EditUrl { get; set; } = "";

    [ObservableProperty]
    public partial string EditNotes { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEditPasswordVisible { get; set; }

    /// <summary>Apps e sites extras associados (campos KP2A_URL*), editáveis no formulário.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> EditExtraUrls { get; } = [];

    [ObservableProperty]
    public partial string NewExtraUrl { get; set; } = "";

    [ObservableProperty]
    public partial string? EditError { get; set; }

    /// <summary>Pede confirmação antes de excluir (segundo toque).</summary>
    [ObservableProperty]
    public partial bool IsConfirmingDelete { get; set; }

    public bool ShowEditPage => !IsExpanded && IsEditing;
    public bool ShowEditPane => IsExpanded && IsEditing;
    public bool CanAddEntry => HasVaults && !IsAutofillPicking;

    /// <summary>Celular: botão "+" flutuante. Desktop: botão "Nova" no cabeçalho da lista.</summary>
    public bool ShowAddFab => CanAddEntry && !IsExpanded;
    public bool ShowAddButton => CanAddEntry && IsExpanded;
    public bool ShowVaultPicker => IsNewEntry && Vaults.Count > 1;
    public string EditTitleHeader => IsNewEntry ? "Nova entrada" : "Editar entrada";

    partial void OnIsEditingChanged(bool value) => NotifyNavigation();

    partial void OnIsNewEntryChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowVaultPicker));
        OnPropertyChanged(nameof(EditTitleHeader));
    }

    [RelayCommand]
    private void NewEntry()
    {
        if (!CanAddEntry) return;
        var filterVault = SelectedVaultFilter?.VaultId;
        EditVault = Vaults.FirstOrDefault(v => v.Id == filterVault) ?? Vaults.FirstOrDefault();
        _editingEntry = null;
        IsNewEntry = true;
        BeginEdit("", "", "", "", "");
        // Com um grupo filtrado, a entrada nova nasce nele.
        if (GroupFilter is { IsRoot: false } g && EditVault?.Id == g.Vault.Id)
            EditGroup = EditGroups.FirstOrDefault(x => x.Id == g.GroupId) ?? EditGroup;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditSelected()
    {
        if (SelectedEntry is not { } e) return;
        _editingEntry = e;
        IsNewEntry = false;
        EditVault = Vaults.FirstOrDefault(v => v.Id == e.VaultId);
        BeginEdit(e.Title, e.UserName, _vaults.ReadField(e, "Password"), e.Url, _vaults.ReadField(e, "Notes"),
            _vaults.GetExtraUrls(e));
    }

    private void BeginEdit(string title, string user, string password, string url, string notes,
        System.Collections.Generic.IEnumerable<string>? extraUrls = null)
    {
        EditExtraUrls.Clear();
        foreach (var u in extraUrls ?? []) EditExtraUrls.Add(u);
        NewExtraUrl = "";
        EditTitle = title;
        EditUserName = user;
        EditPassword = password;
        EditUrl = url;
        EditNotes = notes;
        EditError = null;
        IsEditPasswordVisible = false;
        IsGeneratorOpen = false;
        IsConfirmingDelete = false;
        if (SelectedTab != MainTab.Passwords) SelectedTab = MainTab.Passwords; // editar acontece na aba Senhas
        EditIcon = null;
        EditColor = null;
        LoadEditExtras(_editingEntry);
        _editBaseline = EditSignature();
        IsEditing = true;
    }

    // ---- Descartar alterações sem querer ----------------------------------------------------------------

    private string _editBaseline = "";
    private DateTimeOffset? _discardArmedAt;
    private static readonly TimeSpan DiscardWindow = TimeSpan.FromSeconds(5);

    /// <summary>Resumo de tudo que o formulário de entrada permite mudar (para saber se há alterações não salvas).</summary>
    private string EditSignature() => string.Join("\u001f",
        EditVault?.Id, EditTitle, EditUserName, EditPassword, EditUrl, EditNotes,
        string.Join("\u001e", EditExtraUrls), EditTags, EditTotp, EditExpires, EditExpiryDate?.ToString("O"), EditGroup?.Id,
        EditAutoTypeEnabled, EditAutoTypeSequence, EditAutoTypeWindows,
        string.Join("\u001e", EditCustomFields.Select(f => $"{f.Name}\u001d{f.Value}\u001d{f.IsProtected}")),
        string.Join("\u001e", EditAttachments.Select(a => $"{a.Name}\u001d{a.Size}")),
        EditIcon?.IconId, EditIcon?.CustomIconId, EditColor);

    private bool IsEditDirty => IsEditing && EditSignature() != _editBaseline;

    /// <summary>
    /// "Voltar" com alterações não salvas: o primeiro toque só avisa; o segundo, dentro de 5 s, descarta.
    /// Devolve true quando pode descartar.
    /// </summary>
    private bool ConfirmDiscard(bool dirty, string message)
    {
        if (!dirty) return true;
        var now = _services.Time.GetUtcNow();
        if (_discardArmedAt is { } armed && now - armed <= DiscardWindow)
        {
            _discardArmedAt = null;
            return true;
        }
        _discardArmedAt = now;
        StatusMessage = message;
        return false;
    }

    private void EndEdit(bool saved = false)
    {
        bool wasSaveMode = IsSavingFromAutofill && IsEditing;
        // Não deixa a senha digitada/lida pendurada no ViewModel.
        EditPassword = "";
        EditNotes = "";
        ClearEditExtras();
        EditError = null;
        IsConfirmingDelete = false;
        IsEditing = false;
        _editingEntry = null;
        if (wasSaveMode) FinishSave(saved);
    }

    // ---- Apps e sites associados ------------------------------------------------------------------

    private static readonly string[] ReverseDnsPrefixes =
        ["com", "org", "net", "io", "br", "app", "dev", "co", "me", "ai", "de", "fr", "uk", "us", "it", "es", "pt",
         "jp", "cn", "in", "ru", "edu", "gov", "mobi", "tv", "xyz"];

    /// <summary>
    /// Aceita endereço (https://…), domínio ou nome de pacote Android. Pacote = DNS invertido
    /// (com.empresa.app, br.com.banco): começa por um prefixo como com/org/br. Domínio (gist.example.org,
    /// www.site.com) fica como está.
    /// </summary>
    internal static string NormalizeAddress(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.Contains("://", StringComparison.Ordinal)) return t;
        var parts = t.Split('.');
        bool looksLikePackage = !t.Contains('/') && parts.Length >= 3 && parts.All(p => p.Length > 0) &&
                                t.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_') &&
                                ReverseDnsPrefixes.Contains(parts[0], StringComparer.OrdinalIgnoreCase) &&
                                !ReverseDnsPrefixes.Contains(parts[^1], StringComparer.OrdinalIgnoreCase);
        return looksLikePackage ? "androidapp://" + t : t;
    }

    [RelayCommand]
    private void AddExtraUrl()
    {
        var url = NormalizeAddress(NewExtraUrl);
        if (url.Length == 0) return;
        if (!EditExtraUrls.Contains(url)) EditExtraUrls.Add(url);
        NewExtraUrl = "";
    }

    [RelayCommand]
    private void RemoveExtraUrl(string url) => EditExtraUrls.Remove(url);

    // ---- Gerador de senhas ------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsGeneratorOpen { get; set; }

    [ObservableProperty]
    public partial double GenLength { get; set; } = 20;

    [ObservableProperty]
    public partial bool GenLower { get; set; } = true;

    [ObservableProperty]
    public partial bool GenUpper { get; set; } = true;

    [ObservableProperty]
    public partial bool GenDigits { get; set; } = true;

    [ObservableProperty]
    public partial bool GenSymbols { get; set; } = true;

    [ObservableProperty]
    public partial bool GenExcludeSimilar { get; set; } = true;

    [RelayCommand]
    private void ToggleGenerator() => IsGeneratorOpen = !IsGeneratorOpen;

    // Os padrões do gerador ficam salvos nas configurações.
    partial void OnGenLengthChanged(double value) => OnGeneratorOptionChanged();
    partial void OnGenLowerChanged(bool value) => OnGeneratorOptionChanged();
    partial void OnGenUpperChanged(bool value) => OnGeneratorOptionChanged();
    partial void OnGenDigitsChanged(bool value) => OnGeneratorOptionChanged();
    partial void OnGenSymbolsChanged(bool value) => OnGeneratorOptionChanged();
    partial void OnGenExcludeSimilarChanged(bool value) => OnGeneratorOptionChanged();

    /// <summary>Gera uma senha nova no campo (e a mostra, para o usuário ver o que foi gerado).</summary>
    [RelayCommand]
    private void GeneratePassword()
    {
        var options = new PasswordOptions((int)Math.Round(GenLength), GenLower, GenUpper, GenDigits, GenSymbols,
            GenExcludeSimilar);
        if (!options.HasAnySet)
        {
            EditError = "Marque ao menos um tipo de caractere para gerar a senha.";
            return;
        }
        EditError = null;
        EditPassword = PasswordGenerator.Generate(options);
        IsEditPasswordVisible = true;
    }

    [RelayCommand]
    private void CancelEdit() => EndEdit();

    [RelayCommand]
    private void ToggleEditPasswordVisible() => IsEditPasswordVisible = !IsEditPasswordVisible;

    [RelayCommand]
    private async Task SaveEdit()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            EditError = "Informe um título.";
            return;
        }
        if (EditVault is null) return;
        if (EditExpires && EditExpiryDate is null)
        {
            EditError = "Escolha a data de validade ou desligue a opção.";
            return;
        }

        IsBusy = true;
        var vault = EditVault;
        try
        {
            EntryRef saved;
            var edit = BuildEntryEdit();
            try
            {
                saved = IsNewEntry ? _vaults.CreateEntry(vault.Id, edit) : _vaults.UpdateEntry(_editingEntry!, edit);
            }
            catch (Vault.Core.AutoType.AutoTypeSequenceException ex)
            {
                EditError = "Auto-type: " + ex.Message; // (é um FormatException: tratar antes do TOTP)
                return;
            }
            catch (FormatException)
            {
                EditError = "A chave TOTP é inválida. Use o segredo em base32 ou um endereço otpauth://.";
                return;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or KeyNotFoundException)
            {
                EditError = ex.Message; // nada foi alterado: a edição é validada antes
                return;
            }

            var report = await SaveVaultWithProgressAsync(vault.Id, $"Salvando “{saved.Title}”…");
            string message = report.Failed
                ? $"“{saved.Title}” alterada.{report.Suffix}"
                : $"“{saved.Title}” salva.{report.Suffix}";

            EndEdit(saved: true);
            RebuildGroupTree(); // contagens e grupos novos
            RefreshEntries();
            SelectedEntry = Entries.FirstOrDefault(e => e.VaultId == saved.VaultId && e.EntryId == saved.EntryId);
            RefreshDetail(); // mesma entrada selecionada: o detalhe precisa reler notas/associações
            StatusMessage = message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteEntry()
    {
        if (IsNewEntry || _editingEntry is not { } entry || EditVault is null) return;
        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true; // segundo toque confirma
            return;
        }

        var vault = EditVault;
        IsBusy = true;
        try
        {
            _vaults.DeleteEntry(entry);
            ForgetUse(entry);
            var report = await SaveVaultWithProgressAsync(vault.Id, $"Excluindo “{entry.Title}”…");
            string message = $"“{entry.Title}” excluída.{report.Suffix}";

            EndEdit();
            SelectedEntry = null;
            RebuildGroupTree();
            RefreshEntries();
            StatusMessage = message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
