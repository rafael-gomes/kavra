using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using Vault.Storage;

namespace Vault.Core;

/// <summary>Um banco aberto no <see cref="VaultManager"/>. Cada um tem chave e provedor próprios.</summary>
public sealed class OpenVault : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private bool _isOffline, _hasPendingChanges, _needsReconnect;

    /// <summary>Aberto a partir da cópia offline: o serviço remoto não respondeu na última tentativa.</summary>
    public bool IsOffline
    {
        get => _isOffline;
        internal set => Set(ref _isOffline, value, nameof(IsOffline), nameof(StatusText));
    }

    /// <summary>
    /// O serviço recusou a autorização (token ausente, expirado ou revogado): não é falta de internet, é preciso
    /// reconectar a conta. Enquanto isso as alterações ficam guardadas neste aparelho.
    /// </summary>
    public bool NeedsReconnect
    {
        get => _needsReconnect;
        internal set => Set(ref _needsReconnect, value, nameof(NeedsReconnect), nameof(StatusText));
    }

    /// <summary>Há alterações guardadas só neste aparelho, ainda não enviadas ao serviço remoto.</summary>
    public bool HasPendingChanges
    {
        get => _hasPendingChanges;
        internal set => Set(ref _hasPendingChanges, value, nameof(HasPendingChanges), nameof(StatusText));
    }

    /// <summary>Texto curto da situação de sincronização; null quando está tudo em dia.</summary>
    public string? StatusText => (IsOffline, HasPendingChanges) switch
    {
        _ when NeedsReconnect => HasPendingChanges
            ? "Conta desconectada · alterações ainda não enviadas"
            : "Conta desconectada · usando a cópia deste aparelho",
        (true, true) => "Offline · alterações ainda não enviadas",
        (true, false) => "Offline · usando a cópia deste aparelho",
        (false, true) => "Alterações ainda não enviadas",
        _ => null,
    };

    private DateTime? _lastCheckedAt;

    /// <summary>Hora (local) em que o arquivo foi conferido/sincronizado pela última vez com sucesso.</summary>
    public DateTime? LastCheckedAt
    {
        get => _lastCheckedAt;
        internal set
        {
            _lastCheckedAt = value;
            void Raise() => PropertyChanged?.Invoke(this, new(nameof(LastCheckedAt)));
            if (_uiContext is { } ctx && SynchronizationContext.Current != ctx) ctx.Post(_ => Raise(), null);
            else Raise();
        }
    }

    private void Set(ref bool field, bool value, params string[] names)
    {
        if (field == value) return;
        field = value;
        void Raise() { foreach (var n in names) PropertyChanged?.Invoke(this, new(n)); }
        if (_uiContext is { } ctx) ctx.Post(_ => Raise(), null);
        else Raise();
    }

    private readonly SynchronizationContext? _uiContext;

    /// <param name="uiContext">
    /// Contexto onde <see cref="PropertyChanged"/> deve ser publicado (a thread da interface, capturada na abertura):
    /// as propriedades de sincronização mudam em threads de fundo.
    /// </param>
    internal OpenVault(Guid id, string displayName, VaultLocation location, PwDatabase database, RemoteVersion version,
        SynchronizationContext? uiContext = null)
    {
        _uiContext = uiContext;
        Id = id;
        _displayName = displayName;
        Location = location;
        Database = database;
        KnownRemoteVersion = version;
        _lastCheckedAt = DateTime.Now;
    }

    public Guid Id { get; }
    private string _displayName;

    /// <summary>Nome mostrado no app (não é o nome do arquivo nem o do grupo raiz). Pode ser trocado: <see cref="VaultManager.Rename"/>.</summary>
    public string DisplayName
    {
        get => _displayName;
        internal set
        {
            if (_displayName == value) return;
            _displayName = value;
            void Raise() => PropertyChanged?.Invoke(this, new(nameof(DisplayName)));
            if (_uiContext is { } ctx && SynchronizationContext.Current != ctx) ctx.Post(_ => Raise(), null);
            else Raise();
        }
    }
    public VaultLocation Location { get; }

    /// <summary>Versão remota sobre a qual o estado em memória foi construído.</summary>
    public RemoteVersion KnownRemoteVersion { get; internal set; }

    internal PwDatabase Database { get; }

    /// <summary>
    /// Chave anterior, enquanto uma troca de senha ainda não foi enviada ao serviço: o arquivo remoto continua
    /// cifrado com ela, então é com ela que ele é aberto para mesclar.
    /// </summary>
    internal KeePassLib.Keys.CompositeKey? PreviousKey { get; set; }

    public bool HasUnsavedChanges => Database.Modified;

    /// <summary>Nome do KDF do cabeçalho, para diagnóstico (nada secreto).</summary>
    public string KdfName
    {
        get
        {
            var uuid = Database.KdfParameters.KdfUuid;
            if (uuid.Equals(new Argon2Kdf(Argon2Type.ID).Uuid)) return "Argon2id";
            if (uuid.Equals(new Argon2Kdf(Argon2Type.D).Uuid)) return "Argon2d";
            if (uuid.Equals(new AesKdf().Uuid)) return "AES-KDF";
            return uuid.ToHexString();
        }
    }

    public override string ToString() => $"{DisplayName} ({Location})";
}
