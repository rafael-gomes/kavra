namespace Vault.Core.Tests;

/// <summary>Troca de nome do app (MeuKeepass → Kavra): a pasta de dados antiga não pode se perder.</summary>
public sealed class AppPathsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kavra-paths-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Legacy => Path.Combine(_root, "MeuKeepass");
    private string Target => Path.Combine(_root, "Kavra");

    [Fact]
    public void Move_a_pasta_antiga_com_todo_o_conteudo()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "offline"));
        File.WriteAllText(Path.Combine(Legacy, "user-settings.json"), "{\"theme\":\"dark\"}");
        File.WriteAllText(Path.Combine(Legacy, "offline", "x.kdbx"), "dados");

        Assert.True(AppPaths.MigrateLegacy(Legacy, Target));

        Assert.False(Directory.Exists(Legacy));
        Assert.Equal("{\"theme\":\"dark\"}", File.ReadAllText(Path.Combine(Target, "user-settings.json")));
        Assert.Equal("dados", File.ReadAllText(Path.Combine(Target, "offline", "x.kdbx")));
    }

    [Fact]
    public void Nunca_sobrescreve_a_pasta_nova()
    {
        Directory.CreateDirectory(Legacy);
        File.WriteAllText(Path.Combine(Legacy, "a.json"), "antigo");
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "a.json"), "novo");

        Assert.False(AppPaths.MigrateLegacy(Legacy, Target));

        Assert.Equal("novo", File.ReadAllText(Path.Combine(Target, "a.json")));
        Assert.Equal("antigo", File.ReadAllText(Path.Combine(Legacy, "a.json")));
    }

    [Fact]
    public void Sem_pasta_antiga_nao_faz_nada()
    {
        Assert.False(AppPaths.MigrateLegacy(Legacy, Target));
        Assert.False(Directory.Exists(Target));
    }
}
