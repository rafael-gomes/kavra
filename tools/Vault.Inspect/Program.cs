// Diagnóstico de um .kdbx + keyfile, para quando "a senha está certa mas não abre".
// Roda na SUA máquina; nada sai dela. Sem --abrir só lê o cabeçalho (sem senha, sem descriptografar).
// Com --abrir pede a senha (oculta) e testa variações; nunca imprime a senha nem o conteúdo do banco.
//   dotnet run --project tools/Vault.Inspect -- banco.kdbx [keyfile] [--abrir]
using System.Buffers.Binary;
using System.Text;
using Vault.Core;
using Vault.Storage.Local;

var pos = args.Where(a => !a.StartsWith("--")).ToArray();
if (pos.Length == 0) { Console.WriteLine("Uso: Vault.Inspect banco.kdbx [keyfile] [--abrir]"); return; }
var dbPath = pos[0];
var keyPath = pos.Length > 1 ? pos[1] : null;
var abrir = args.Contains("--abrir");

InspectHeader(File.ReadAllBytes(dbPath));
if (keyPath is not null) InspectKeyFile(File.ReadAllBytes(keyPath));
if (abrir) await TryOpenAsync(dbPath, keyPath);

static void InspectHeader(byte[] d)
{
    Console.WriteLine("== Banco ==");
    Console.WriteLine($"Tamanho: {d.Length} bytes");
    if (d.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(d) != 0x9AA2D903u)
    { Console.WriteLine("Não parece um KDBX (assinatura inválida)."); return; }
    var sig2 = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
    var minor = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8));
    var major = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10));
    Console.WriteLine($"Formato: KDBX {major}.{minor} (assinatura 0x{sig2:X8})");
    var p = 12;
    while (p < d.Length)
    {
        var id = d[p++];
        int len;
        if (major >= 4) { len = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p)); p += 4; }
        else { len = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p)); p += 2; }
        if (len < 0 || p + len > d.Length) { Console.WriteLine("Cabeçalho truncado."); return; }
        var v = d.AsSpan(p, len);
        switch (id)
        {
            case 2: Console.WriteLine($"Cifra: {Cipher(v)}"); break;
            case 3: Console.WriteLine($"Compressão: {(BinaryPrimitives.ReadUInt32LittleEndian(v) == 1 ? "gzip" : "nenhuma")}"); break;
            case 6: Console.WriteLine($"KDF: AES-KDF, {BinaryPrimitives.ReadUInt64LittleEndian(v):N0} rodadas"); break;
            case 11: PrintKdf(v); break;
        }
        p += len;
        if (id == 0) break;
    }
}

static string Cipher(ReadOnlySpan<byte> u) => Convert.ToHexString(u) switch
{
    "31C1F2E6BF714350BE5805216AFC5AFF" => "AES-256",
    "D6038A2B8B6F4CB5A524339A31DBB59A" => "ChaCha20",
    "AD68F29F576F4BB9A36AD47AF965346C" => "Twofish",
    var o => "desconhecida " + o,
};

static void PrintKdf(ReadOnlySpan<byte> v)
{
    var p = 2; // versão do VariantDictionary
    var kv = new Dictionary<string, string>();
    while (p < v.Length && v[p] != 0)
    {
        var type = v[p++];
        var nl = BinaryPrimitives.ReadInt32LittleEndian(v[p..]); p += 4;
        var name = Encoding.UTF8.GetString(v.Slice(p, nl)); p += nl;
        var vl = BinaryPrimitives.ReadInt32LittleEndian(v[p..]); p += 4;
        var val = v.Slice(p, vl); p += vl;
        kv[name] = type switch
        {
            0x04 => BinaryPrimitives.ReadUInt32LittleEndian(val).ToString(),
            0x05 => BinaryPrimitives.ReadUInt64LittleEndian(val).ToString(),
            0x0C => BinaryPrimitives.ReadInt32LittleEndian(val).ToString(),
            0x0D => BinaryPrimitives.ReadInt64LittleEndian(val).ToString(),
            0x18 => Encoding.UTF8.GetString(val),
            0x42 when name == "$UUID" => Convert.ToHexString(val),
            _ => $"<{vl} bytes>",
        };
    }
    var tipo = kv.GetValueOrDefault("$UUID") switch
    {
        "C9D9F39A628A4460BF740D08C18A4FEA" => "AES-KDF",
        "EF636DDF8C29444B91F7A9A403E30A0C" => "Argon2d",
        "9E298B1956DB4773B23DFC3EC6F0A1E6" => "Argon2id",
        var o => "desconhecido " + o,
    };
    Console.WriteLine($"KDF: {tipo}");
    foreach (var (k, val) in kv.Where(x => x.Key is "R" or "M" or "I" or "P" or "V")) // R=rodadas AES; M,I,P,V=Argon2 (memória, iterações, paralelismo, versão)
        Console.WriteLine($"  {k} = {val}" + (k == "M" && ulong.TryParse(val, out var m) ? $" ({m / 1048576} MiB)" : ""));
}

