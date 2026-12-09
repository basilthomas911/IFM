namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Bounded diagnostic facts, never authority to complete or waive work.</summary>
public sealed record ReplayPendingWorkItem(string Kind, Guid MessageId, string Owner, string Stage);
public sealed record ReplayPendingWorkSnapshot(int Version, ReplayGeneration Generation, Guid FrameId,
    int OutstandingCausalWork, int RegisteredPendingItems, bool Truncated, IReadOnlyList<ReplayPendingWorkItem> Items);

/// <summary>In-process read only diagnostic capture; no actor/transport queries.</summary>
public interface IReplayPendingWorkDiagnostics
{
    ReplayPendingWorkSnapshot CapturePendingWork(int maximumItems = 16);
}
