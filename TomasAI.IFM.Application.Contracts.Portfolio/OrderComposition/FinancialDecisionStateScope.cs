namespace TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

/// <summary>Explicit financial state partition selected by the owning backtesting operation.
/// Continuing accounts retain the unscoped partition. Expired captured scopes cannot
/// become permission to read a successor Run's state.</summary>
public static class FinancialDecisionStateScope
{
    static readonly AsyncLocal<Lease?> current = new();
    public static Guid CurrentRunId => current.Value?.Read() ?? Guid.Empty;

    public static IDisposable Enter(Guid runId)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A financial Run identity is required.", nameof(runId));
        var lease = new Lease(runId, current.Value);
        current.Value = lease;
        return lease;
    }

    sealed class Lease(Guid runId, Lease? previous) : IDisposable
    {
        int disposed;
        public Guid Read()
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            return runId;
        }
        public void Dispose()
        {
            if (Volatile.Read(ref disposed) != 0) return;
            if (!ReferenceEquals(current.Value, this))
                throw new InvalidOperationException("Financial Run scopes must be released in order.");
            Interlocked.Exchange(ref disposed, 1);
            current.Value = previous;
        }
    }
}
