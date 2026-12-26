using System;
using System.IO;
using Kavra.Services;
using Vault.Core;

namespace Kavra.Desktop.MacOS;

internal static class MacQuickUnlock
{
    /// <summary>Touch ID no macOS; null nas outras plataformas ou se o LocalAuthentication não carregar.</summary>
    public static IQuickUnlock? Create()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var prompt = MacBiometricPrompt.TryCreate();
        // O mesmo cofre (Keychain) que o resto do app usa; sem ele a senha ficaria só em memória e o recurso não faz sentido.
        var secrets = PlatformHooks.Current.CreateSecretStore();
        if (prompt is null || secrets is null) return null;
        return new SecretStoreQuickUnlock(prompt, secrets, Path.Combine(AppPaths.DataDirectory, "quickunlock.json"));
    }
}
