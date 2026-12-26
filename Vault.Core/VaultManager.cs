using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Utility;
using Vault.Core.Kdbx;
using Vault.Storage;

namespace Vault.Core;

/// <summary>Referência leve a uma entrada, sem a senha. Segura para listar e exibir.</summary>
/// <param name="GroupPath">"Banco / Grupo / Subgrupo" onde a entrada está (a raiz leva o nome de exibição do banco).</param>
/// <param name="IconId">Ícone padrão do KeePass (0–68, <c>PwIcon</c>); 0 = chave (também o "sem escolha").</param>
/// <param name="CustomIconId">Ícone personalizado guardado no banco (hex), ou null.</param>
/// <param name="Color">Cor de fundo da entrada no KDBX ("#RRGGBB"), ou null.</param>
public sealed record EntryRef(Guid VaultId, string VaultName, string EntryId, string Title, string UserName, string Url,
    string GroupPath = "", int IconId = 0, string? CustomIconId = null, string? Color = null);

/// <summary>A senha/keyfile não abre o banco.</summary>
/// <summary>
/// Campos editáveis de uma entrada. Os opcionais seguem a regra "null = não mexer":
/// <see cref="Password"/> (manter a atual), <see cref="ExtraUrls"/>, <see cref="CustomFields"/>
/// (a lista inteira substitui os campos personalizados), <see cref="Tags"/>, <see cref="Expires"/>/<see cref="ExpiryUtc"/>,
/// <see cref="GroupId"/> (mover), <see cref="Totp"/> (segredo base32 ou otpauth://; "" remove) e
/// <see cref="Attachments"/> (a lista inteira substitui os anexos; Data null = manter o existente) e
/// <see cref="AutoType"/> (configuração de auto-type), <see cref="Icon"/> (ícone padrão ou personalizado) e
/// <see cref="Color"/> ("#RRGGBB"; "" remove a cor).
/// </summary>
public sealed record EntryEdit(string Title, string UserName, string? Password, string Url, string Notes,
    IReadOnlyList<string>? ExtraUrls = null, IReadOnlyList<CustomFieldEdit>? CustomFields = null,
    IReadOnlyList<string>? Tags = null, bool? Expires = null, DateTime? ExpiryUtc = null, string? GroupId = null,
    string? Totp = null, IReadOnlyList<AttachmentEdit>? Attachments = null, AutoTypeSettings? AutoType = null,
    EntryIcon? Icon = null, string? Color = null);

/// <summary>Resultado de <see cref="VaultManager.SaveAsync"/>.</summary>
public enum SaveOutcome
{
    /// <summary>Não havia nada novo para enviar nem para baixar.</summary>
    NothingToDo,
    /// <summary>Gravado no serviço remoto (depois de mesclar, se preciso).</summary>
    Synced,
    /// <summary>Só havia novidade no serviço (outro dispositivo gravou): recebida e mesclada, nada enviado.</summary>
    Received,
    /// <summary>Sem acesso ao serviço: gravado só na cópia deste aparelho, a enviar quando houver conexão.</summary>
    SavedOffline,
}

public sealed class VaultAuthenticationException(VaultLocation location, Exception inner)
    : Exception($"Credenciais inválidas para {location}.", inner);

/// <summary>
/// Mantém N bancos KDBX abertos ao mesmo tempo, cada um com credenciais e provedor próprios.
/// Não há conceito de "banco atual": busca e autofill consultam todos.
/// </summary>
public sealed partial class VaultManager : IDisposable
{
    public const int MaxSyncAttempts = 5;

    private readonly IOfflineCache? _cache;

    /// <param name="offlineCache">Cópia local dos bancos remotos (abrir sem internet e sincronizar depois); null = sem cache.</param>
    public VaultManager(IOfflineCache? offlineCache = null) => _cache = offlineCache;

    /// <summary>Cache offline usado por este gerenciador (null se não há).</summary>
    public IOfflineCache? OfflineCache => _cache;

    private readonly object _gate = new();
    private readonly List<OpenVault> _vaults = [];
    private readonly Dictionary<Guid, SemaphoreSlim> _saveLocks = [];

    public event EventHandler? VaultsChanged;

