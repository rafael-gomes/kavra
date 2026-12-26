using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Kavra.Services;

namespace Kavra.Android
{
    [Application]
    public class Application : AvaloniaAndroidApplication<App>
    {
        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
        }

        public override void OnCreate()
        {
            // Antes do Avalonia criar o App: o que é específico do Android.
            PlatformHooks.Current = new PlatformHooks
            {
                CreateSecretStore = () => new AndroidKeystoreSecretStore(this),
                DropboxRedirect = _ => DropboxBuildConfig.RedirectEnabled
                    ? new Uri($"{DropboxBuildConfig.RedirectScheme}://oauth2redirect")
                    : null, // sem redirect cadastrado: fluxo "colar código"
                WaitForOAuthCallback = OAuthRedirectBroker.WaitAsync,
                // Seletor do sistema (armazenamento, Google Drive, Dropbox...): URIs content://
                CreateDocumentStorage = () => new AndroidDocumentStorageProvider(this),
                CreateQuickUnlock = () => OperatingSystem.IsAndroidVersionAtLeast(30) ? new AndroidQuickUnlock(this) : null,
                ScanQr = QrScanBroker.ScanAsync,
                KeepScreenOn = KavraActivity.SetKeepScreenOn,
                // Sugestões do autofill na faixa do teclado: Android 11+ (a opção só aparece nas configurações aí).
                SupportsInlineSuggestions = OperatingSystem.IsAndroidVersionAtLeast(30),
            };
            // "Remover animações" do Android (acessibilidade/opções do desenvolvedor) zera a escala: o app também não anima.
            Kavra.Controls.Motion.SystemReducesMotion = () =>
                global::Android.Provider.Settings.Global.GetFloat(ContentResolver,
                    global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
            base.OnCreate();
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            return base.CustomizeAppBuilder(builder)
            .WithKavraFonts();
        }
    }
}
