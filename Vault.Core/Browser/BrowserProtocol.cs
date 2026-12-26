using System.Security.Cryptography;

namespace Vault.Core.Browser;

/// <summary>Constantes e provas do protocolo extensão ↔ app.</summary>
public static class BrowserProtocol
{
    public const int Version = 1;

    /// <summary>
    /// Prova de posse da chave de pareamento, amarrada ao handshake (impede relé/MITM do canal):
    /// HMAC-SHA256(chave, transcrição). HMAC aqui é só autenticação do protocolo local.
    /// </summary>
    public static byte[] Proof(byte[] pairingKey, byte[] transcript) => HMACSHA256.HashData(pairingKey, transcript);

    // Códigos de erro devolvidos à extensão.
    public const string ErrLocked = "locked";
    public const string ErrNotAuthenticated = "not-authenticated";
    public const string ErrDenied = "denied";
    public const string ErrBadRequest = "bad-request";
    public const string ErrNotFound = "not-found";
    public const string ErrNoTotp = "no-totp";
    public const string ErrBusy = "busy";
}
