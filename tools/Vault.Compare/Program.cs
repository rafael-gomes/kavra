using Vault.Core;
using Vault.Storage.Local;

// Compara DOIS bancos .kdbx só para leitura: lista o que existe em um e não no outro (título · usuário · pasta).
// Nunca grava nada, nunca mostra nem guarda senhas de entradas. As senhas MESTRAS são pedidas no terminal, sem eco.
//
// Uso:  dotnet run --project tools/Vault.Compare -- <banco A> <banco B> [--keyfile-a ARQ] [--keyfile-b ARQ] [--so-contagem]

string? pathA = null, pathB = null, keyA = null, keyB = null;
var onlyCount = false;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--keyfile-a": keyA = args[++i]; break;
        case "--keyfile-b": keyB = args[++i]; break;
        case "--so-contagem": onlyCount = true; break;
        default:
            if (pathA is null) pathA = args[i]; else pathB ??= args[i];
            break;
    }
}
if (pathA is null || pathB is null)
{
    Console.Error.WriteLine("Uso: Vault.Compare <banco A> <banco B> [--keyfile-a ARQ] [--keyfile-b ARQ] [--so-contagem]");
    return 2;
}
if (Console.IsInputRedirected)
{
    Console.Error.WriteLine("Rode num terminal de verdade: as senhas mestras são digitadas sem eco (nada de pipe/redirecionamento).");
    return 2;
}

var a = await LoadAsync("A", pathA, keyA);
var b = await LoadAsync("B", pathB, keyB);
if (a is null || b is null) return 1;

static string Key(EntryRef e) => $"{e.Title.Trim().ToLowerInvariant()}|{e.UserName.Trim().ToLowerInvariant()}";
var keysA = a.Select(Key).ToHashSet();
var keysB = b.Select(Key).ToHashSet();
var onlyA = a.Where(e => !keysB.Contains(Key(e))).ToList();
var onlyB = b.Where(e => !keysA.Contains(Key(e))).ToList();

Console.WriteLine();
Console.WriteLine($"A: {a.Count} entradas   B: {b.Count} entradas   em comum (título + usuário): {a.Count - onlyA.Count}");
Console.WriteLine($"Só em A: {onlyA.Count}   Só em B: {onlyB.Count}");
if (!onlyCount)
{
    Print("Só em A", onlyA);
    Print("Só em B", onlyB);
}
return 0;

static void Print(string title, List<EntryRef> list)
{
    if (list.Count == 0) return;
    Console.WriteLine($"\n== {title} ==");
    foreach (var e in list.OrderBy(e => e.GroupPath).ThenBy(e => e.Title))
        Console.WriteLine($"  {e.Title}  ·  {e.UserName}  ·  {e.GroupPath}");
}

static async Task<List<EntryRef>?> LoadAsync(string label, string path, string? keyFile)
{
    if (!File.Exists(path)) { Console.Error.WriteLine($"Banco {label}: arquivo não encontrado."); return null; }
    var password = ReadHidden($"Senha mestra do banco {label} ({Path.GetFileName(path)}): ");
    try
    {
        using var cred = new VaultCredentials(password, keyFile);
        using var vm = new VaultManager();
        await vm.OpenAsync(new VaultLocation(new LocalFileStorageProvider(), path), cred);
        return vm.Search("").ToList(); // EntryRef não carrega senha
    }
    catch (Exception ex) when (ex is VaultAuthenticationException)
    {
        Console.Error.WriteLine($"Banco {label}: senha ou keyfile não abrem este banco.");
        return null;
    }
    finally
    {
        Array.Clear(password);
    }
}

static char[] ReadHidden(string prompt)
{
    Console.Error.Write(prompt);
    var buf = new List<char>();
    while (true)
    {
        var k = Console.ReadKey(intercept: true);
        if (k.Key == ConsoleKey.Enter) break;
        if (k.Key == ConsoleKey.Backspace) { if (buf.Count > 0) buf.RemoveAt(buf.Count - 1); continue; }
        if (!char.IsControl(k.KeyChar)) buf.Add(k.KeyChar);
    }
    Console.Error.WriteLine();
    var arr = buf.ToArray();
    buf.Clear();
    return arr;
}