static void InspectKeyFile(byte[] k)
{
    Console.WriteLine("== Keyfile ==");
    Console.WriteLine($"Tamanho: {k.Length} bytes");
    var temBom = k.Length >= 3 && k[0] == 0xEF && k[1] == 0xBB && k[2] == 0xBF;
    var txt = Encoding.UTF8.GetString(k).TrimStart('﻿');
    string tipo;
    if (txt.TrimStart().StartsWith("<?xml") || txt.Contains("<KeyFile"))
        tipo = txt.Contains("<Version>2") ? "XML versão 2 (com hash)" : "XML versão 1 (base64)";
    else if (k.Length == 32) tipo = "32 bytes binários (usados direto)";
    else if (txt.Trim().Length == 64 && txt.Trim().All(Uri.IsHexDigit)) tipo = "64 caracteres hexadecimais";
    else tipo = "arquivo qualquer (a chave é o SHA-256 do conteúdo)";
    Console.WriteLine($"Tipo: {tipo}");
    Console.WriteLine($"BOM UTF-8: {(temBom ? "sim" : "não")}; CRLF: {(txt.Contains("\r\n") ? "sim" : "não")}");
}

static async Task TryOpenAsync(string dbPath, string? keyPath)
{
    Console.Write("\nSenha (não aparece na tela): ");
    var sb = new StringBuilder();
    if (Console.IsInputRedirected) sb.Append(Console.ReadLine());
    else
        while (Console.ReadKey(true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
            else if (key.KeyChar != '\0') sb.Append(key.KeyChar);
        }
    Console.WriteLine();
    var typed = sb.ToString();
    Console.WriteLine($"Senha digitada: {typed.Length} caracteres, {Encoding.UTF8.GetByteCount(typed)} bytes UTF-8");

    var variantes = new (string Nome, string Senha)[]
    {
        ("como digitada", typed),
        ("sem espaços nas pontas", typed.Trim()),
        ("normalizada NFC", typed.Normalize(NormalizationForm.FormC)),
        ("normalizada NFD", typed.Normalize(NormalizationForm.FormD)),
        ("normalizada NFKC", typed.Normalize(NormalizationForm.FormKC)),
    }.DistinctBy(v => v.Senha).ToArray();

    var keyBytes = keyPath is null ? null : File.ReadAllBytes(keyPath);
    var loc = new VaultLocation(new LocalFileStorageProvider(), Path.GetFullPath(dbPath));
    Console.WriteLine("\n== Tentativas (o app grava nada) ==");
    foreach (var (nome, senha) in variantes)
    {
        foreach (var modo in keyPath is null ? new[] { "sem keyfile" } : new[] { "keyfile por caminho", "keyfile por bytes" })
        {
            if (senha.Length == 0 && keyPath is null) continue;
            using var cred = modo switch
            {
                "keyfile por caminho" => new VaultCredentials(senha, keyPath),
                "keyfile por bytes" => VaultCredentials.WithKeyFileData(senha, keyBytes!),
                _ => new VaultCredentials(senha),
            };
            try
            {
                using var vm = new VaultManager();
                await vm.OpenAsync(loc, cred);
                Console.WriteLine($"  ABRIU  | senha {nome} | {modo}");
            }
            catch (VaultAuthenticationException) { Console.WriteLine($"  falhou | senha {nome} | {modo} (senha/keyfile incorretos)"); }
            catch (Exception ex) { Console.WriteLine($"  ERRO   | senha {nome} | {modo}: {ex.GetType().Name}: {ex.Message}"); }
        }
    }
}
