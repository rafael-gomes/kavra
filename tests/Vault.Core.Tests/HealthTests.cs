using System.Net;
using System.Security.Cryptography;
using System.Text;
using Vault.Storage.Local;

namespace Vault.Core.Tests;

/// <summary>Relatório de saúde (vazia, fraca, repetida, vencida) e checagem de vazamentos (k-anonimato).</summary>
public sealed class HealthTests : IDisposable
{
    private const string Forte = "xK9#mQ2$vL7@pR4!zT8&";
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-health-").FullName;
    private readonly LocalFileStorageProvider _local = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(VaultManager Vm, OpenVault Vault)> NewVaultAsync(string file = "banco.kdbx")
    {
        var vm = new VaultManager();
        using var cred = new VaultCredentials("senha-de-teste");
        var vault = await vm.CreateAsync(new VaultLocation(_local, Path.Combine(_dir, file)), cred, "Teste");
        return (vm, vault);
    }

    [Fact]
    public async Task Aponta_senha_vazia_fraca_repetida_e_vencida()
    {
        var (vm, v) = await NewVaultAsync();
        using var _ = vm;
        vm.AddEntry(v.Id, "Vazia", "u", "");
        vm.AddEntry(v.Id, "Fraca", "u", "123456");
        vm.AddEntry(v.Id, "Boa", "u", Forte);
        vm.AddEntry(v.Id, "Repetida A", "u", "Outra-Senha-Forte-9182!");
        vm.AddEntry(v.Id, "Repetida B", "u", "Outra-Senha-Forte-9182!");
        var velha = vm.AddEntry(v.Id, "Vencida", "u", "Mais-Uma-Senha-Forte-5521#");
        vm.UpdateEntry(velha, new EntryEdit("Vencida", "u", null, "", "", Expires: true,
            ExpiryUtc: DateTime.UtcNow.AddDays(-3)));

        var report = vm.AnalyzeHealth();

        Assert.Equal(6, report.EntriesChecked);
        Assert.Equal(["Vazia"], Titles(report, HealthIssueKind.EmptyPassword));
        Assert.Equal(["Fraca"], Titles(report, HealthIssueKind.Weak));
        Assert.Equal(["Repetida A", "Repetida B"], Titles(report, HealthIssueKind.Reused));
        Assert.All(report.Issues.Where(i => i.Kind == HealthIssueKind.Reused), i => Assert.Equal(2, i.ReuseCount));
        Assert.Equal(["Vencida"], Titles(report, HealthIssueKind.Expired));
        Assert.DoesNotContain(report.Issues, i => i.Entry.Title == "Boa");
        Assert.Equal(5, report.EntriesWithIssues);
    }

    [Fact]
    public async Task Detecta_senha_repetida_entre_bancos_e_filtra_por_banco()
    {
        var (vm, a) = await NewVaultAsync("a.kdbx");
        using var _ = vm;
        using var cred = new VaultCredentials("outra-senha-de-teste");
        var b = await vm.CreateAsync(new VaultLocation(_local, Path.Combine(_dir, "b.kdbx")), cred, "Outro");
        vm.AddEntry(a.Id, "Em A", "u", Forte);
        vm.AddEntry(b.Id, "Em B", "u", Forte);

        Assert.Equal(2, vm.AnalyzeHealth().Count(HealthIssueKind.Reused));
        Assert.Equal(0, vm.AnalyzeHealth(a.Id).Count(HealthIssueKind.Reused)); // só uma em A
        Assert.Equal(1, vm.AnalyzeHealth(b.Id).EntriesChecked);
    }

    [Fact]
    public async Task Entradas_sem_problema_e_a_lixeira_ficam_fora()
    {
        var (vm, v) = await NewVaultAsync();
        using var _ = vm;
        vm.AddEntry(v.Id, "Boa", "u", Forte);
        var fraca = vm.AddEntry(v.Id, "Fraca", "u", "abc");
        vm.DeleteEntry(fraca); // vai para a lixeira, que não entra no relatório

        var report = vm.AnalyzeHealth();
        Assert.Equal(1, report.EntriesChecked);
        Assert.Empty(report.Issues);
    }

