namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>A bounded, run-owned reservation of immutable source rows awaiting a
/// later projection boundary. This is not unfinished work belonging to an older
/// causal frame. Flush admits its actual messages into the supplied current frame.
/// Successful EOF/Stop must drain it before the generation is fenced.</summary>
public interface IReplayProjectionBoundary
{
    bool HasPendingProjection { get; }
    ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation);
}
