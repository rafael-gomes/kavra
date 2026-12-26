using Kavra.Services;

namespace App.UI.Tests;

public sealed class FakeUiServices : IUiServices
{
    public string? Clipboard { get; set; }
    public Queue<PickedFile?> NextPicks { get; } = new();

    public Task<PickedFile?> PickFileAsync(string title, params string[] patterns) =>
        Task.FromResult(NextPicks.Count > 0 ? NextPicks.Dequeue() : null);

    public Queue<PickedFile?> NextCreates { get; } = new();

    public Task<PickedFile?> CreateFileAsync(string title, string suggestedName, string extension) =>
        Task.FromResult(NextCreates.Count > 0 ? NextCreates.Dequeue() : null);

    public List<Uri> OpenedUris { get; } = [];
    public TaskCompletionSource<Uri> BrowserOpened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<bool> OpenBrowserAsync(Uri uri)
    {
        OpenedUris.Add(uri);
        BrowserOpened.TrySetResult(uri);
        return Task.FromResult(true);
    }

    public Task SetClipboardTextAsync(string text) { Clipboard = text; return Task.CompletedTask; }
    public Task<string?> GetClipboardTextAsync() => Task.FromResult(Clipboard);
    public byte[]? ClipboardImage { get; set; }
    public Task<byte[]?> GetClipboardImageAsync() => Task.FromResult(ClipboardImage);
    public Task ClearClipboardAsync() { Clipboard = null; return Task.CompletedTask; }
}
