using Kavra.Services.AutoType;
using Vault.Core.AutoType;

namespace App.UI.Tests;

/// <summary>Registra o que seria digitado (sem tocar no teclado de verdade).</summary>
public sealed class FakeKeyInjector : IKeyInjector, IActiveWindowProvider, IGlobalHotkey
{
    public List<string> Events { get; } = [];
    public string Typed { get { lock (Events) return string.Concat(Events.ToArray().Select(e => e.StartsWith("char:") ? e[5..] : $"<{e}>")); } }
    public string? WindowTitle { get; set; }

    public Task EnsureReadyAsync(CancellationToken ct) => Task.CompletedTask;

    public Task SendCharAsync(int codePoint, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        Add(modifiers == AutoTypeModifiers.None ? "char:" + char.ConvertFromUtf32(codePoint) : $"{modifiers}+{char.ConvertFromUtf32(codePoint)}");
        return Task.CompletedTask;
    }

    public Task SendKeyAsync(AutoTypeKey key, AutoTypeModifiers modifiers, CancellationToken ct)
    {
        Add(modifiers == AutoTypeModifiers.None ? key.ToString() : $"{modifiers}+{key}");
        return Task.CompletedTask;
    }

    private void Add(string e) { lock (Events) Events.Add(e); }

    public string? GetActiveWindowTitle() => WindowTitle;

    public string? Description => "Ctrl+Alt+A";
    public event Action? Pressed;
    public void Press() => Pressed?.Invoke();
    public Task<bool> StartAsync(CancellationToken ct) => Task.FromResult(true);

    public void Dispose() { }
}
