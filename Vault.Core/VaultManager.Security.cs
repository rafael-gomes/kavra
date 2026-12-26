using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using Vault.Core.Kdbx;
using Vault.Storage;

namespace Vault.Core;

/// <summary>O que fazer com o keyfile ao trocar a chave do banco.</summary>
public enum KeyFileChange
{
    /// <summary>Continua usando o keyfile atual (se o banco tem um).</summary>
    Keep,
    /// <summary>Passa a abrir só com a senha.</summary>
    Remove,
    /// <summary>Usa o keyfile cujo conteúdo foi informado.</summary>
    Replace,
}

/// <summary>Parâmetros da derivação de chave (KDF) do banco. Para AES-KDF só <see cref="Iterations"/> (rounds) vale.</summary>
/// <param name="Algorithm">"Argon2id", "Argon2d" ou "AES-KDF".</param>
public sealed record KdfSettings(string Algorithm, ulong Iterations, ulong MemoryBytes, uint Parallelism)
{
    public const ulong MinMemory = 8UL * 1024 * 1024, MaxMemory = 1024UL * 1024 * 1024;
    public const ulong MinIterations = 1, MaxIterations = 1000;
    public const uint MinParallelism = 1, MaxParallelism = 32;

    public bool IsArgon2 => Algorithm.StartsWith("Argon2", StringComparison.Ordinal);
    public ulong MemoryMiB => MemoryBytes / (1024 * 1024);

    public override string ToString() => IsArgon2
        ? $"{Algorithm} · {MemoryMiB} MiB · {Iterations} passes · {Parallelism} threads"
        : $"{Algorithm} · {Iterations} rodadas";
}

/// <summary>
/// Segurança do banco: trocar senha mestra/keyfile, gerar keyfile, ajustar e medir o Argon2. A derivação de chave e o
/// formato são do KeePassLib; aqui só se orquestra, com cuidado para a troca de chave não quebrar a sincronização.
/// </summary>
public sealed partial class VaultManager
{
    // ---- Consulta ---------------------------------------------------------------------------------

    /// <summary>O banco abre com keyfile (além da senha)?</summary>
    public bool UsesKeyFile(Guid vaultId) => Get(vaultId).Database.MasterKey.GetUserKey(typeof(KcpKeyFile)) is not null;

    /// <summary>O banco abre com senha (e não só keyfile)?</summary>
    public bool UsesPassword(Guid vaultId) => Get(vaultId).Database.MasterKey.GetUserKey(typeof(KcpPassword)) is not null;

    /// <summary>
    /// Confere a senha digitada com a senha mestra atual (para "digite a senha atual" antes de trocar). Comparação em
    /// tempo constante; não grava nem devolve a senha.
    /// </summary>
    public bool VerifyPassword(Guid vaultId, ReadOnlySpan<char> password)
    {
        var current = Get(vaultId).Database.MasterKey.GetUserKey(typeof(KcpPassword)) as KcpPassword;
        if (current is null) return password.IsEmpty;
        var a = current.Password.ReadUtf8();
        var b = Encoding.UTF8.GetBytes(password.ToArray());
        try
        {
            return CryptographicOperations.FixedTimeEquals(a, b);
        }
        finally
        {
            Array.Clear(a);
            Array.Clear(b);
        }
    }

    /// <summary>Parâmetros que o app usa ao criar um banco novo (padrão do KeePassLib para Argon2id).</summary>
    public static KdfSettings DefaultKdf
    {
        get
        {
            var p = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
            return new KdfSettings("Argon2id", p.GetUInt64(Argon2Kdf.ParamIterations, 0), p.GetUInt64(Argon2Kdf.ParamMemory, 0),
                p.GetUInt32(Argon2Kdf.ParamParallelism, 0));
        }
    }

