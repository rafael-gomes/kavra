using Kavra.Services;

namespace App.UI.Tests;

public sealed class LinuxInstallerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kavra-inst-").FullName;
    private string Home => Path.Combine(_root, "home with space");
    private string Data => Path.Combine(Home, ".local", "share");
    private string Config => Path.Combine(Home, ".config");
    private string Source => Path.Combine(_root, "Instalar-Kavra");

    public LinuxInstallerTests()
    {
        Directory.CreateDirectory(Home);
        File.WriteAllText(Source, "binario v1");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private LinuxInstaller New() => new(Home, Data, Config);
    private static readonly byte[] Icon = [1, 2, 3];

    [Fact]
    public void Extensao_de_navegador_ao_lado_do_executavel_e_copiada_e_trocada_na_atualizacao()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        var ext = Path.Combine(_root, "extensao-navegador");
        Directory.CreateDirectory(Path.Combine(ext, "icons"));
        File.WriteAllText(Path.Combine(ext, "manifest.json"), "v1");
        File.WriteAllText(Path.Combine(ext, "icons", "i.png"), "png");
        var i = New();
        i.Install(Source, Icon, new InstallOptions());
        Assert.Equal("v1", File.ReadAllText(Path.Combine(i.InstalledExtensionDir, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(i.InstalledExtensionDir, "icons", "i.png")));

        File.WriteAllText(Path.Combine(ext, "manifest.json"), "v2");
        File.Delete(Path.Combine(ext, "icons", "i.png"));
        i.Install(Source, Icon, new InstallOptions());
        Assert.Equal("v2", File.ReadAllText(Path.Combine(i.InstalledExtensionDir, "manifest.json")));
        Assert.False(File.Exists(Path.Combine(i.InstalledExtensionDir, "icons", "i.png"))); // sem restos da versão velha

        i.Uninstall();
        Assert.False(Directory.Exists(i.InstalledExtensionDir));
    }

    [Fact]
    public void Instala_sem_extensao_ao_lado_funciona_como_antes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        var i = New();
        i.Install(Source, Icon, new InstallOptions());
        Assert.False(Directory.Exists(i.InstalledExtensionDir));
    }

    [Fact]
    public void Instala_copia_o_executavel_cria_comando_menu_e_icone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        var i = New();
        Assert.False(i.IsInstalled);

        i.Install(Source, Icon, new InstallOptions());

        Assert.True(i.IsInstalled);
        Assert.Equal("binario v1", File.ReadAllText(i.InstalledExe));
        Assert.True(File.GetUnixFileMode(i.InstalledExe).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(i.InstalledExe, new FileInfo(i.BinLink).LinkTarget);
        Assert.Equal(Icon, File.ReadAllBytes(i.IconFile));
        var desktop = File.ReadAllText(i.DesktopEntry);
        Assert.Contains("Name=Kavra", desktop);
        Assert.Contains($"Exec=\"{i.InstalledExe}\"", desktop); // caminho com espaço entre aspas
        Assert.False(File.Exists(i.AutostartEntry));
        Assert.False(File.Exists(i.DesktopShortcutFile));
    }

    [Fact]
    public void Opcoes_criam_atalho_na_area_de_trabalho_e_inicio_com_a_sessao_e_podem_ser_desligadas()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        var i = New();
        i.Install(Source, Icon, new InstallOptions(DesktopShortcut: true, StartAtLogin: true));
        Assert.True(File.Exists(i.DesktopShortcutFile));
        Assert.True(File.Exists(i.AutostartEntry));
        Assert.True(File.GetUnixFileMode(i.DesktopShortcutFile).HasFlag(UnixFileMode.UserExecute));

        i.Install(Source, Icon, new InstallOptions());
        Assert.False(File.Exists(i.DesktopShortcutFile));
        Assert.False(File.Exists(i.AutostartEntry));
    }

    [Fact]
    public void Atualizar_troca_o_executavel_sem_deixar_arquivo_temporario()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        var i = New();
        i.Install(Source, Icon, new InstallOptions());
        File.WriteAllText(Source, "binario v2");
        i.Install(Source, Icon, new InstallOptions());
        Assert.Equal("binario v2", File.ReadAllText(i.InstalledExe));
        Assert.False(File.Exists(i.InstalledExe + ".new"));
    }

    [Fact]
    public void Remove_as_instalacoes_antigas_MeuKeepass_e_Kofre()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        foreach (var n in new[] { "meukeepass", "kofre" })
        {
            Directory.CreateDirectory(Path.Combine(Home, ".local", "opt", n));
            File.WriteAllText(Path.Combine(Home, ".local", "opt", n, "x"), "velho");
            Directory.CreateDirectory(Path.Combine(Data, "applications"));
            File.WriteAllText(Path.Combine(Data, "applications", n + ".desktop"), "[Desktop Entry]");
            Directory.CreateDirectory(Path.Combine(Home, ".local", "bin"));
            File.CreateSymbolicLink(Path.Combine(Home, ".local", "bin", n), "/nonexistent");
        }
        var i = New();
        Assert.True(i.HasLegacyInstall);

        i.Install(Source, Icon, new InstallOptions());

        Assert.False(i.HasLegacyInstall);
        Assert.False(Directory.Exists(Path.Combine(Home, ".local", "opt", "kofre")));
        Assert.False(File.Exists(Path.Combine(Data, "applications", "meukeepass.desktop")));
        Assert.False(File.Exists(Path.Combine(Home, ".local", "bin", "kofre")) || new FileInfo(Path.Combine(Home, ".local", "bin", "kofre")).LinkTarget is not null);
    }

    [Fact]
    public void Desinstalar_remove_o_programa_mas_nunca_os_dados_nem_os_bancos()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        Directory.CreateDirectory(Path.Combine(Config, "Kavra"));
        File.WriteAllText(Path.Combine(Config, "Kavra", "user-settings.json"), "{}");
        var banco = Path.Combine(Home, "banco.kdbx");
        File.WriteAllText(banco, "meu banco");
        var i = New();
        i.Install(Source, Icon, new InstallOptions(true, true));

        i.Uninstall();

        Assert.False(i.IsInstalled);
        Assert.False(Directory.Exists(i.InstallDir));
        Assert.False(File.Exists(i.DesktopEntry) || File.Exists(i.IconFile) || File.Exists(i.AutostartEntry) || File.Exists(i.DesktopShortcutFile));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(Config, "Kavra", "user-settings.json")));
        Assert.Equal("meu banco", File.ReadAllText(banco));
    }

    [Fact]
    public void Area_de_trabalho_segue_o_user_dirs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Instalador do Linux: usa permissões e caminhos Unix.");
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config, "user-dirs.dirs"), "XDG_DESKTOP_DIR=\"$HOME/Área de Trabalho\"\n");
        Assert.Equal(Path.Combine(Home, "Área de Trabalho"), New().DesktopDirectory);
    }

    [Fact]
    public void Sem_o_executavel_de_origem_falha_claramente()
    {
        Assert.Throws<FileNotFoundException>(() => New().Install(Path.Combine(_root, "nada"), Icon, new InstallOptions()));
    }
}