    public IReadOnlyList<OpenVault> OpenVaults
    {
        get { lock (_gate) return _vaults.ToList(); }
    }

    /// <summary>
    /// Baixa e abre um banco existente. Sem acesso ao serviço remoto, abre a cópia offline (se o cache está ligado
    /// e já houve uma abertura/gravação com conexão); nesse caso <see cref="OpenVault.IsOffline"/> fica true.
    /// </summary>
    public async Task<OpenVault> OpenAsync(VaultLocation location, VaultCredentials credentials,
        string? displayName = null, CancellationToken ct = default)
    {
        EnsureNotOpen(location);
        var uiContext = SynchronizationContext.Current; // antes do primeiro await: é a thread da interface
        var provider = location.Provider;
        CachedVault? offline = null;
        var authLost = false;
        DownloadedFile file;
        try
        {
            file = await provider.DownloadAsync(location.Path, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (UsesCache(provider) && IsUnavailable(ex, ct))
        {
            authLost = ex is StorageAuthRequiredException;
            offline = await _cache!.LoadAsync(provider.ProviderId, location.Path, ct).ConfigureAwait(false);
            if (offline is null) throw; // nunca abriu com conexão neste aparelho: não há cópia
            file = new DownloadedFile(offline.Content, offline.BaseVersion);
        }
        var name = displayName ?? Path.GetFileNameWithoutExtension(location.Path);

        // A derivação Argon2 é cara; tira da thread de UI.
        var db = await Task.Run(() =>
        {
            try
            {
                return KdbxSerializer.Load(file.Content, credentials.ToCompositeKey(), name);
            }
            catch (InvalidCompositeKeyException ex)
            {
                throw new VaultAuthenticationException(location, ex);
            }
        }, ct).ConfigureAwait(false);

        var vault = new OpenVault(Guid.NewGuid(), name, location, db, file.Version, uiContext);
        if (offline is not null)
        {
            vault.IsOffline = true;
            vault.NeedsReconnect = authLost;
            if (offline.Pending)
            {
                vault.HasPendingChanges = true;
                db.Modified = true; // as alterações pendentes já estão na cópia; a próxima gravação as envia
            }
        }
        else if (UsesCache(provider))
        {
            await AdoptCacheAsync(vault, file, ct).ConfigureAwait(false);
        }
        return Register(vault);
    }

    /// <summary>
    /// Abriu com conexão: se sobrou uma cópia com alterações que nunca foram enviadas (app fechado offline),
    /// mescla essas alterações no banco recém-baixado; senão, atualiza a cópia offline.
    /// </summary>
    private async Task AdoptCacheAsync(OpenVault vault, DownloadedFile file, CancellationToken ct)
    {
        var provider = vault.Location.Provider;
        var prior = await _cache!.LoadAsync(provider.ProviderId, vault.Location.Path, ct).ConfigureAwait(false);
        if (prior is { Pending: true })
        {
            try
            {
                await Task.Run(() => MergeRemoteInto(vault, prior.Content), ct).ConfigureAwait(false);
                vault.HasPendingChanges = true;
                var merged = await Task.Run(() => KdbxSerializer.Save(vault.Database), ct).ConfigureAwait(false);
                await _cache.StoreAsync(provider.ProviderId, vault.Location.Path, merged, file.Version, true, ct)
                    .ConfigureAwait(false);
            }
            catch (VaultAuthenticationException)
            {
                // A senha mudou desde a gravação offline: não dá para mesclar. A cópia pendente fica intocada.
            }
            return;
        }
        await _cache.StoreAsync(provider.ProviderId, vault.Location.Path, file.Content, file.Version, false, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Cria um banco novo (KDBX 4 + Argon2id) no provedor e já o deixa aberto.</summary>
    public async Task<OpenVault> CreateAsync(VaultLocation location, VaultCredentials credentials, string name,
        CancellationToken ct = default)
    {
        EnsureNotOpen(location);
        var uiContext = SynchronizationContext.Current;
        var db = KdbxSerializer.CreateNew(credentials.ToCompositeKey(), name);
        var bytes = await Task.Run(() => KdbxSerializer.Save(db), ct).ConfigureAwait(false);
        var version = await location.Provider.UploadAsync(location.Path, bytes, expectedVersion: null, ct)
            .ConfigureAwait(false);
        db.Modified = false;
        if (UsesCache(location.Provider))
            await _cache!.StoreAsync(location.Provider.ProviderId, location.Path, bytes, version, false, ct)
                .ConfigureAwait(false);
        return Register(new OpenVault(Guid.NewGuid(), name, location, db, version, uiContext));
    }

    /// <summary>Máximo do nome de exibição de um banco.</summary>
    public const int MaxDisplayNameLength = 80;

    /// <summary>
    /// Troca o nome de exibição do banco aberto. Só o app usa esse nome: o arquivo e o grupo raiz do KDBX não mudam
    /// (nada é gravado). Devolve o nome aplicado (sem espaços nas pontas).
    /// </summary>
    public string Rename(Guid vaultId, string displayName)
    {
        var name = NormalizeDisplayName(displayName);
        Get(vaultId).DisplayName = name;
        return name;
    }

    /// <summary>Nome de exibição válido: sem espaços nas pontas, não vazio, até <see cref="MaxDisplayNameLength"/>.</summary>
    public static string NormalizeDisplayName(string displayName)
    {
        var name = (displayName ?? "").Trim();
        if (name.Length == 0) throw new ArgumentException("O nome do banco não pode ficar vazio.", nameof(displayName));
        if (name.Length > MaxDisplayNameLength)
            throw new ArgumentException($"O nome do banco pode ter até {MaxDisplayNameLength} caracteres.", nameof(displayName));
        return name;
    }

    public void Close(Guid vaultId)
    {
        OpenVault vault;
        lock (_gate)
        {
            vault = _vaults.Single(v => v.Id == vaultId);
            _vaults.Remove(vault);
            _saveLocks.Remove(vaultId);
        }
        vault.Database.Close(); // descarta a chave e o conteúdo protegido
        VaultsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Fecha todos (bloqueio por inatividade, app em segundo plano).</summary>
    public void CloseAll()
    {
        foreach (var v in OpenVaults) Close(v.Id);
    }

    /// <summary>Busca unificada em todos os bancos abertos (título, usuário, URL, notas, tags).</summary>
    public IReadOnlyList<EntryRef> Search(string query)
    {
        var q = query.Trim();
        return AllEntries()
            .Where(x => q.Length == 0 || Matches(x.Entry, q))
            .Select(x => ToRef(x.Vault, x.Entry))
            .ToList();
    }

    /// <summary>Prefixo dos campos extras com endereços associados (convenção do Keepass2Android).</summary>
    public const string ExtraUrlPrefix = "KP2A_URL";

    /// <summary>
    /// Entradas associadas ao endereço pedido, em todos os bancos: site (host igual ou domínio pai) ou app
    /// (<c>androidapp://pacote</c>, igualdade exata). Vale o campo URL e os campos extras KP2A_URL*.
    /// Base para o autofill.
    /// </summary>
    public IReadOnlyList<EntryRef> FindByUrl(string url)
    {
        if (ParseAddress(url) is not { } request) return [];
        return AllEntries()
            .Where(x => AddressesOf(x.Entry).Any(a => ParseAddress(a) is { } c && AddressMatches(c, request)))
            .Select(x => ToRef(x.Vault, x.Entry))
            .ToList();
    }

    /// <summary>Endereços extras (apps e sites) associados à entrada, além do campo URL.</summary>
    public IReadOnlyList<string> GetExtraUrls(EntryRef entry)
    {
        var (_, pe) = Resolve(entry);
        return ExtraUrlsOf(pe);
    }

    /// <summary>
    /// Associa o endereço (site ou app) à entrada, para o autofill achá-la ali. Usa o campo URL se estiver
    /// vazio; senão acrescenta um campo extra KP2A_URL_n. Retorna false se já estava associado.
    /// </summary>
    public bool AssociateUrl(EntryRef entry, string url)
    {
        var (vault, pe) = Resolve(entry);
        if (ParseAddress(url) is not { } wanted) return false;
        if (AddressesOf(pe).Any(a => ParseAddress(a) is { } c && AddressMatches(c, wanted))) return false;

        var db = vault.Database;
        pe.CreateBackup(db);
        if (pe.Strings.ReadSafe(PwDefs.UrlField).Length == 0)
            pe.Strings.Set(PwDefs.UrlField, new ProtectedString(db.MemoryProtection.ProtectUrl, url));
        else
            WriteExtraUrls(pe, [.. ExtraUrlsOf(pe), url]);
        pe.Touch(true, false);
        db.Modified = true;
        return true;
    }

    private static List<string> ExtraUrlsOf(PwEntry pe) =>
        pe.Strings.Where(kv => kv.Key.StartsWith(ExtraUrlPrefix, StringComparison.Ordinal))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value.ReadString().Trim())
            .Where(v => v.Length > 0)
            .ToList();

    private static IEnumerable<string> AddressesOf(PwEntry pe) =>
        ExtraUrlsOf(pe).Prepend(pe.Strings.ReadSafe(PwDefs.UrlField));

    private static void WriteExtraUrls(PwEntry pe, IEnumerable<string> urls)
    {
        foreach (var key in pe.Strings.Select(kv => kv.Key)
                     .Where(k => k.StartsWith(ExtraUrlPrefix, StringComparison.Ordinal)).ToList())
            pe.Strings.Remove(key);
        int n = 1;
        foreach (var u in urls.Select(u => u.Trim()).Where(u => u.Length > 0).Distinct())
            pe.Strings.Set($"{ExtraUrlPrefix}_{n++}", new ProtectedString(false, u));
    }

    /// <summary>Lê um campo (inclusive protegido) sob demanda. Não guarde o retorno mais que o necessário.</summary>
    public string ReadField(EntryRef entry, string fieldName = PwDefs.PasswordField)
    {
        var (_, pe) = Resolve(entry);
        return pe.Strings.ReadSafe(fieldName);
    }

    public EntryRef AddEntry(Guid vaultId, string title, string userName, ReadOnlySpan<char> password, string url = "",
        string notes = "") =>
        CreateEntry(vaultId, new EntryEdit(title, userName, password.ToString(), url, notes));

    /// <summary>Cria uma entrada com todos os campos de <paramref name="edit"/> (senha obrigatória; sem histórico).</summary>
    public EntryRef CreateEntry(Guid vaultId, EntryEdit edit)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        ValidateEdit(db, null, edit);
        var group = edit.GroupId is { } gid ? FindGroupOrThrow(db, gid) : db.RootGroup;
        var pe = new PwEntry(true, true);
        ApplyEdit(vault, pe, edit with { Password = edit.Password ?? "" });
        group.AddEntry(pe, true);
        db.Modified = true;
        return ToRef(vault, pe);
    }

    /// <summary>
    /// Edita uma entrada de uma vez. Só cria histórico/marca alteração se algo mudou.
    /// </summary>
    public EntryRef UpdateEntry(EntryRef entry, EntryEdit edit)
    {
        var (vault, pe) = Resolve(entry);
        var db = vault.Database;
        ValidateEdit(db, pe, edit);
        // Mudar só o grupo é "mover", não "editar": não gera histórico nem mexe na data de modificação.
        bool contentChanged = WouldChange(pe, edit with { GroupId = null });
        bool moves = edit.GroupId is { } gid0 && pe.ParentGroup?.Uuid.ToHexString() != gid0;
        if (!contentChanged && !moves) return ToRef(vault, pe);

        if (contentChanged)
        {
            pe.CreateBackup(db);
            ApplyEdit(vault, pe, edit);
            pe.Touch(true, false);
        }
        if (moves)
        {
            var target = FindGroupOrThrow(db, edit.GroupId!);
            pe.ParentGroup?.Entries.Remove(pe);
            target.AddEntry(pe, true, true);
        }
        db.Modified = true;
        return ToRef(vault, pe);
    }

    /// <summary>
    /// Exclui uma entrada: se o banco usa lixeira, move para ela (recuperável); se já está na lixeira
    /// ou a lixeira está desligada, apaga de vez e registra a exclusão para o merge propagar.
    /// </summary>
    public void DeleteEntry(EntryRef entry)
    {
        var (vault, pe) = Resolve(entry);
        var db = vault.Database;
        var parent = pe.ParentGroup;
        if (parent is null) return;

        var bin = EnsureRecycleBin(db);

        if (bin is not null && !pe.IsContainedIn(bin))
        {
            parent.Entries.Remove(pe);
            RememberOrigin(pe.PreviousParentGroup = parent.Uuid, pe.CustomData); // "Restaurar" devolve ao lugar certo
            bin.AddEntry(pe, true, true);
            pe.Touch(false);
        }
        else
        {
            parent.Entries.Remove(pe);
            db.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
        }
        db.Modified = true;
    }

    public void UpdateField(EntryRef entry, string fieldName, string value)
    {
        var (vault, pe) = Resolve(entry);
        pe.CreateBackup(vault.Database);
        bool protect = fieldName == PwDefs.PasswordField || pe.Strings.GetSafe(fieldName).IsProtected;
        pe.Strings.Set(fieldName, new ProtectedString(protect, value));
        pe.Touch(true, false);
        vault.Database.Modified = true;
    }

    /// <summary>
    /// Sincroniza e grava: baixa a versão remota, mescla (merge nativo do KeePassLib, modo Synchronize)
    /// se ela mudou, e envia condicionalmente à versão baixada. Se outro cliente gravar no meio, repete.
    /// Sem acesso ao serviço e com o cache offline ligado, guarda as alterações só neste aparelho
    /// (<see cref="SaveOutcome.SavedOffline"/>); a próxima chamada com conexão mescla e envia.
    /// </summary>
    public async Task<SaveOutcome> SaveAsync(Guid vaultId, CancellationToken ct = default)
    {
        var vault = Get(vaultId);
        SemaphoreSlim saveLock;
        lock (_gate) saveLock = _saveLocks[vaultId];

        await saveLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var provider = vault.Location.Provider;
            var path = vault.Location.Path;
            for (int attempt = 1; attempt <= MaxSyncAttempts; attempt++)
            {
                DownloadedFile remote;
                try
                {
                    remote = await provider.DownloadAsync(path, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (UsesCache(provider) && IsUnavailable(ex, ct))
                {
                    return await SaveOfflineAsync(vault, ex, ct).ConfigureAwait(false);
                }

                if (remote.Version == vault.KnownRemoteVersion && !vault.HasUnsavedChanges)
                {
                    vault.IsOffline = false; // o serviço respondeu e nada mudou
                    vault.NeedsReconnect = false;
                    vault.HasPendingChanges = false;
                    vault.LastCheckedAt = DateTime.Now;
                    return SaveOutcome.NothingToDo;
                }

                if (remote.Version != vault.KnownRemoteVersion)
                {
                    var hadLocalChanges = await Task.Run(() => MergeRemoteInto(vault, remote.Content), ct).ConfigureAwait(false);
                    if (!hadLocalChanges)
                    {
                        // Só havia novidade no serviço (outro dispositivo gravou): basta baixar, sem reenviar.
                        vault.KnownRemoteVersion = remote.Version;
                        vault.Database.Modified = false;
                        vault.IsOffline = false;
                        vault.NeedsReconnect = false;
                        vault.HasPendingChanges = false;
                        if (UsesCache(provider))
                            await _cache!.StoreAsync(provider.ProviderId, path, remote.Content, remote.Version, false, ct)
                                .ConfigureAwait(false);
                        vault.LastCheckedAt = DateTime.Now;
                        return SaveOutcome.Received;
                    }
                }

                try
                {
                    // Desmarca ANTES de gerar os bytes: o que o usuário mudar durante o envio não está neles e precisa
                    // continuar contando como não gravado (a próxima gravação leva).
                    vault.Database.Modified = false;
                    byte[] bytes;
                    try
                    {
                        bytes = await Task.Run(() => KdbxSerializer.Save(vault.Database), ct).ConfigureAwait(false);
                        vault.KnownRemoteVersion = await provider.UploadAsync(path, bytes, remote.Version, ct)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        vault.Database.Modified = true; // não foi enviado
                        throw;
                    }
                    vault.IsOffline = false;
                    vault.NeedsReconnect = false;
                    vault.HasPendingChanges = false;
                    vault.PreviousKey = null; // a chave nova já está no serviço
                    if (UsesCache(provider))
                        await _cache!.StoreAsync(provider.ProviderId, path, bytes, vault.KnownRemoteVersion, false, ct)
                            .ConfigureAwait(false);
                    vault.LastCheckedAt = DateTime.Now;
                    return SaveOutcome.Synced;
                }
                catch (StorageConflictException) when (attempt < MaxSyncAttempts)
                {
                    // Alguém gravou entre o download e o upload: baixa de novo e mescla.
                    // O estado local já contém o merge anterior; mesclar de novo é idempotente.
                }
                catch (Exception ex) when (UsesCache(provider) && IsUnavailable(ex, ct))
                {
                    return await SaveOfflineAsync(vault, ex, ct).ConfigureAwait(false);
                }
            }
            throw new InvalidOperationException("Sincronização não concluída."); // inalcançável: a última tentativa propaga o conflito
        }
        finally
        {
            saveLock.Release();
        }
    }

    /// <summary>Sem serviço: guarda o estado atual na cópia offline como "pendente".</summary>
    private async Task<SaveOutcome> SaveOfflineAsync(OpenVault vault, Exception cause, CancellationToken ct)
    {
        vault.IsOffline = true;
        vault.NeedsReconnect = cause is StorageAuthRequiredException;
        if (!vault.HasUnsavedChanges) return SaveOutcome.NothingToDo;
        // Uma troca de senha só vale depois de enviada: a cópia offline cifrada com a chave nova não abriria o remoto.
        if (vault.PreviousKey is not null)
            throw new StorageUnavailableException("Sem conexão: a troca de senha só vale depois de enviada.");

        var bytes = await Task.Run(() => KdbxSerializer.Save(vault.Database), ct).ConfigureAwait(false);
        var provider = vault.Location.Provider;
        var stored = await _cache!.StoreAsync(provider.ProviderId, vault.Location.Path, bytes,
            vault.KnownRemoteVersion, true, ct).ConfigureAwait(false);
        if (!stored)
            throw new StorageUnavailableException("Sem conexão e não foi possível guardar a cópia offline neste aparelho.");
        vault.HasPendingChanges = true; // Database.Modified continua true: a próxima gravação com conexão envia
        return SaveOutcome.SavedOffline;
    }

    private bool UsesCache(IStorageProvider provider) => _cache is { Enabled: true } && provider.ProviderId != "local";

    /// <summary>O serviço não pôde ser alcançado (sem internet, tempo esgotado, sem login, arquivo inacessível)?</summary>
    private static bool IsUnavailable(Exception ex, CancellationToken ct) => ex switch
    {
        StorageUnavailableException or StorageAuthRequiredException => true,
        OperationCanceledException and not TaskCanceledException => false,
        IOException => true,                                       // documento do Android (Drive offline etc.)
        _ => NetworkErrors.IsNetworkFailure(ex, ct),               // HttpRequestException, WebException, Java.Net.*...
    };

    public void Dispose() => CloseAll();

    // ----------------------------------------------------------------------------------------------

    /// <summary>Mescla o conteúdo remoto no banco aberto. Devolve se já havia alterações locais não gravadas.</summary>
    private static bool MergeRemoteInto(OpenVault vault, byte[] remoteContent)
    {
        // O remoto precisa abrir com a mesma chave. Se a senha mudou em outro cliente, isso falha
        // de propósito: o usuário tem de reabrir o banco com a senha nova.
        PwDatabase remoteDb;
        try
        {
            remoteDb = KdbxSerializer.Load(remoteContent, vault.Database.MasterKey, vault.DisplayName);
        }
        catch (Exception ex) when (ex is not InvalidCompositeKeyException and not OperationCanceledException)
        {
            // Arquivo vazio, cortado ou ainda sendo escrito (cliente do Drive/Dropbox no meio da cópia): não mexe
            // em nada e deixa tentar de novo. Nunca sobrescreve o que está no serviço.
            throw new InvalidOperationException(
                "O arquivo no serviço parece incompleto (talvez ainda sendo sincronizado). Tente de novo em instantes.", ex);
        }
        catch (InvalidCompositeKeyException ex)
        {
            // Troca de senha ainda não enviada: o remoto continua com a chave antiga.
            if (vault.PreviousKey is null) throw new VaultAuthenticationException(vault.Location, ex);
            try
            {
                remoteDb = KdbxSerializer.Load(remoteContent, vault.PreviousKey, vault.DisplayName);
            }
            catch (InvalidCompositeKeyException)
            {
                throw new VaultAuthenticationException(vault.Location, ex);
            }
        }

        try
        {
            // Lido só agora: abrir o remoto deriva a chave (demora) e o usuário pode ter mudado algo nesse meio-tempo.
            var hadLocalChanges = vault.HasUnsavedChanges;
            vault.Database.MergeIn(remoteDb, PwMergeMethod.Synchronize, null);
            vault.Database.Modified = true;
            return hadLocalChanges;
        }
        finally
        {
            remoteDb.Close();
        }
    }

    private OpenVault Register(OpenVault vault)
    {
        lock (_gate)
        {
            _vaults.Add(vault);
            _saveLocks[vault.Id] = new SemaphoreSlim(1, 1);
        }
        VaultsChanged?.Invoke(this, EventArgs.Empty);
        return vault;
    }

    private void EnsureNotOpen(VaultLocation location)
    {
        lock (_gate)
        {
            if (_vaults.Any(v => v.Location.Provider.ProviderId == location.Provider.ProviderId &&
                                 v.Location.Path == location.Path))
                throw new InvalidOperationException($"O banco {location} já está aberto.");
        }
    }

    private OpenVault Get(Guid vaultId)
    {
        lock (_gate) return _vaults.FirstOrDefault(v => v.Id == vaultId)
                            ?? throw new KeyNotFoundException($"Banco {vaultId} não está aberto.");
    }

    private (OpenVault, PwEntry) Resolve(EntryRef entry)
    {
        var vault = Get(entry.VaultId);
        var uuid = new PwUuid(MemUtil.HexStringToByteArray(entry.EntryId));
        var pe = vault.Database.RootGroup.FindEntry(uuid, true)
                 ?? throw new KeyNotFoundException($"Entrada {entry.EntryId} não existe em {vault.DisplayName}.");
        return (vault, pe);
    }

    private IEnumerable<(OpenVault Vault, PwEntry Entry)> AllEntries()
    {
        foreach (var vault in OpenVaults)
        {
            var db = vault.Database;
            var recycleBin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;
            foreach (var pe in db.RootGroup.GetEntries(true))
            {
                if (recycleBin is not null && pe.IsContainedIn(recycleBin)) continue;
                yield return (vault, pe);
            }
        }
    }

    private static bool Matches(PwEntry pe, string q)
    {
        bool Has(string field) => pe.Strings.ReadSafe(field).Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(PwDefs.TitleField) || Has(PwDefs.UserNameField) || Has(PwDefs.UrlField) || Has(PwDefs.NotesField)
               || pe.Tags.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private static EntryRef ToRef(OpenVault vault, PwEntry pe) => new(
        vault.Id, vault.DisplayName, pe.Uuid.ToHexString(),
        pe.Strings.ReadSafe(PwDefs.TitleField), pe.Strings.ReadSafe(PwDefs.UserNameField),
        pe.Strings.ReadSafe(PwDefs.UrlField), GroupPath(vault, pe.ParentGroup),
        (int)pe.IconId, CustomIconHex(pe.CustomIconUuid), ColorHex(pe.BackgroundColor));

    /// <summary>Endereço normalizado: esquema (só importa se é app) e host em minúsculas.</summary>
    private readonly record struct Address(bool IsApp, string Host);

    private static Address? ParseAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Trim();
        if (!u.Contains("://", StringComparison.Ordinal)) u = "https://" + u;
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        return new Address(uri.Scheme == "androidapp", uri.Host.ToLowerInvariant());
    }

    private static bool AddressMatches(Address candidate, Address request) =>
        candidate.IsApp || request.IsApp
            ? candidate.IsApp && request.IsApp && candidate.Host == request.Host // app: pacote exato
            : candidate.Host == request.Host || request.Host.EndsWith("." + candidate.Host, StringComparison.Ordinal);
}