    public KdfSettings GetKdf(Guid vaultId)
    {
        var p = Get(vaultId).Database.KdfParameters;
        var uuid = p.KdfUuid;
        if (uuid.Equals(new AesKdf().Uuid))
            return new KdfSettings("AES-KDF", p.GetUInt64(AesKdf.ParamRounds, 0), 0, 0);
        var name = uuid.Equals(new Argon2Kdf(Argon2Type.D).Uuid) ? "Argon2d" : "Argon2id";
        return new KdfSettings(name, p.GetUInt64(Argon2Kdf.ParamIterations, 0), p.GetUInt64(Argon2Kdf.ParamMemory, 0),
            p.GetUInt32(Argon2Kdf.ParamParallelism, 0));
    }

    // ---- KDF --------------------------------------------------------------------------------------

    /// <summary>
    /// Ajusta o Argon2 do banco (também converte um banco AES-KDF para Argon2). Só vale depois de gravar (<see cref="SaveAsync"/>).
    /// Valores fora dos limites são recusados.
    /// </summary>
    public void SetKdf(Guid vaultId, KdfSettings settings)
    {
        if (!settings.IsArgon2) throw new ArgumentException("Só é possível configurar Argon2.", nameof(settings));
        if (settings.Iterations is < KdfSettings.MinIterations or > KdfSettings.MaxIterations)
            throw new ArgumentException($"As passagens (iterações) devem ficar entre {KdfSettings.MinIterations} e {KdfSettings.MaxIterations}.");
        if (settings.MemoryBytes is < KdfSettings.MinMemory or > KdfSettings.MaxMemory)
            throw new ArgumentException($"A memória deve ficar entre {KdfSettings.MinMemory >> 20} MiB e {KdfSettings.MaxMemory >> 20} MiB.");
        if (settings.Parallelism is < KdfSettings.MinParallelism or > KdfSettings.MaxParallelism)
            throw new ArgumentException($"Os threads devem ficar entre {KdfSettings.MinParallelism} e {KdfSettings.MaxParallelism}.");

        var vault = Get(vaultId);
        if (GetKdf(vaultId) == settings) return;
        vault.Database.KdfParameters = BuildKdfParameters(settings); // sal e versão novos do KeePassLib
        vault.Database.Modified = true;
    }

