using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Initialized ordinary owners and immutable original decoded frames. Construction starts no owner.
/// The native wrapper authenticates actual publications and original journal commits before its real ACK.</summary>
public sealed record BacktestingResidentFinancialSourceResources(
    ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Work,
    ObservedNativeJournalEpoch Native, IReplayPublicationSink OriginalPublications,
    IReadOnlyList<ReplayScheduledInput<ReplayMarketFrame>> Frames, string OriginalSourceSha256,
    BacktestingEmulatorClock EmulatorClock, EmulatorLedger Ledger, ReplayContractBinding Instrument,
    EsDailyPaperOwner Paper, ITradeBroker Broker, EsDailyFactOnlyNativeMemory Facts,
    ReplayInitialHistoryReceipt? InitialHistory = null);

/// <summary>Explicit finite application limits, not financial readiness or fixture authority.</summary>
public sealed record BacktestingResidentFinancialSourceSettings(string SnapshotNamespace,
    string EvidencePath, int MaximumSourceFrames, int MaximumTimerFrames, int MaximumTimerCallbacks,
    int MaximumBrokerRecords, int MaximumEvidenceBytes, long PreparedPrefixLastOrdinal = 0)
{
    // The qualified RTH case's declared timer periods imply a conservative 245,843 callbacks.
    // Existing profiles retain their declared smaller budgets; this is the finite RAM-profile ceiling.
    public const int MaximumPreparedRamTimerCallbacks = 262144;
}
