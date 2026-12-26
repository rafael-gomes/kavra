using System;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Services.AutoType;
using Vault.Storage.Dropbox;
using Vault.Storage.Secrets;

namespace Kavra.Services;

/// <summary>
/// O que muda por plataforma. O desktop usa os padrões; o Android troca antes do Avalonia iniciar.
/// </summary>
public sealed class PlatformHooks
{
    public static PlatformHooks Current { get; set; } = new();

    /// <summary>Cofre de segredos do sistema (KWallet, Keychain, Keystore...). Null = só memória.</summary>
    public Func<ISecretStore?> CreateSecretStore { get; init; } = () => (ISecretStore?)SecretToolSecretStore.TryCreate() ?? KeychainSecretStore.TryCreate();

    /// <summary>
    /// Redirect do OAuth do Dropbox para esta plataforma, dado o App key. Null = fluxo "colar código"
    /// (funciona sem nada cadastrado no console do Dropbox).
    /// </summary>
    public Func<string, Uri?> DropboxRedirect { get; init; } = _ => DropboxOptions.DefaultLoopbackRedirect;

    /// <summary>
    /// Provedor para arquivos escolhidos no seletor do sistema que não têm caminho local
    /// (Android: URIs content:// do SAF). Null no desktop, onde o seletor devolve caminhos.
    /// </summary>
    public Func<Vault.Storage.IStorageProvider?> CreateDocumentStorage { get; init; } = () => null;

    /// <summary>Biometria (digital/rosto). Null = não suportado (desktop).</summary>
    public Func<IQuickUnlock?> CreateQuickUnlock { get; init; } = () => null;

    /// <summary>Auto-type (digitar na janela em foco). Null = não suportado (Android).</summary>
    public Func<AutoTypePlatform?> CreateAutoType { get; init; } = () => null;

    /// <summary>
    /// Abre a câmera, lê um QR code e devolve o texto (null se o usuário cancelou). Lança
    /// <see cref="InvalidOperationException"/> com mensagem para o usuário se não der (ex.: permissão negada).
    /// Null = esta plataforma não tem leitura por câmera (desktop).
    /// </summary>
    public Func<Task<string?>>? ScanQr { get; init; }

    /// <summary>Instala/remove o host nativo da extensão de navegador. Null = sem integração (Android).</summary>
    public Func<BrowserHostRegistrar?> CreateBrowserHost { get; init; } = () => null;

    /// <summary>Mantém a tela ligada (true) ou devolve ao normal (false), ex.: na tela "letra por letra". Null = não faz nada.</summary>
    public Action<bool>? KeepScreenOn { get; init; }

    /// <summary>O sistema oferece sugestões de autofill na faixa do teclado (Android 11+).</summary>
    public bool SupportsInlineSuggestions { get; init; }

    /// <summary>Espera o navegador devolver o redirect do OAuth.</summary>
    public Func<Uri, CancellationToken, Task<Uri>> WaitForOAuthCallback { get; init; } =
        LoopbackCallbackListener.WaitForCallbackAsync;
}
