using System.Diagnostics;
using System.Text;

namespace Vault.Storage.Secrets;

/// <summary>
/// macOS: guarda os segredos no Keychain do usuário pela ferramenta <c>security</c> do sistema (sem criptografia própria).
/// Os comandos vão pelo stdin do <c>security -i</c>, nunca pela linha de comando (que apareceria na lista de processos).
/// O segredo é gravado em hexadecimal para não depender das regras de aspas do <c>security</c>.
/// </summary>
public sealed class KeychainSecretStore : ISecretStore
{
    private const string Service = "Kavra";
    // Código de saída do `security` para "item não encontrado" (errSecItemNotFound).
    private const int NotFound = 44;

    /// <summary>Executa o <c>security</c> com os argumentos e o stdin dados.</summary>
    internal delegate Task<(int Code, string Stdout)> Runner(string[] args, string? stdin, CancellationToken ct);

    private readonly Runner _run;

    internal KeychainSecretStore(Runner run) => _run = run;

    public bool IsPersistent => true;

    /// <summary>Retorna null fora do macOS ou se o <c>security</c> não existir.</summary>
    public static KeychainSecretStore? TryCreate()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        const string exe = "/usr/bin/security";
        return File.Exists(exe) ? new KeychainSecretStore((args, stdin, ct) => RunProcessAsync(exe, args, stdin, ct)) : null;
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        // Sem -i: só o nome da conta vai na linha de comando, e o segredo volta pelo stdout.
        var (code, stdout) = await _run(["find-generic-password", "-s", Service, "-a", Account(key), "-w"], null, ct);
        if (code == NotFound) return null;
        if (code != 0) throw new StorageException($"Keychain: leitura falhou (código {code}).");
        return FromHex(stdout.TrimEnd('\n'));
    }

    public async Task SetAsync(string key, string secret, CancellationToken ct = default)
    {
        var cmd = $"add-generic-password -U -s {Service} -a {Quote(Account(key))} -l {Quote("Kavra: " + Label(key))} -w {ToHex(secret)}\n";
        var (code, _) = await _run(["-i"], cmd, ct);
        if (code != 0) throw new StorageException($"Keychain: gravação falhou (código {code}).");
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        // Não encontrado não é erro: apagar o que não existe é um no-op, como nos outros cofres.
        await _run(["delete-generic-password", "-s", Service, "-a", Account(key)], null, ct);
    }

    // Nome da conta no Keychain: a própria chave quando só tem caracteres seguros; senão "hex:" + hexadecimal.
    internal static string Account(string key) =>
        key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':' or '/')
            ? key
            : "hex:" + ToHex(key);

    private static string Label(string key) => Account(key).Length > 60 ? Account(key)[..60] : Account(key);

    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    internal static string ToHex(string s) => Convert.ToHexString(Encoding.UTF8.GetBytes(s)).ToLowerInvariant();

    private static string? FromHex(string hex)
    {
        if (hex.Length == 0 || hex.Length % 2 != 0) return null;
        try { return Encoding.UTF8.GetString(Convert.FromHexString(hex)); }
        catch (FormatException) { return null; }
    }

    private static async Task<(int, string)> RunProcessAsync(string exe, string[] args, string? stdin, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new StorageException("Não foi possível iniciar o security.");
        if (stdin is not null) await p.StandardInput.WriteAsync(stdin.AsMemory(), ct);
        p.StandardInput.Close();
        var stdout = await p.StandardOutput.ReadToEndAsync(ct);
        await p.StandardError.ReadToEndAsync(ct); // descarta: pode citar a conta
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, stdout);
    }
}
