using System.Collections.Generic;
using System.Threading.Tasks;

namespace Kavra.Services;

public enum QuickUnlockState
{
    /// <summary>Plataforma sem biometria (desktop) ou hardware ausente.</summary>
    Unsupported,
    /// <summary>Hardware existe, mas nenhuma digital/rosto cadastrado no sistema.</summary>
    NotEnrolled,
    Available,
}

/// <summary>Resultado do desbloqueio: senhas por banco e bancos cuja chave foi invalidada.</summary>
public sealed record QuickUnlockResult(IReadOnlyDictionary<string, string> Passwords, IReadOnlyList<string> Invalidated)
{
    public static readonly QuickUnlockResult Cancelled = new(new Dictionary<string, string>(), []);
}

/// <summary>
/// Desbloqueio por biometria (digital e/ou rosto). A senha mestra fica cifrada com uma chave do
/// Keystore; a biometria libera a decifragem. Chave do banco: "provedor:caminho".
/// </summary>
public interface IQuickUnlock
{
    QuickUnlockState State { get; }

    bool IsEnrolled(string vaultKey);

    /// <summary>Cadastrado no modo "só biometria forte (digital)"? (false = digital ou rosto, ou não cadastrado.)</summary>
    bool IsStrongOnly(string vaultKey);

    /// <summary>
    /// Pede biometria e guarda a senha. <paramref name="strongOnly"/>: só biometria forte (digital),
    /// chave presa à biometria e invalidada se uma nova digital for cadastrada.
    /// </summary>
    Task<bool> EnrollAsync(string vaultKey, string password, bool strongOnly);

    /// <summary>Um único prompt biométrico libera as senhas de todos os bancos pedidos.</summary>
    Task<QuickUnlockResult> UnlockAsync(IReadOnlyList<string> vaultKeys, string reason);

    void Remove(string vaultKey);
}
