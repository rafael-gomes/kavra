using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Vault.Storage.Secrets;

namespace Kavra.Services;

/// <summary>O prompt de biometria do sistema (macOS: LocalAuthentication).</summary>
public interface IBiometricPrompt
{
    /// <summary>Hardware presente e com biometria cadastrada? (<paramref name="strongOnly"/>: só biometria, sem senha do sistema.)</summary>
    QuickUnlockState GetState();

    /// <summary>Mostra o prompt e devolve true só se o usuário foi autenticado. Cancelar ou errar = false.</summary>
    Task<bool> AuthenticateAsync(string reason, bool strongOnly);
}

/// <summary>
/// Desbloqueio rápido para plataformas sem chave presa à biometria (macOS): a senha mestra fica no cofre de segredos do
/// sistema (Keychain) e só é lida depois de o prompt de biometria aprovar. Nenhuma criptografia própria.
/// Modo padrão: Touch ID <b>ou</b> a senha do usuário do Mac; "só biometria": Touch ID apenas.
/// O índice (quais bancos, em que modo) fica em arquivo, sem segredos, para <see cref="IsEnrolled"/> ser síncrono.
/// </summary>
public sealed class SecretStoreQuickUnlock(IBiometricPrompt prompt, ISecretStore secrets, string indexPath) : IQuickUnlock
{
    private const string Prefix = "quickunlock:";
    private readonly object _gate = new();
    private Dictionary<string, bool>? _index; // vaultKey -> só biometria?

    public QuickUnlockState State => secrets.IsPersistent ? prompt.GetState() : QuickUnlockState.Unsupported;

    public bool IsEnrolled(string vaultKey) { lock (_gate) return Index().ContainsKey(vaultKey); }

    public bool IsStrongOnly(string vaultKey) { lock (_gate) return Index().GetValueOrDefault(vaultKey); }

    public async Task<bool> EnrollAsync(string vaultKey, string password, bool strongOnly)
    {
        if (State != QuickUnlockState.Available) return false;
        if (!await prompt.AuthenticateAsync("Ativar o desbloqueio rápido deste banco", strongOnly)) return false;
        try { await secrets.SetAsync(Prefix + vaultKey, password); }
        catch (Vault.Storage.StorageException) { return false; }
        lock (_gate)
        {
            Index()[vaultKey] = strongOnly;
            Save();
        }
        return true;
    }

    public async Task<QuickUnlockResult> UnlockAsync(IReadOnlyList<string> vaultKeys, string reason)
    {
        List<(string Key, bool Strong)> enrolled;
        lock (_gate)
            enrolled = vaultKeys.Where(Index().ContainsKey).Select(k => (k, Index()[k])).ToList();
        if (enrolled.Count == 0 || State != QuickUnlockState.Available) return QuickUnlockResult.Cancelled;

        // Um prompt só: se algum banco foi cadastrado "só biometria", o prompt exige biometria.
        if (!await prompt.AuthenticateAsync(reason, enrolled.Any(e => e.Strong))) return QuickUnlockResult.Cancelled;

        var passwords = new Dictionary<string, string>();
        var invalidated = new List<string>();
        foreach (var (key, _) in enrolled)
        {
            string? pw;
            try { pw = await secrets.GetAsync(Prefix + key); }
            catch (Vault.Storage.StorageException) { pw = null; }
            if (pw is null) invalidated.Add(key); // item apagado do Keychain: o cadastro não vale mais
            else passwords[key] = pw;
        }
        return new QuickUnlockResult(passwords, invalidated);
    }

    public void Remove(string vaultKey)
    {
        lock (_gate)
        {
            if (Index().Remove(vaultKey)) Save();
        }
        // Apagar do cofre não precisa travar a tela; falha aqui deixaria só um item órfão sem índice.
        _ = Task.Run(async () =>
        {
            try { await secrets.DeleteAsync(Prefix + vaultKey); }
            catch (Exception ex) when (ex is Vault.Storage.StorageException or OperationCanceledException) { }
        });
    }

    private Dictionary<string, bool> Index()
    {
        if (_index is not null) return _index;
        try
        {
            _index = File.Exists(indexPath)
                ? JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(indexPath)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _index = [];
        }
        return _index;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
            var tmp = indexPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_index));
            File.Move(tmp, indexPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem gravar o índice o cadastro se perde ao fechar o app: a pessoa digita a senha de novo. Não derruba nada.
        }
    }
}
