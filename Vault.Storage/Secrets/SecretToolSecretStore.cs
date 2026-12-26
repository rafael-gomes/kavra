using System.Diagnostics;

namespace Vault.Storage.Secrets;

/// <summary>
/// Linux: usa o <c>secret-tool</c> (libsecret), que fala com o Secret Service do desktop
/// (KWallet/ksecretd no KDE, GNOME Keyring no GNOME). O segredo vai pelo stdin, nunca pela linha de comando.
/// </summary>
public sealed class SecretToolSecretStore : ISecretStore
{
    private const string Service = "Kavra";
    // Nome antigo do app: segredos gravados com ele são lidos e regravados no nome novo.
    private const string LegacyService = "MeuKeepass";
    private readonly string _exe;

    private SecretToolSecretStore(string exe) => _exe = exe;

    public bool IsPersistent => true;

    /// <summary>Retorna null se o secret-tool não estiver instalado.</summary>
    public static SecretToolSecretStore? TryCreate()
    {
        if (!OperatingSystem.IsLinux()) return null;
        var exe = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, "secret-tool"))
            .FirstOrDefault(File.Exists);
        return exe is null ? null : new SecretToolSecretStore(exe);
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        var (code, stdout) = await RunAsync(["lookup", "service", Service, "key", key], stdin: null, ct);
        // Código 1 sem saída = não encontrado.
        stdout = stdout.TrimEnd('\n');
        if (code == 0 && stdout.Length > 0) return stdout;

        var (legacyCode, legacyOut) = await RunAsync(["lookup", "service", LegacyService, "key", key], stdin: null, ct);
        legacyOut = legacyOut.TrimEnd('\n');
        if (legacyCode != 0 || legacyOut.Length == 0) return null;
        try
        {
            await SetAsync(key, legacyOut, ct);
            await RunAsync(["clear", "service", LegacyService, "key", key], stdin: null, ct);
        }
        catch (StorageException)
        {
            // Não conseguiu migrar agora: o segredo antigo continua valendo e a migração é tentada de novo.
        }
        return legacyOut;
    }

    public async Task SetAsync(string key, string secret, CancellationToken ct = default)
    {
        var (code, _) = await RunAsync(
            ["store", $"--label=Kavra: {key}", "service", Service, "key", key], secret, ct);
        if (code != 0) throw new StorageException($"secret-tool store falhou (código {code}).");
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await RunAsync(["clear", "service", Service, "key", key], stdin: null, ct);

    private async Task<(int Code, string Stdout)> RunAsync(string[] args, string? stdin, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(_exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new StorageException("Não foi possível iniciar o secret-tool.");
        if (stdin is not null) await p.StandardInput.WriteAsync(stdin.AsMemory(), ct);
        p.StandardInput.Close();
        var stdout = await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, stdout);
    }
}