    /// <summary>
    /// Mede quanto leva derivar a chave deste banco com os parâmetros atuais (ou com <paramref name="candidate"/>)
    /// neste aparelho: é o tempo que o desbloqueio gasta. Não altera o banco.
    /// </summary>
    public async Task<TimeSpan> MeasureUnlockAsync(Guid vaultId, KdfSettings? candidate = null, CancellationToken ct = default)
    {
        var vault = Get(vaultId);
        var key = vault.Database.MasterKey;
        var p = BuildKdfParameters(candidate ?? GetKdf(vaultId));
        // Sal novo: a CompositeKey guarda a última derivação e, sem isto, devolveria o resultado em cache.
        KdfPool.Get(p.KdfUuid)?.Randomize(p);

        return await Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            key.GenerateKey32(p);
            return sw.Elapsed;
        }, ct).ConfigureAwait(false);
    }

    private static KdfParameters BuildKdfParameters(KdfSettings s)
    {
        if (!s.IsArgon2)
        {
            var aes = new AesKdf().GetDefaultParameters();
            aes.SetUInt64(AesKdf.ParamRounds, s.Iterations);
            return aes;
        }
        var p = new Argon2Kdf(s.Algorithm == "Argon2d" ? Argon2Type.D : Argon2Type.ID).GetDefaultParameters();
        p.SetUInt64(Argon2Kdf.ParamIterations, s.Iterations);
        p.SetUInt64(Argon2Kdf.ParamMemory, s.MemoryBytes);
        p.SetUInt32(Argon2Kdf.ParamParallelism, s.Parallelism);
        return p;
    }

    // ---- Senha mestra e keyfile -------------------------------------------------------------------

    /// <summary>Gera um keyfile novo (formato .keyx do KeePass, criado pelo KeePassLib) e devolve o conteúdo.</summary>
    public static byte[] GenerateKeyFile()
    {
        var dir = Directory.CreateTempSubdirectory("kavra-keyfile-"); // 0700 no Unix
        var path = Path.Combine(dir.FullName, "novo.keyx");
        try
        {
            KcpKeyFile.Create(path, null);
            return File.ReadAllBytes(path);
        }
        finally
        {
            try { dir.Delete(recursive: true); } catch (IOException) { /* é só um temporário */ }
        }
    }

    /// <summary>
    /// Troca a senha mestra e/ou o keyfile do banco e já grava. Se não for possível gravar de verdade no serviço
    /// (sem conexão, conflito de chave), a troca é desfeita: nunca fica uma chave nova só neste aparelho.
    /// Em bancos remotos exige estar sincronizado (sem alterações pendentes e online).
    /// </summary>
    public async Task<SaveOutcome> ChangeMasterKeyAsync(Guid vaultId, string newPassword, KeyFileChange keyFile,
        byte[]? newKeyFileData = null, CancellationToken ct = default)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        bool remote = vault.Location.Provider.ProviderId != "local";

        if (keyFile == KeyFileChange.Replace && (newKeyFileData is null || newKeyFileData.Length == 0))
            throw new ArgumentException("Informe o conteúdo do novo keyfile.", nameof(newKeyFileData));
        var existingKeyFile = db.MasterKey.GetUserKey(typeof(KcpKeyFile));
        bool willHaveKeyFile = keyFile == KeyFileChange.Replace || keyFile == KeyFileChange.Keep && existingKeyFile is not null;
        if (newPassword.Length == 0 && !willHaveKeyFile)
            throw new ArgumentException("A nova chave precisa de uma senha, de um keyfile ou dos dois.");

        // Antes de mexer na chave, o banco tem de estar em dia com o serviço.
        if (vault.HasUnsavedChanges || vault.HasPendingChanges || vault.IsOffline)
        {
            var first = await SaveAsync(vaultId, ct).ConfigureAwait(false);
            if (first == SaveOutcome.SavedOffline || vault.HasPendingChanges || vault.IsOffline && remote)
                throw new InvalidOperationException("Sem conexão com o serviço: sincronize o banco antes de trocar a senha.");
        }

        // Nova chave: senha primeiro e keyfile depois (mesma ordem de VaultCredentials), reaproveitando o keyfile atual se for mantido.
        var newKey = new CompositeKey();
        byte[]? pwd = null;
        try
        {
            if (newPassword.Length > 0)
            {
                pwd = Encoding.UTF8.GetBytes(newPassword);
                newKey.AddUserKey(new KcpPassword(pwd));
            }
            switch (keyFile)
            {
                case KeyFileChange.Keep when existingKeyFile is not null:
                    newKey.AddUserKey(existingKeyFile);
                    break;
                case KeyFileChange.Replace:
                    newKey.AddUserKey(KeyFileLoader.FromBytes(newKeyFileData!));
                    break;
            }
        }
        finally
        {
            if (pwd is not null) Array.Clear(pwd);
        }

        var previous = db.MasterKey;
        vault.PreviousKey = previous; // o serviço ainda tem o arquivo cifrado com a chave antiga (para mesclar)
        db.MasterKey = newKey;
        db.MasterKeyChanged = DateTime.UtcNow;
        db.Modified = true;
        try
        {
            var outcome = await SaveAsync(vaultId, ct).ConfigureAwait(false);
            if (outcome == SaveOutcome.SavedOffline)
                throw new InvalidOperationException("Sem conexão com o serviço: a troca de senha só vale depois de enviada.");
            return outcome;
        }
        catch
        {
            db.MasterKey = previous; // desfaz: o banco continua abrindo com a chave de antes
            vault.PreviousKey = null;
            throw;
        }
    }
}
