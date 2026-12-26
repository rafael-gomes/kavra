namespace Vault.Core;

/// <summary>Tipo de problema encontrado pelo relatório de saúde.</summary>
public enum HealthIssueKind
{
    /// <summary>A entrada não tem senha.</summary>
    EmptyPassword,
    /// <summary>Senha com pouca entropia estimada (ver <see cref="VaultManager.WeakBelowBits"/>).</summary>
    Weak,
    /// <summary>A mesma senha aparece em outras entradas (<see cref="HealthIssue.ReuseCount"/> = total de entradas).</summary>
    Reused,
    /// <summary>A validade da entrada já passou.</summary>
    Expired,
}

/// <summary>Um problema numa entrada. Nunca carrega a senha.</summary>
/// <param name="ReuseCount">Só em <see cref="HealthIssueKind.Reused"/>: quantas entradas usam esta senha.</param>
/// <param name="Bits">Só em <see cref="HealthIssueKind.Weak"/>: entropia estimada, em bits.</param>
public sealed record HealthIssue(EntryRef Entry, HealthIssueKind Kind, int? ReuseCount = null, double? Bits = null);

/// <summary>Resultado da análise local (nada sai do aparelho).</summary>
public sealed record HealthReport(int EntriesChecked, IReadOnlyList<HealthIssue> Issues)
{
    public int Count(HealthIssueKind kind) => Issues.Count(i => i.Kind == kind);
    public int EntriesWithIssues => Issues.Select(i => (i.Entry.VaultId, i.Entry.EntryId)).Distinct().Count();
}

/// <summary>Senha encontrada em vazamentos conhecidos.</summary>
/// <param name="Count">Quantas vezes ela aparece nas bases de vazamentos.</param>
public sealed record BreachFinding(EntryRef Entry, long Count);

public sealed record BreachReport(int EntriesChecked, IReadOnlyList<BreachFinding> Findings);
