namespace TomasAI.IFM.Application.MarketData.Rust.Publication;

/// <summary>Explicit replay-only projection policy. Native book and inline broker
/// delivery are never buffered. The owner must flush before every business read,
/// timer and lifecycle boundary and join the remaining projection before fencing.</summary>
public sealed class ReplayQuoteProjectionPolicy
{
    /// <summary>Immutable technical publication policy identity.</summary>
    public const string Version = "Replay.FlatRawQuoteProjection.v1";
    readonly Func<bool> canBuffer;

    /// <summary>Binds the exact run ledger eligibility check; no default opt-in.</summary>
    public ReplayQuoteProjectionPolicy(Func<bool> canBuffer)
        => this.canBuffer = canBuffer ?? throw new ArgumentNullException(nameof(canBuffer));

    /// <summary>True only while the exact run ledger proves flat and has no orders.</summary>
    public bool CanBuffer => canBuffer();
}