    private static string[] Titles(HealthReport r, HealthIssueKind kind) =>
        r.Issues.Where(i => i.Kind == kind).Select(i => i.Entry.Title).Order().ToArray();

    // ---- Vazamentos -------------------------------------------------------------------------------

    /// <summary>Fonte falsa: registra os prefixos pedidos e devolve linhas SUFIXO:CONTAGEM, com preenchimento.</summary>
    private sealed class FakeRangeSource(Dictionary<string, long> breached) : IPwnedRangeSource
    {
        public List<string> Prefixes { get; } = [];

        public Task<string> GetRangeAsync(string prefix, CancellationToken ct = default)
        {
            Prefixes.Add(prefix);
            var lines = breached.Where(kv => kv.Key.StartsWith(prefix)).Select(kv => $"{kv.Key[5..]}:{kv.Value}").ToList();
            lines.Add("0000000000000000000000000000000000A:0"); // preenchimento
            return Task.FromResult(string.Join("\r\n", lines));
        }
    }

    private static string Sha1(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    [Fact]
    public async Task Acha_senha_vazada_e_so_o_prefixo_de_5_caracteres_sai()
    {
        var (vm, v) = await NewVaultAsync();
        using var _ = vm;
        vm.AddEntry(v.Id, "Vazada", "u", "password");
        vm.AddEntry(v.Id, "Segura", "u", Forte);
        vm.AddEntry(v.Id, "Vazia", "u", "");
        var source = new FakeRangeSource(new() { [Sha1("password")] = 9_000_000 });

        var report = await vm.FindBreachedAsync(source);

        Assert.Equal(2, report.EntriesChecked); // a vazia não conta
        var finding = Assert.Single(report.Findings);
        Assert.Equal("Vazada", finding.Entry.Title);
        Assert.Equal(9_000_000, finding.Count);
        Assert.All(source.Prefixes, p => Assert.Equal(5, p.Length));
        Assert.Contains(Sha1("password")[..5], source.Prefixes);
    }

    [Fact]
    public async Task Linha_de_preenchimento_com_contagem_zero_nao_e_vazamento()
    {
        var (vm, v) = await NewVaultAsync();
        using var _ = vm;
        vm.AddEntry(v.Id, "Segura", "u", Forte);
        var hash = Sha1(Forte);
        var source = new FakeRangeSource(new() { [hash] = 0 });

        Assert.Empty((await vm.FindBreachedAsync(source)).Findings);
    }

    [Fact]
    public async Task Senhas_iguais_fazem_uma_consulta_so_e_o_progresso_chega_a_100()
    {
        var (vm, v) = await NewVaultAsync();
        using var _ = vm;
        vm.AddEntry(v.Id, "A", "u", "password");
        vm.AddEntry(v.Id, "B", "u", "password");
        var source = new FakeRangeSource(new() { [Sha1("password")] = 5 });
        var steps = new List<int>();

        var report = await vm.FindBreachedAsync(source, progress: new Sync(steps));

        Assert.Single(source.Prefixes);
        Assert.Equal(2, report.Findings.Count);
        Assert.Equal(100, steps.Last());
    }

    private sealed class Sync(List<int> steps) : IProgress<int>
    {
        public void Report(int value) => steps.Add(value);
    }

    [Fact]
    public async Task Cliente_http_pede_so_o_prefixo_com_preenchimento_e_user_agent_generico()
    {
        var handler = new RecordingHandler("ABCDE:3\r\n0000000000000000000000000000000000A:0");
        using var http = PwnedPasswordsClient.CreateClient(handler);
        var client = new PwnedPasswordsClient(http, "https://exemplo.test/range/");

        var body = await client.GetRangeAsync("21BD1");

        Assert.Equal("https://exemplo.test/range/21BD1", handler.Request!.RequestUri!.ToString());
        Assert.Equal("true", handler.Request.Headers.GetValues("Add-Padding").Single());
        Assert.StartsWith("Kavra/", handler.Request.Headers.UserAgent.ToString());
        Assert.Equal(3, PwnedPasswordsClient.FindCount(body, "abcde")); // sem diferenciar maiúsculas
        Assert.Equal(0, PwnedPasswordsClient.FindCount(body, "00000000000000000000000000000000000"));
    }

    private sealed class RecordingHandler(string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
