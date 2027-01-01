namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Explicit registered owners for background durable work. Capture is
/// bounded by the resident host's admitted Run roster, never an ambient/latest Run.
/// The host closes capture admission and joins every lease before retiring storage.</summary>
public interface IReplayIndependentRunSource
{
    IReadOnlyList<IReplayIndependentRunLease> CaptureIndependentRuns(string owner);
}

/// <summary>Pins one original Run until its whole database/publication batch joins.
/// Enter selects the Run only; a committed event restores its own causal frame.</summary>
public interface IReplayIndependentRunLease : IDisposable
{
    Guid RunId { get; }
    IDisposable Enter();
}
