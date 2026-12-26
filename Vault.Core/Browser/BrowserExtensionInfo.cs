namespace Vault.Core.Browser;

/// <summary>Identificadores que ligam a extensão ao host nativo (os mesmos valores estão em extensao-navegador/manifest.json).</summary>
public static class BrowserExtensionInfo
{
    /// <summary>Nome do host nativo registrado nos navegadores.</summary>
    public const string HostName = "dev.rafael.kavra";

    /// <summary>ID da extensão no Chrome/Chromium/Edge/Brave: derivado da chave pública do manifest, por isso é fixo.</summary>
    public const string ChromeExtensionId = "fkjacicfjgepdcggaiiopadllncgnchn";

    /// <summary>ID da extensão no Firefox (<c>browser_specific_settings.gecko.id</c>).</summary>
    public const string FirefoxExtensionId = "kavra@rafael.dev";
}
