using System;
using System.IO;
using System.Text.Json;

namespace Kavra.Services;

/// <summary>
/// Preferências do usuário (nada secreto). Valores fora do intervalo são corrigidos ao carregar, então um arquivo
/// editado à mão ou de uma versão antiga nunca deixa o app num estado inválido.
/// </summary>
public sealed record UserSettings
{
    /// <summary>Minutos em segundo plano até bloquear tudo. 0 = nunca.</summary>
    public int AutoLockMinutes { get; init; } = 5;

    /// <summary>Segundos até limpar a área de transferência depois de copiar. 0 = não limpar.</summary>
    public int ClipboardClearSeconds { get; init; } = 20;

    /// <summary>"system", "light" ou "dark".</summary>
    public string Theme { get; init; } = "system";

    /// <summary>Guardar uma cópia dos bancos remotos neste aparelho (abrir sem conexão, enviar depois).</summary>
    public bool OfflineCache { get; init; } = true;

    /// <summary>Android 11+: sugerir contas na faixa do teclado, além da lista do autofill.</summary>
    public bool InlineSuggestions { get; init; } = true;

    /// <summary>Desktop: segundos entre pedir o auto-type e começar a digitar (tempo para focar a janela de destino).</summary>
    public int AutoTypeDelaySeconds { get; init; } = 3;

    /// <summary>Desktop: deixar a extensão do navegador pedir contas ao Kavra (desligado até o usuário ativar).</summary>
    public bool BrowserIntegration { get; init; }

    /// <summary>O usuário já leu o aviso de que baixar o ícone de um site revela o IP do aparelho a esse site.</summary>
    public bool FaviconNoticeAccepted { get; init; }

    // Padrões do gerador de senhas.
    public int GeneratorLength { get; init; } = 20;
    public bool GeneratorLower { get; init; } = true;
    public bool GeneratorUpper { get; init; } = true;
    public bool GeneratorDigits { get; init; } = true;
    public bool GeneratorSymbols { get; init; } = true;
    public bool GeneratorExcludeSimilar { get; init; } = true;
    /// <summary>Números e símbolos coloridos nas senhas reveladas.</summary>
    public bool ColorizePasswords { get; init; } = true;
    /// <summary>"logos" (padrão), "icons" ou "letter".</summary>
    public string EntryIcons { get; init; } = "logos";
    /// <summary>Transições e animações curtas (o "Remover animações" do Android também desliga).</summary>
    public bool Animations { get; init; } = true;

    public static readonly int[] AutoLockOptions = [1, 2, 5, 10, 15, 30, 0];
    public static readonly int[] ClipboardOptions = [10, 20, 30, 60, 0];
    public static readonly int[] AutoTypeDelayOptions = [1, 2, 3, 5, 10];

    /// <summary>Corrige o que estiver fora do permitido (mantém o resto).</summary>
    public UserSettings Sanitized() => this with
    {
        AutoLockMinutes = Array.IndexOf(AutoLockOptions, AutoLockMinutes) >= 0 ? AutoLockMinutes : 5,
        ClipboardClearSeconds = Array.IndexOf(ClipboardOptions, ClipboardClearSeconds) >= 0 ? ClipboardClearSeconds : 20,
        AutoTypeDelaySeconds = Array.IndexOf(AutoTypeDelayOptions, AutoTypeDelaySeconds) >= 0 ? AutoTypeDelaySeconds : 3,
        Theme = Theme is "light" or "dark" ? Theme : "system",
        GeneratorLength = Math.Clamp(GeneratorLength, 8, 64),
        // O gerador precisa de ao menos um tipo de caractere.
        GeneratorLower = GeneratorLower || !(GeneratorUpper || GeneratorDigits || GeneratorSymbols),
    };
}

/// <summary>Lê/grava <see cref="UserSettings"/> em JSON (padrão: ~/.config/Kavra/user-settings.json).</summary>
public sealed class UserSettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string DefaultPath => Path.Combine(Vault.Core.AppPaths.DataDirectory, "user-settings.json");

    public UserSettings Load()
    {
        try
        {
            if (File.Exists(filePath))
                return (JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(filePath), Json) ?? new()).Sanitized();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Arquivo corrompido não pode impedir o app de abrir: volta aos padrões.
        }
        return new UserSettings();
    }

    public void Save(UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var tmp = filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings.Sanitized(), Json));
            File.Move(tmp, filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Não conseguir gravar a preferência não pode derrubar o app.
        }
    }
}
