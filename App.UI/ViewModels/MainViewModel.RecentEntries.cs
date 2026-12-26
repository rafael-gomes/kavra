using System;
using System.Collections.ObjectModel;
using System.Linq;
using Vault.Core;

namespace Kavra.ViewModels;

/// <summary>
/// "Usadas recentemente" na aba Senhas: as últimas entradas abertas ou copiadas, dos bancos abertos.
/// Só os ids ficam num arquivo do app (<see cref="RecentEntriesStore"/>); nada vai para o KDBX.
/// </summary>
public partial class MainViewModel
{
    public const int RecentEntriesShown = 6;

    public ObservableCollection<EntryRef> RecentEntryRows { get; } = [];

    private RecentEntriesStore? _recentFallback;
    private RecentEntriesStore RecentEntryStore => _services.RecentEntries ?? (_recentFallback ??= new RecentEntriesStore(null));

    /// <summary>Só na visão "Todas", sem busca nem filtro de banco, quando há algo para mostrar.</summary>
    public bool ShowRecentEntries => RecentEntryRows.Count > 0 && GroupFilter is null && string.IsNullOrEmpty(SearchText)
                                     && SelectedVaultFilter?.VaultId is null && !IsAutofillPicking;

    private OpenVault? VaultOf(EntryRef e) => Vaults.FirstOrDefault(v => v.Id == e.VaultId);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenRecentEntry(EntryRef entry) => SelectedEntry = entry;

    internal void RememberUse(EntryRef entry)
    {
        if (IsAutofillPicking || VaultOf(entry) is not { } v) return;
        RecentEntryStore.Touch(v.Location.Provider.ProviderId, v.Location.Path, entry.EntryId, _services.Time.GetUtcNow());
        RefreshRecentEntries();
    }

    private void ForgetUse(EntryRef entry)
    {
        if (VaultOf(entry) is not { } v) return;
        RecentEntryStore.Forget(v.Location.Provider.ProviderId, v.Location.Path, entry.EntryId);
        RefreshRecentEntries();
    }

    private void RefreshRecentEntries()
    {
        RecentEntryRows.Clear();
        if (Vaults.Count > 0)
        {
            var all = _vaults.Search("").ToDictionary(e => (e.VaultId, e.EntryId));
            foreach (var r in RecentEntryStore.Load())
            {
                var vault = Vaults.FirstOrDefault(v => v.Location.Provider.ProviderId == r.ProviderId && v.Location.Path == r.Path);
                if (vault is null || !all.TryGetValue((vault.Id, r.EntryId), out var entry)) continue;
                RecentEntryRows.Add(entry);
                if (RecentEntryRows.Count == RecentEntriesShown) break;
            }
        }
        OnPropertyChanged(nameof(ShowRecentEntries));
    }
}
