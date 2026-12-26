// Sandbox da Fase 1: cria (se não existirem) dois bancos DE TESTE em ./samples e abre os dois
// ao mesmo tempo no VaultManager. Nunca aponte isto para um .kdbx real.
using KeePassLib.Keys;
using Vault.Core;
using Vault.Storage.Local;

var dir = Path.GetFullPath(args.Length > 0 ? args[0] : "samples");
Directory.CreateDirectory(dir);
var local = new LocalFileStorageProvider();

var pessoal = new VaultLocation(local, Path.Combine(dir, "pessoal-teste.kdbx"));
var compartilhado = new VaultLocation(local, Path.Combine(dir, "compartilhado-teste.kdbx"));
var keyFile = Path.Combine(dir, "compartilhado-teste.keyx");
const string senhaPessoal = "teste-pessoal";          // só para o banco de mentira
const string senhaCompartilhado = "teste-compartilhado";

using var vm = new VaultManager();

if (!File.Exists(pessoal.Path))
{
    using var c = new VaultCredentials(senhaPessoal);
    var v = await vm.CreateAsync(pessoal, c, "Pessoal (teste)");
    vm.AddEntry(v.Id, "GitHub", "rafael-teste", "gh-senha-falsa", "https://github.com");
    vm.AddEntry(v.Id, "E-mail", "rafael@example.com", "mail-senha-falsa", "https://mail.example.com");
    await vm.SaveAsync(v.Id);
    vm.Close(v.Id);
    Console.WriteLine($"Criado {pessoal.Path}");
}
if (!File.Exists(compartilhado.Path))
{
    if (!File.Exists(keyFile)) KcpKeyFile.Create(keyFile, null);
    using var c = new VaultCredentials(senhaCompartilhado, keyFile);
    var v = await vm.CreateAsync(compartilhado, c, "Compartilhado (teste)");
    vm.AddEntry(v.Id, "Netflix da casa", "casa@example.com", "nf-senha-falsa", "https://www.netflix.com");
    vm.AddEntry(v.Id, "GitHub da org", "org-teste", "org-senha-falsa", "https://github.com");
    await vm.SaveAsync(v.Id);
    vm.Close(v.Id);
    Console.WriteLine($"Criado {compartilhado.Path}");
}

using (var c = new VaultCredentials(senhaPessoal)) await vm.OpenAsync(pessoal, c, "Pessoal");
using (var c = new VaultCredentials(senhaCompartilhado, keyFile)) await vm.OpenAsync(compartilhado, c, "Compartilhado");

foreach (var v in vm.OpenVaults)
    Console.WriteLine($"Aberto: {v.DisplayName} [{v.KdfName}] em {v.Location}");

Console.WriteLine("\nTodas as entradas (busca unificada):");
foreach (var e in vm.Search(""))
    Console.WriteLine($"  [{e.VaultName}] {e.Title} — {e.UserName} — {e.Url}");

Console.WriteLine("\nSugestões de autofill para https://github.com/login:");
foreach (var e in vm.FindByUrl("https://github.com/login"))
    Console.WriteLine($"  [{e.VaultName}] {e.Title} ({e.UserName})");
