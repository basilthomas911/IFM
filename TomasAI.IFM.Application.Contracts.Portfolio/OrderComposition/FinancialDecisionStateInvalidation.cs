using System.Collections.Concurrent;

namespace TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

/// <summary>Owner invalidation occurs before financial mutation. A failed transaction may invalidate, never authorize, a snapshot.</summary>
public static class FinancialDecisionStateInvalidation
{
    static readonly ConcurrentDictionary<(Guid RunId, int PortfolioId), long> generations = new();
    public static long Current(int portfolioId) => generations.GetOrAdd((FinancialDecisionStateScope.CurrentRunId, portfolioId), 1);
    public static long Invalidate(int portfolioId) => generations.AddOrUpdate((FinancialDecisionStateScope.CurrentRunId, portfolioId), 2, (_, previous) => checked(previous + 1));

    /// <summary>Run owner calls after material work and captured consumers join.</summary>
    public static void RetireRun(Guid runId)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A financial Run identity is required.", nameof(runId));
        foreach (var key in generations.Keys)
            if (key.RunId == runId) generations.TryRemove(key, out _);
    }
}
