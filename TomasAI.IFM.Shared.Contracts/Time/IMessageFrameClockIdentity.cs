namespace TomasAI.IFM.Shared.Time;

/// <summary>Optional causal replay scope on an explicitly controlled clock.
/// Physical diagnostics and ordinary clocks do not implement this contract.</summary>
public interface IMessageFrameClockIdentity : IMessageClockIdentity
{
    /// <summary>Current admitted root frame, independent of tracing or causation ID.</summary>
    Guid? ReplayFrameId { get; }

    /// <summary>Enters validated received/root frame identity for asynchronous descendants.</summary>
    IDisposable EnterReplayFrame(Guid runId, Guid generation, Guid frameId);
}
