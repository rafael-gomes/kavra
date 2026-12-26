namespace Vault.Core.Tests;

/// <summary>"Usadas recentemente": só ids, no arquivo do app, com limite e esquecimento por banco.</summary>
public sealed class RecentEntriesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-rec-").FullName;
    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Ultima_usada_vai_para_o_topo_sem_repetir_e_persiste()
    {
        var path = Path.Combine(_dir, "r.json");
        var store = new RecentEntriesStore(path);
        store.Touch("local", "/a.kdbx", "E1", T0);
        store.Touch("local", "/a.kdbx", "E2", T0.AddMinutes(1));
        store.Touch("local", "/a.kdbx", "E1", T0.AddMinutes(2));
        Assert.Equal(["E1", "E2"], new RecentEntriesStore(path).Load().Select(e => e.EntryId));
        Assert.DoesNotContain("senha", File.ReadAllText(path)); // só ids e caminhos
    }

    [Fact]
    public void Limite_e_esquecer_o_banco()
    {
        var store = new RecentEntriesStore(null); // em memória
        for (int i = 0; i < RecentEntriesStore.MaxItems + 5; i++) store.Touch("local", "/a.kdbx", $"E{i}", T0.AddSeconds(i));
        store.Touch("dropbox", "/b.kdbx", "X", T0.AddHours(1));
        Assert.Equal(RecentEntriesStore.MaxItems, store.Load().Count);
        Assert.Equal("X", store.Load()[0].EntryId);

        store.ForgetVault("local", "/a.kdbx");
        Assert.Equal(["X"], store.Load().Select(e => e.EntryId));
        store.Forget("dropbox", "/b.kdbx", "X");
        Assert.Empty(store.Load());
    }

    [Fact]
    public void Arquivo_corrompido_vira_lista_vazia()
    {
        var path = Path.Combine(_dir, "r.json");
        File.WriteAllText(path, "{ não é json");
        Assert.Empty(new RecentEntriesStore(path).Load());
    }
}
