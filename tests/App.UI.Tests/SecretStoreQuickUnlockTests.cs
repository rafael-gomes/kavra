using Kavra.Services;
using Vault.Storage.Secrets;

namespace App.UI.Tests;

/// <summary>Desbloqueio rápido do macOS (Touch ID + Keychain), com prompt e cofre falsos.</summary>
public sealed class SecretStoreQuickUnlockTests : IDisposable
{
    private sealed class FakePrompt : IBiometricPrompt
    {
        public QuickUnlockState State { get; set; } = QuickUnlockState.Available;
        public bool Approve { get; set; } = true;
        public List<(string Reason, bool Strong)> Prompts { get; } = [];
        public QuickUnlockState GetState() => State;
        public Task<bool> AuthenticateAsync(string reason, bool strongOnly)
        {
            Prompts.Add((reason, strongOnly));
            return Task.FromResult(Approve);
        }
    }

    private sealed class PersistentStore : ISecretStore
    {
        public Dictionary<string, string> Items { get; } = [];
        public bool IsPersistent => true;
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Items.GetValueOrDefault(key));
        public Task SetAsync(string key, string secret, CancellationToken ct = default) { Items[key] = secret; return Task.CompletedTask; }
        public Task DeleteAsync(string key, CancellationToken ct = default) { Items.Remove(key); return Task.CompletedTask; }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kavra-qu-" + Guid.NewGuid().ToString("N"));
    private readonly FakePrompt _prompt = new();
    private readonly PersistentStore _store = new();

    private string Index => Path.Combine(_dir, "quickunlock.json");
    private SecretStoreQuickUnlock Create() => new(_prompt, _store, Index);

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public async Task Cadastra_e_desbloqueia_com_um_unico_prompt_para_varios_bancos()
    {
        var qu = Create();
        Assert.True(await qu.EnrollAsync("local:/a.kdbx", "senha-a", strongOnly: false));
        Assert.True(await qu.EnrollAsync("local:/b.kdbx", "senha-b", strongOnly: false));
        _prompt.Prompts.Clear();

        var r = await qu.UnlockAsync(["local:/a.kdbx", "local:/b.kdbx", "local:/c.kdbx"], "Desbloquear");

        Assert.Single(_prompt.Prompts);
        Assert.Equal("senha-a", r.Passwords["local:/a.kdbx"]);
        Assert.Equal("senha-b", r.Passwords["local:/b.kdbx"]);
        Assert.DoesNotContain("local:/c.kdbx", r.Passwords.Keys); // nunca cadastrado
        Assert.Empty(r.Invalidated);
    }

    [Fact]
    public async Task Cancelar_o_prompt_nao_cadastra_nem_libera()
    {
        var qu = Create();
        _prompt.Approve = false;
        Assert.False(await qu.EnrollAsync("k", "senha", false));
        Assert.False(qu.IsEnrolled("k"));
        Assert.Empty(_store.Items);

        _prompt.Approve = true;
        await qu.EnrollAsync("k", "senha", false);
        _prompt.Approve = false;
        var r = await qu.UnlockAsync(["k"], "x");
        Assert.Empty(r.Passwords);
    }

    [Fact]
    public async Task Modo_so_biometria_exige_biometria_no_prompt_e_e_lembrado()
    {
        var qu = Create();
        await qu.EnrollAsync("forte", "s1", strongOnly: true);
        await qu.EnrollAsync("comum", "s2", strongOnly: false);
        Assert.True(qu.IsStrongOnly("forte"));
        Assert.False(qu.IsStrongOnly("comum"));
        Assert.True(_prompt.Prompts[0].Strong);
        Assert.False(_prompt.Prompts[1].Strong);

        _prompt.Prompts.Clear();
        await qu.UnlockAsync(["comum"], "x");
        Assert.False(_prompt.Prompts.Single().Strong);
        _prompt.Prompts.Clear();
        await qu.UnlockAsync(["comum", "forte"], "x"); // um banco forte basta para o prompt exigir biometria
        Assert.True(_prompt.Prompts.Single().Strong);
    }

    [Fact]
    public async Task Cadastro_sobrevive_ao_reinicio_e_o_indice_nao_tem_senha()
    {
        await Create().EnrollAsync("local:/a.kdbx", "segredo-super", strongOnly: true);

        var depois = Create(); // novo objeto = novo processo
        Assert.True(depois.IsEnrolled("local:/a.kdbx"));
        Assert.True(depois.IsStrongOnly("local:/a.kdbx"));
        Assert.DoesNotContain("segredo-super", File.ReadAllText(Index));
        Assert.Equal("segredo-super", (await depois.UnlockAsync(["local:/a.kdbx"], "x")).Passwords["local:/a.kdbx"]);
    }

    [Fact]
    public async Task Item_apagado_do_Keychain_vira_invalidado()
    {
        var qu = Create();
        await qu.EnrollAsync("k", "s", false);
        _store.Items.Clear();

        var r = await qu.UnlockAsync(["k"], "x");

        Assert.Empty(r.Passwords);
        Assert.Equal(["k"], r.Invalidated);
    }

    [Fact]
    public async Task Remover_apaga_do_indice_e_do_cofre()
    {
        var qu = Create();
        await qu.EnrollAsync("k", "s", false);
        qu.Remove("k");
        Assert.False(qu.IsEnrolled("k"));
        Assert.False(Create().IsEnrolled("k"));
        for (var i = 0; i < 100 && _store.Items.Count > 0; i++) await Task.Delay(20);
        Assert.Empty(_store.Items);
    }

    [Fact]
    public async Task Sem_biometria_cadastrada_ou_sem_cofre_persistente_nao_cadastra()
    {
        _prompt.State = QuickUnlockState.NotEnrolled;
        var qu = Create();
        Assert.Equal(QuickUnlockState.NotEnrolled, qu.State);
        Assert.False(await qu.EnrollAsync("k", "s", false));

        var emMemoria = new SecretStoreQuickUnlock(new FakePrompt(), new InMemorySecretStore(), Index);
        Assert.Equal(QuickUnlockState.Unsupported, emMemoria.State);
        Assert.False(await emMemoria.EnrollAsync("k", "s", false));
    }
}
