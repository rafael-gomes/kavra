using Vault.Storage;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

public sealed class KeychainSecretStoreTests
{
    /// <summary>Imita o <c>security</c>: guarda em um dicionário e registra o que foi pela linha de comando e pelo stdin.</summary>
    private sealed class FakeSecurity
    {
        public Dictionary<string, string> Items { get; } = [];
        public List<string> ArgvLog { get; } = [];
        public List<string> StdinLog { get; } = [];
        public int FailWith { get; set; }

        public Task<(int, string)> Run(string[] args, string? stdin, CancellationToken ct)
        {
            ArgvLog.Add(string.Join(' ', args));
            if (stdin is not null) StdinLog.Add(stdin);
            if (FailWith != 0) return Task.FromResult((FailWith, ""));
            switch (args[0])
            {
                case "-i":
                    var parts = stdin!.TrimEnd('\n').Split(' ');
                    var account = Between(stdin, "-a \"", "\"");
                    Items[account] = parts[^1]; // o último argumento é o -w
                    return Task.FromResult((0, ""));
                case "find-generic-password":
                    var a = args[Array.IndexOf(args, "-a") + 1];
                    return Task.FromResult(Items.TryGetValue(a, out var v) ? (0, v + "\n") : (44, ""));
                case "delete-generic-password":
                    Items.Remove(args[Array.IndexOf(args, "-a") + 1]);
                    return Task.FromResult((0, ""));
            }
            return Task.FromResult((1, ""));
        }

        private static string Between(string s, string start, string end)
        {
            var i = s.IndexOf(start, StringComparison.Ordinal) + start.Length;
            return s[i..s.IndexOf(end, i, StringComparison.Ordinal)];
        }
    }

    private readonly FakeSecurity _fake = new();
    private KeychainSecretStore Store() => new(_fake.Run);

    [Fact]
    public async Task Grava_e_le_o_segredo_de_volta()
    {
        var store = Store();
        await store.SetAsync("dropbox:token", "refresh-ção-123");
        Assert.Equal("refresh-ção-123", await store.GetAsync("dropbox:token"));
    }

    [Fact]
    public async Task Segredo_nunca_vai_pela_linha_de_comando_e_vai_em_hexadecimal()
    {
        await Store().SetAsync("k", "senha \"com aspas\" e \\ barra");
        Assert.DoesNotContain(_fake.ArgvLog, l => l.Contains("aspas"));
        Assert.DoesNotContain("aspas", _fake.StdinLog.Single());
        Assert.Contains(KeychainSecretStore.ToHex("senha \"com aspas\" e \\ barra"), _fake.StdinLog.Single());
    }

    [Fact]
    public async Task Inexistente_devolve_null_e_apagar_inexistente_nao_falha()
    {
        var store = Store();
        Assert.Null(await store.GetAsync("nada"));
        await store.DeleteAsync("nada");
    }

    [Fact]
    public async Task Apagar_remove()
    {
        var store = Store();
        await store.SetAsync("k", "v");
        await store.DeleteAsync("k");
        Assert.Null(await store.GetAsync("k"));
    }

    [Fact]
    public async Task Chave_com_caracteres_estranhos_vira_hex_e_nao_quebra_o_comando()
    {
        var store = Store();
        var key = "/pasta com espaço/\"x\".kdbx";
        await store.SetAsync(key, "v");
        Assert.StartsWith("hex:", KeychainSecretStore.Account(key));
        Assert.Equal("v", await store.GetAsync(key));
    }

    [Fact]
    public async Task Falha_do_security_vira_StorageException()
    {
        _fake.FailWith = 36;
        await Assert.ThrowsAsync<StorageException>(() => Store().SetAsync("k", "v"));
        await Assert.ThrowsAsync<StorageException>(() => Store().GetAsync("k"));
    }

    [Fact]
    public void TryCreate_fora_do_macOS_devolve_null()
    {
        if (OperatingSystem.IsMacOS()) return;
        Assert.Null(KeychainSecretStore.TryCreate());
    }
}
