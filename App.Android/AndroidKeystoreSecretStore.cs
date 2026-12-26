using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Vault.Storage.Secrets;

namespace Kavra.Android;

/// <summary>
/// Segredos (refresh token do Dropbox) cifrados com uma chave AES-GCM que vive no Android Keystore
/// (hardware/TEE quando disponível) e nunca sai dele. Só o texto cifrado vai para SharedPreferences.
/// A cifra é a do próprio Android — nada implementado aqui.
/// </summary>
public sealed class AndroidKeystoreSecretStore(Context context) : ISecretStore
{
    private const string KeyAlias = "kavra.secrets.v1";
    private const string Prefs = "kavra.secrets";
    private const int GcmTagBits = 128;

    public bool IsPersistent => true;

    private ISharedPreferences Store => context.GetSharedPreferences(Prefs, FileCreationMode.Private)!;

    public Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        var stored = Store.GetString(key, null);
        if (stored is null) return Task.FromResult<string?>(null);
        try
        {
            var parts = stored.Split(':', 2);
            var iv = Convert.FromBase64String(parts[0]);
            var data = Convert.FromBase64String(parts[1]);
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.DecryptMode, GetOrCreateKey(), new GCMParameterSpec(GcmTagBits, iv));
            return Task.FromResult<string?>(System.Text.Encoding.UTF8.GetString(cipher.DoFinal(data)!));
        }
        catch (Exception)
        {
            // Chave apagada (ex.: dados do app limpos parcialmente) ou valor corrompido: trata como ausente.
            Store.Edit()!.Remove(key)!.Apply();
            return Task.FromResult<string?>(null);
        }
    }

    public Task SetAsync(string key, string secret, CancellationToken ct = default)
    {
        var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.EncryptMode, GetOrCreateKey()); // o Keystore gera o IV
        var data = cipher.DoFinal(System.Text.Encoding.UTF8.GetBytes(secret))!;
        var value = Convert.ToBase64String(cipher.GetIV()!) + ":" + Convert.ToBase64String(data);
        Store.Edit()!.PutString(key, value)!.Apply();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        Store.Edit()!.Remove(key)!.Apply();
        return Task.CompletedTask;
    }

    private static IKey GetOrCreateKey()
    {
        var ks = KeyStore.GetInstance("AndroidKeyStore")!;
        ks.Load(null);
        if (ks.GetKey(KeyAlias, null) is { } existing) return existing;

        var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        gen.Init(new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return gen.GenerateKey()!;
    }
}
