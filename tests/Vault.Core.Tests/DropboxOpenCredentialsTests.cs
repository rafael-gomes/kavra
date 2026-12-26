using System.Text;
using Microsoft.Extensions.Time.Testing;
using Vault.Storage;
using Vault.Storage.Dropbox;
using Vault.Storage.Local;
using Vault.Storage.Secrets;

namespace Vault.Core.Tests;

/// <summary>
/// Banco e keyfile guardados no Dropbox, senha com letras, números e símbolos: o fluxo do app
/// (<c>BuildCredentialsAsync</c>: baixa o keyfile para a memória → <c>WithKeyFileData</c> → <c>OpenAsync</c>)
/// precisa abrir exatamente o que abre por caminho local (que é o que KeePass/KeePassXC fazem).
/// </summary>
public sealed class DropboxOpenCredentialsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kavra-dbx-cred-").FullName;
    private readonly FakeDropboxServer _server = new();
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<DropboxStorageProvider> ProviderAsync()
    {
        var http = DropboxHttp.CreateClient(_server);
        var secrets = new InMemorySecretStore();
        var auth = new DropboxAuth(new DropboxOptions("app-key-teste", DropboxOptions.DefaultLoopbackRedirect),
            http, secrets, new FakeTimeProvider());
        var req = auth.BeginAuthorization();
        await auth.CompleteFromCallbackAsync(req,
            new Uri($"{DropboxOptions.DefaultLoopbackRedirect}?code=codigo-falso&state={req.State}"));
        return new DropboxStorageProvider(auth, http);
    }

    private const string KeyxV2 = """
        <?xml version="1.0" encoding="utf-8"?>
        <KeyFile>
        	<Meta>
        		<Version>2.0</Version>
        	</Meta>
        	<Key>
        		<Data Hash="58267596">
        			CED7A910 85448E6B 48A1D22B BC6FB7B9
        			40250D65 0504BA31 F05BD657 C93BB51E
        		</Data>
        	</Key>
        </KeyFile>
        """;

    public static TheoryData<string> Senhas =>
    [
        "Abc123!@#$%¨&*()_+-=[]{};':\",.<>/?\\|`~",
        "Sénha çãõ ÀÉÍ 123",
        "日本語パスワード123",
        "emoji😀senha",
        "  espaços nas pontas  ",
        "café decomposto",
        "aspas\"duplas' e \\barra",
    ];

    [Theory]
    [MemberData(nameof(Senhas))]
    public async Task Senha_com_simbolos_e_keyfile_do_Dropbox_abre(string senha)
    {
        var keyBytes = Encoding.UTF8.GetBytes(KeyxV2);
        var keyPath = Path.Combine(_dir, "chave.keyx");
        await File.WriteAllBytesAsync(keyPath, keyBytes);

        // Referência: banco criado com keyfile por CAMINHO (como o KeePass faz).
        var local = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));
        using (var vm = new VaultManager())
        using (var c = new VaultCredentials(senha, keyPath))
            await vm.CreateAsync(local, c, "teste");

        // Sobe banco e keyfile para o "Dropbox" (caminhos com espaço e acento).
        const string dbPath = "/Cofres/Meu cofre ção.kdbx";
        const string kfPath = "/Cofres/chave ção.keyx";
        _server.Put(dbPath, await File.ReadAllBytesAsync(local.Path));
        _server.Put(kfPath, keyBytes);

        var dropbox = await ProviderAsync();
        var data = (await dropbox.DownloadAsync(kfPath)).Content;
        Assert.Equal(keyBytes, data);

        using var cred = VaultCredentials.WithKeyFileData(senha, data);
        Array.Clear(data); // o app zera o buffer baixado
        using var vm2 = new VaultManager();
        var aberto = await vm2.OpenAsync(new VaultLocation(dropbox, dbPath), cred);
        Assert.NotNull(aberto);
    }

    [Theory]
    [InlineData("crlf")]
    [InlineData("bom")]
    public async Task Keyfile_xml_com_quebras_de_linha_do_Windows_ou_BOM_equivale_ao_por_caminho(string variante)
    {
        var texto = variante == "crlf" ? KeyxV2.Replace("\r\n", "\n").Replace("\n", "\r\n") : KeyxV2;
        var bytes = variante == "bom"
            ? new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(texto)).ToArray()
            : Encoding.UTF8.GetBytes(texto);
        var keyPath = Path.Combine(_dir, "chave.keyx");
        await File.WriteAllBytesAsync(keyPath, bytes);

        var local = new VaultLocation(new LocalFileStorageProvider(), Path.Combine(_dir, "b.kdbx"));
        using (var vm = new VaultManager())
        using (var c = new VaultCredentials("senha!1", keyPath))
            await vm.CreateAsync(local, c, "teste");

        using var cred = VaultCredentials.WithKeyFileData("senha!1", bytes);
        using var vm2 = new VaultManager();
        Assert.NotNull(await vm2.OpenAsync(local, cred));
    }
}
