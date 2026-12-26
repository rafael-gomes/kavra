using System;
using System.Threading.Tasks;

namespace Kavra.Services;

/// <summary>Arquivo escolhido no seletor: caminho local (desktop) ou URI de documento (Android).</summary>
public sealed record PickedFile(string? LocalPath, Uri? DocumentUri, string Name);

/// <summary>Serviços que dependem da janela/plataforma. A View fornece a implementação real.</summary>
public interface IUiServices
{
    /// <summary>
    /// Abre o seletor de arquivos do sistema. No desktop devolve um caminho local; no Android, uma URI
    /// de documento (content://), que pode ser do armazenamento, do Google Drive, do Dropbox...
    /// Null se cancelado.
    /// </summary>
    Task<PickedFile?> PickFileAsync(string title, params string[] patterns);

    /// <summary>
    /// Abre o seletor "salvar como" do sistema para criar um arquivo novo (desktop: caminho local;
    /// Android: documento criado vazio, content://). Null se cancelado.
    /// </summary>
    Task<PickedFile?> CreateFileAsync(string title, string suggestedName, string extension);

    /// <summary>Abre a URL no navegador padrão (autorização OAuth).</summary>
    Task<bool> OpenBrowserAsync(Uri uri);

    Task SetClipboardTextAsync(string text);
    Task<string?> GetClipboardTextAsync();
    Task ClearClipboardAsync();

    /// <summary>Imagem (PNG) que está na área de transferência, ou null se não há (ou a plataforma não suporta).</summary>
    Task<byte[]?> GetClipboardImageAsync() => Task.FromResult<byte[]?>(null);

    /// <summary>Desktop: traz a janela do app para a frente (atalho global do auto-type). Padrão: nada.</summary>
    void ShowMainWindow() { }

    /// <summary>Desktop: minimiza a janela para o foco voltar ao app de destino antes de digitar. Padrão: nada.</summary>
    void HideMainWindow() { }
}
