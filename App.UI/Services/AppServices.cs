using System;
using System.Threading;
using System.Threading.Tasks;
using Kavra.Services.AutoType;
using Vault.Core;
using Vault.Storage.Dropbox;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace Kavra.Services;

/// <summary>Dependências do app, montadas uma vez na inicialização (e trocadas nos testes).</summary>
public sealed record AppServices(
    VaultManager Vaults,
    LocalFileStorageProvider Local,
    DropboxStorageProvider? Dropbox,
    RecentVaultsStore Recent,
    TimeProvider Time,
    Func<Uri, CancellationToken, Task<Uri>> WaitForOAuthCallback,
    bool SecretsArePersistent,
    Vault.Storage.IStorageProvider? Documents = null,
    IQuickUnlock? QuickUnlock = null,
    UserSettingsStore? SettingsStore = null,
    AutoTypePlatform? AutoType = null,
    IPwnedRangeSource? Pwned = null,
    Func<Task<string?>>? ScanQr = null,
    KeyFileCache? KeyFiles = null,
    Vault.Core.Browser.PairedClients? Paired = null,
    BrowserHostRegistrar? BrowserHost = null,
    string? BrowserSocketPath = null,
    RecentEntriesStore? RecentEntries = null,
    Vault.Core.Icons.IFaviconSource? Favicons = null)
{
    /// <summary>Provedor pelo id gravado nos recentes ("local", "dropbox", "documento").</summary>
    public Vault.Storage.IStorageProvider? GetProvider(string id) => id switch
    {
        "local" => Local,
        "dropbox" => Dropbox,
        _ when Documents?.ProviderId == id => Documents,
        _ => null,
    };

    public static AppServices CreateDefault()
    {
        var settings = AppSettings.Load();
        var platform = PlatformHooks.Current;
        ISecretStore secrets = platform.CreateSecretStore() ?? new InMemorySecretStore();

        DropboxStorageProvider? dropbox = null;
        if (!string.IsNullOrWhiteSpace(settings.DropboxAppKey))
        {
            var http = DropboxHttp.CreateClient();
            var auth = new DropboxAuth(
                new DropboxOptions(settings.DropboxAppKey, platform.DropboxRedirect(settings.DropboxAppKey)), http, secrets);
            dropbox = new DropboxStorageProvider(auth, http);
        }

        var browserHost = platform.CreateBrowserHost();

        return new AppServices(new VaultManager(new FileOfflineCache(FileOfflineCache.DefaultDirectory)),
            new LocalFileStorageProvider(), dropbox,
            new RecentVaultsStore(RecentVaultsStore.DefaultPath), TimeProvider.System,
            platform.WaitForOAuthCallback, secrets.IsPersistent, platform.CreateDocumentStorage(),
            platform.CreateQuickUnlock(), new UserSettingsStore(UserSettingsStore.DefaultPath), platform.CreateAutoType(),
            new PwnedPasswordsClient(PwnedPasswordsClient.CreateClient()), platform.ScanQr, new KeyFileCache(secrets),
            browserHost is null ? null : new Vault.Core.Browser.PairedClients(secrets), browserHost,
            RecentEntries: new RecentEntriesStore(RecentEntriesStore.DefaultPath),
            Favicons: new Vault.Core.Icons.FaviconFetcher(Vault.Core.Icons.FaviconFetcher.CreateClient()));
    }
}
