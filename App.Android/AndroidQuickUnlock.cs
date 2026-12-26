using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Kavra.Services;
using Authenticators = Android.Hardware.Biometrics.BiometricManagerAuthenticators;

namespace Kavra.Android;

/// <summary>
/// Desbloqueio por biometria com a senha mestra cifrada por uma chave do Android Keystore.
///
/// Dois modos, escolhidos por banco no cadastro:
/// - Padrão: digital OU rosto (o que o usuário cadastrou no Android). O reconhecimento facial da Samsung é
///   "Classe 2" (fraco) e o Android não permite prender uma chave do Keystore a biometria fraca; então a chave
///   exige só o aparelho desbloqueado (setUnlockedDeviceRequired) e o acesso passa pelo prompt biométrico.
/// - Forte: só biometria forte (digital). A chave do Keystore só funciona por 15 s após uma digital válida e é
///   invalidada se uma nova digital for cadastrada.
///
/// Toda a criptografia é do Android (AES-GCM no Keystore).
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
public sealed class AndroidQuickUnlock(Context context) : IQuickUnlock
{
    private const string Prefs = "kavra.quickunlock";
    private const string StandardAlias = "kavra.qu.standard.v1";
    private const string StrongAlias = "kavra.qu.strong.v1";
    private const int StrongValiditySeconds = 15;

    private ISharedPreferences Store => context.GetSharedPreferences(Prefs, FileCreationMode.Private)!;

    public QuickUnlockState State
    {
        get
        {
            // Chamado por bindings da interface: qualquer erro do Android aqui derrubaria o app.
            try
            {
                return Manager()?.CanAuthenticate((int)Authenticators.BiometricWeak) switch
                {
                    BiometricCode.Success => QuickUnlockState.Available,
                    BiometricCode.ErrorNoneEnrolled => QuickUnlockState.NotEnrolled,
                    _ => QuickUnlockState.Unsupported,
                };
            }
            catch (Java.Lang.SecurityException)
            {
                return QuickUnlockState.Unsupported;
            }
        }
    }

    private bool StrongAvailable
    {
        get
        {
            try
            {
                return Manager()?.CanAuthenticate((int)Authenticators.BiometricStrong) == BiometricCode.Success;
            }
            catch (Java.Lang.SecurityException)
            {
                return false;
            }
        }
    }

    private BiometricManager? Manager() => (BiometricManager?)context.GetSystemService(Context.BiometricService);

    public bool IsEnrolled(string vaultKey) => Store.Contains(vaultKey);

    public bool IsStrongOnly(string vaultKey) =>
        Store.GetString(vaultKey, null)?.StartsWith("s:", StringComparison.Ordinal) == true;

    public async Task<bool> EnrollAsync(string vaultKey, string password, bool strongOnly)
    {
        if (State != QuickUnlockState.Available || (strongOnly && !StrongAvailable)) return false;
        if (!await PromptAsync("Ativar desbloqueio por biometria", "Confirme para guardar a senha deste banco", strongOnly))
            return false;
        try
        {
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.EncryptMode, GetOrCreateKey(strongOnly)); // o Keystore gera o IV
            var data = cipher.DoFinal(System.Text.Encoding.UTF8.GetBytes(password))!;
            var value = $"{(strongOnly ? "s" : "p")}:{Convert.ToBase64String(cipher.GetIV()!)}:{Convert.ToBase64String(data)}";
            Store.Edit()!.PutString(vaultKey, value)!.Apply();
            return true;
        }
        catch (Exception ex) when (ex is GeneralSecurityException or Java.Lang.IllegalStateException)
        {
            return false;
        }
    }

    public async Task<QuickUnlockResult> UnlockAsync(IReadOnlyList<string> vaultKeys, string reason)
    {
        var stored = vaultKeys.Select(k => (Key: k, Value: Store.GetString(k, null)))
            .Where(x => x.Value is not null).ToList();
        if (stored.Count == 0 || State != QuickUnlockState.Available) return QuickUnlockResult.Cancelled;

        // Se algum banco foi cadastrado em modo forte, o prompt exige biometria forte.
        var anyStrong = stored.Any(x => x.Value!.StartsWith("s:", StringComparison.Ordinal));
        if (!await PromptAsync(reason, "Use a digital ou o rosto", anyStrong)) return QuickUnlockResult.Cancelled;

        var passwords = new Dictionary<string, string>();
        var invalidated = new List<string>();
        foreach (var (key, value) in stored)
        {
            var parts = value!.Split(':');
            try
            {
                var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
                cipher.Init(CipherMode.DecryptMode, GetOrCreateKey(parts[0] == "s"),
                    new GCMParameterSpec(128, Convert.FromBase64String(parts[1])));
                passwords[key] = System.Text.Encoding.UTF8.GetString(cipher.DoFinal(Convert.FromBase64String(parts[2]))!);
            }
            catch (KeyPermanentlyInvalidatedException)
            {
                invalidated.Add(key); // nova digital cadastrada: a chave forte deixou de existir
            }
            catch (Exception ex) when (ex is GeneralSecurityException or Java.Lang.IllegalStateException)
            {
                invalidated.Add(key);
            }
        }
        return new QuickUnlockResult(passwords, invalidated);
    }

    public void Remove(string vaultKey) => Store.Edit()!.Remove(vaultKey)!.Apply();

    // ---------------------------------------------------------------------------------------------

    private static Task<bool> PromptAsync(string title, string subtitle, bool strongOnly)
    {
        var activity = KavraActivity.Current;
        if (activity is null) return Task.FromResult(false);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = activity.MainExecutor!;
        var prompt = new BiometricPrompt.Builder(activity)
            .SetTitle(title)
            .SetSubtitle(subtitle)
            .SetAllowedAuthenticators((int)(strongOnly ? Authenticators.BiometricStrong : Authenticators.BiometricWeak))
            .SetNegativeButton("Usar senha", executor, new NegativeListener(tcs))
            .SetConfirmationRequired(false) // rosto: abre assim que reconhecer, sem toque extra
            .Build();
        try
        {
            prompt.Authenticate(new CancellationSignal(), executor, new Callback(tcs));
        }
        catch (Java.Lang.Exception)
        {
            tcs.TrySetResult(false); // sem prompt: segue com a senha digitada, sem derrubar o app
        }
        return tcs.Task;
    }

    private static IKey GetOrCreateKey(bool strong)
    {
        var alias = strong ? StrongAlias : StandardAlias;
        var ks = KeyStore.GetInstance("AndroidKeyStore")!;
        ks.Load(null);
        if (ks.GetKey(alias, null) is { } existing) return existing;

        var spec = new KeyGenParameterSpec.Builder(alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .SetUnlockedDeviceRequired(true);
        if (strong)
        {
            spec.SetUserAuthenticationRequired(true)
                .SetUserAuthenticationParameters(StrongValiditySeconds, (int)KeyPropertiesAuthType.BiometricStrong)
                .SetInvalidatedByBiometricEnrollment(true);
        }
        var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        gen.Init(spec.Build());
        return gen.GenerateKey()!;
    }

    private sealed class Callback(TaskCompletionSource<bool> tcs) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) => tcs.TrySetResult(true);

        // Cancelado, muitas tentativas, sem hardware...: segue com a senha digitada.
        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString) =>
            tcs.TrySetResult(false);

        // Uma tentativa falhou (dedo/rosto não reconhecido): o prompt continua aberto.
        public override void OnAuthenticationFailed() { }
    }

    private sealed class NegativeListener(TaskCompletionSource<bool> tcs) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => tcs.TrySetResult(false);
    }
}
