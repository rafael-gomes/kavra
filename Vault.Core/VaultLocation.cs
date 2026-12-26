using Vault.Storage;

namespace Vault.Core;

/// <summary>Onde um banco está: o provedor e o caminho dentro dele.</summary>
public sealed record VaultLocation(IStorageProvider Provider, string Path)
{
    /// <summary>Caminho para mostrar ao usuário (o provedor pode traduzir, ex.: URI content:// → nome).</summary>
    public string DisplayPath => Provider.DescribePath(Path);

    public override string ToString() => $"{Provider.ProviderId}:{DisplayPath}";
}
