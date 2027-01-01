using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Actual normal frame/source/journal/quote/exit owner, supplied by the initialized normal financial graph.
/// HistoricalNativeSourceUpdate is calculation context, never a committed original-source acknowledgment.</summary>
public interface IBacktestingResidentFinancialSourceOwner
{
    Guid RunId { get; }
    Guid SourceEpoch { get; }
    string SnapshotNamespace { get; }
    string EvaluationScope { get; }
    long KnowledgeCutNs { get; }
    EsDailyTypedNativeOrigin? CurrentOrigin { get; }
    EsDailyFactOnlyNativePublication? CurrentNativePublication { get; }
    /// <summary>Explicit prepared/live RAM producer. Legacy native/journal owners expose neither.</summary>
    EsDailyRamSource? RamSource => null;
    EsDailyTypedRamOrigin? CurrentRamOrigin => null;
    string PhysicalClockDomain { get; }
    long PhysicalNowNs();
    CancellationToken MaterialLifetime { get; }
    bool RequiresSourceContinuation { get; }
    bool ObservedDrained { get; }
    string? EvidencePath { get; }
    IDisposable EnterCurrentFrame();
    ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token);
    ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate source, CancellationToken token);
    ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token);
    ValueTask PrepareCompletionAsync(CancellationToken token);
    Task JoinAsync(CancellationToken token);
}
