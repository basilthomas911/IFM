using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Optional replay coordination at the real financial commit boundary.
/// The ledger/store remain authoritative. Preparation must be bounded, perform
/// no I/O and undo any partial preparation if it throws.</summary>
public interface IEmulatorObservationCommitTracker
{
    void VerifyOwner(IBacktestingEmulatorClock clock, string accountAlias);
    IEmulatorObservationCommit? Prepare(IReadOnlyList<FrameworkBrokerObservation> facts, long accountGeneration, long commitRevision);
}

public interface IEmulatorObservationCommit
{
    void ConfirmCommitted();
    /// <summary>Only when the store commit was never attempted.</summary>
    void ConfirmNotCommitted();
}
