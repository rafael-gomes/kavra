using System;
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
/// Criar um banco novo. Reaproveita o formulário de abrir banco (<see cref="IsCreatingVault"/> troca os
/// campos): nome, onde salvar (arquivo novo ou pasta do Dropbox), senha mestra com confirmação, keyfile
/// opcional e biometria — o resto (provedores, recentes, keyfile, biometria) é o mesmo do "abrir".
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty]
    public partial bool IsCreatingVault { get; set; }

    [ObservableProperty]
    public partial string CreatePasswordConfirm { get; set; } = "";

    /// <summary>Arquivo novo escolhido no "salvar como" do sistema (local ou documento do Android).</summary>
    private PickedFile? _createTarget;

    public string OpenFormTitle => IsCreatingVault ? "Criar banco" : "Abrir banco";
    public string OpenNameLabel => IsCreatingVault ? "Nome do banco" : "Nome de exibição (opcional)";
    public string CreateTargetDisplay => _createTarget?.Name ?? "Nenhum local escolhido";

    public bool ShowOpenLocalFields => IsLocalSource && !IsCreatingVault;
    public bool ShowCreateLocalFields => IsLocalSource && IsCreatingVault;
    public bool ShowDropboxOpenFiles => ShowDropboxFiles && !IsCreatingVault;
    public bool ShowDropboxCreateFolder => ShowDropboxFiles && IsCreatingVault;
    public string CreateDropboxFolderDisplay => DropboxFolder.Length == 0 ? "Dropbox (pasta raiz)" : "Dropbox" + DropboxFolder;

    partial void OnIsCreatingVaultChanged(bool value) => NotifyCreateForm();

    private void NotifyCreateForm()
    {
        foreach (var name in new[]
                 {
                     nameof(OpenFormTitle), nameof(OpenNameLabel), nameof(ShowOpenLocalFields), nameof(ShowCreateLocalFields),
                     nameof(ShowDropboxOpenFiles), nameof(ShowDropboxCreateFolder), nameof(CreateTargetDisplay),
                     nameof(CreateDropboxFolderDisplay),
                 })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ShowCreateForm()
    {
        ShowOpenForm();
        IsCreatingVault = true;
    }

    /// <summary>Enter na senha: abre ou cria, conforme o modo do formulário.</summary>
    [RelayCommand]
    private async Task SubmitOpenForm()
    {
        if (IsCreatingVault) await CreateVaultCommand.ExecuteAsync(null);
        else if (OpenVaultCommand.CanExecute(null)) await OpenVaultCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task ChooseCreateTarget()
    {
        if (Ui is null) return;
        var suggested = SafeFileName(string.IsNullOrWhiteSpace(OpenDisplayName) ? "Meu banco" : OpenDisplayName);
        var picked = await Ui.CreateFileAsync("Salvar o banco KeePass", suggested, "kdbx");
        if (picked is null) return;
        if (picked.LocalPath is null && (picked.DocumentUri is null || _services.Documents is null))
        {
            OpenError = "Este tipo de local ainda não é suportado nesta plataforma.";
            return;
        }
        OpenError = null;
        _createTarget = picked;
        if (string.IsNullOrWhiteSpace(OpenDisplayName))
            OpenDisplayName = Path.GetFileNameWithoutExtension(picked.Name);
        NotifyCreateForm();
    }

    [RelayCommand]
    private Task ChooseCreateDropboxFolder()
    {
        IsBrowsingForFolder = true;
        return ShowDropboxBrowserAsync(forKeyFile: false);
    }

    /// <summary>Navegador do Dropbox em modo "pasta": "Usar esta pasta" confirma a pasta atual.</summary>
    [RelayCommand]
    private void UseDropboxFolder()
    {
        IsBrowsingForFolder = false;
        IsDropboxBrowserOpen = false;
        NotifyCreateForm();
        RequestPasswordFocus();
    }

    [RelayCommand]
    private async Task CreateVault()
    {
        if (IsBusy) return;
        var name = OpenDisplayName.Trim();
        if (name.Length == 0) { OpenError = "Dê um nome ao banco."; return; }

        IStorageProvider provider;
        string path;
        if (IsDropboxSource)
        {
            if (_services.Dropbox is not { } dropbox || !DropboxConnected) { OpenError = "Conecte o Dropbox primeiro."; return; }
            provider = dropbox;
            path = DropboxFolder.TrimEnd('/') + "/" + SafeFileName(name) + ".kdbx";
        }
        else if (_createTarget is null)
        {
            OpenError = "Escolha onde salvar o arquivo do banco.";
            return;
        }
        else if (_createTarget.LocalPath is { } local)
        {
            provider = _services.Local;
            path = local;
        }
        else
        {
            provider = _services.Documents!;
            path = _createTarget.DocumentUri!.ToString();
        }

        if (OpenPassword.Length == 0) { OpenError = "Informe a senha mestra."; return; }
        if (OpenPassword != CreatePasswordConfirm) { OpenError = "As senhas não conferem."; return; }

        OpenError = null;
        IsBusy = true;
        var typedPassword = OpenPassword;
        try
        {
            using var credentials = await BuildCredentialsAsync();
            var vault = await _vaults.CreateAsync(new VaultLocation(provider, path), credentials, name);
            await RegisterOpenedAsync(vault, typedPassword, "criado");
        }
        catch (StorageConflictException)
        {
            OpenError = "Já existe um arquivo com esse nome nesse local. Escolha outro nome ou local.";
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
        catch (InvalidOperationException ex)
        {
            OpenError = ex.Message; // banco com esse caminho já aberto
        }
        catch (InvalidDataException ex)
        {
            OpenError = ex.Message; // keyfile inválido
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = $"Não foi possível gravar o arquivo: {ex.Message}";
        }
        finally
        {
            OpenPassword = "";
            CreatePasswordConfirm = "";
            IsBusy = false;
        }
    }

    private static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string(name.Trim().Select(c => bad.Contains(c) ? '-' : c).ToArray());
        return clean.Length == 0 ? "banco" : clean;
    }
}
