namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Identifies one accepted fresh run; generations cannot share mutable replay work.</summary>
public sealed record ReplayGeneration
{
    public Guid RunId { get; }
    public long Generation { get; }

    public ReplayGeneration(Guid runId, long generation)
    {
        if (runId == Guid.Empty) throw new ArgumentException("Run identity is required.", nameof(runId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        RunId = runId;
        Generation = generation;
    }
}
