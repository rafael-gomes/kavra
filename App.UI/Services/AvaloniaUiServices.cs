using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Kavra.Services;

public sealed class AvaloniaUiServices(TopLevel topLevel) : IUiServices
{
    public async Task<PickedFile?> PickFileAsync(string title, params string[] patterns)
    {
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = patterns.Length == 0
                ? null
                : [new FilePickerFileType(title) { Patterns = patterns }, FilePickerFileTypes.All],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        var local = file.TryGetLocalPath();
        return local is not null
            ? new PickedFile(local, null, file.Name)
            : new PickedFile(null, file.Path, file.Name); // Android: content://...
    }

    public async Task<PickedFile?> CreateFileAsync(string title, string suggestedName, string extension)
    {
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension.Length == 0 ? null : extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = extension.Length == 0
                ? null
                : [new FilePickerFileType(title) { Patterns = ["*." + extension] }],
        });
        if (file is null) return null;
        var local = file.TryGetLocalPath();
        return local is not null
            ? new PickedFile(local, null, file.Name)
            : new PickedFile(null, file.Path, file.Name);
    }

    public Task<bool> OpenBrowserAsync(System.Uri uri) => topLevel.Launcher.LaunchUriAsync(uri);

    public async Task SetClipboardTextAsync(string text)
    {
        if (topLevel.Clipboard is { } cb) await cb.SetTextAsync(text);
    }

    public async Task<string?> GetClipboardTextAsync() =>
        topLevel.Clipboard is { } cb ? await cb.TryGetTextAsync() : null;

    public async Task<byte[]?> GetClipboardImageAsync()
    {
        if (topLevel.Clipboard is not { } cb) return null;
        using var bmp = await cb.TryGetBitmapAsync();
        if (bmp is null) return null;
        using var ms = new System.IO.MemoryStream();
        bmp.Save(ms);
        return ms.ToArray();
    }

    public async Task ClearClipboardAsync()
    {
        if (topLevel.Clipboard is { } cb) await cb.ClearAsync();
    }

    public void ShowMainWindow()
    {
        if (topLevel is not Window w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Show();
        w.Activate();
    }

    public void HideMainWindow()
    {
        if (topLevel is Window w) w.WindowState = WindowState.Minimized;
    }
}
