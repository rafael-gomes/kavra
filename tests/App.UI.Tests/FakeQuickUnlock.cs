using Kavra.Services;

namespace App.UI.Tests;

/// <summary>Biometria falsa: guarda senhas em memória e conta quantos prompts foram mostrados.</summary>
public sealed class FakeQuickUnlock : IQuickUnlock
{
    private readonly Dictionary<string, (string Password, bool Strong)> _store = [];

    public QuickUnlockState State { get; set; } = QuickUnlockState.Available;
    public int Prompts { get; private set; }
    public bool UserCancels { get; set; }
    public HashSet<string> InvalidateOnNextUnlock { get; } = [];

    public bool IsEnrolled(string vaultKey) => _store.ContainsKey(vaultKey);
    public bool IsStrongOnly(string vaultKey) => _store.TryGetValue(vaultKey, out var v) && v.Strong;
    public bool IsStrong(string vaultKey) => _store[vaultKey].Strong;
    public string StoredPassword(string vaultKey) => _store[vaultKey].Password;

    public Task<bool> EnrollAsync(string vaultKey, string password, bool strongOnly)
    {
        Prompts++;
        if (UserCancels) return Task.FromResult(false);
        _store[vaultKey] = (password, strongOnly);
        return Task.FromResult(true);
    }

    public Task<QuickUnlockResult> UnlockAsync(IReadOnlyList<string> vaultKeys, string reason)
    {
        Prompts++;
        if (UserCancels) return Task.FromResult(QuickUnlockResult.Cancelled);
        var invalid = vaultKeys.Where(InvalidateOnNextUnlock.Contains).ToList();
        var pw = vaultKeys.Where(k => _store.ContainsKey(k) && !invalid.Contains(k))
            .ToDictionary(k => k, k => _store[k].Password);
        return Task.FromResult(new QuickUnlockResult(pw, invalid));
    }

    public void Remove(string vaultKey) => _store.Remove(vaultKey);

    public void SetPassword(string vaultKey, string password) => _store[vaultKey] = (password, false);
}
