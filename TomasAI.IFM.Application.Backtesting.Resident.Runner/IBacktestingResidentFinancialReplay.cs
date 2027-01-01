using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;

/// <summary>Actual per-Run source/clock/journal/quote owner. Awaited effects stay outside synchronous hot scopes.</summary>
public interface IBacktestingResidentFinancialReplay
{
    void SetSubmissionProgressObserver(Action<EsDailyRuntimeGroupResult>? observer) {}
    EsDailyRamSourceKind? SourceKind => null;
    string SnapshotNamespace { get; }
    string EvaluationScope { get; }
    long KnowledgeCutNs { get; }
    CancellationToken MaterialLifetime { get; }
    bool RequiresSourceContinuation { get; }
    EsDailyTypedOriginCapture BindOrigin(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedPreparedSourceCoordinate preparedSource);
    ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token);
    ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate source, CancellationToken token);
    ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token);
    ValueTask<EsDailyTypedApplicationResult> EvaluateAsync(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedSnapshotInputs inputs,
        CancellationToken token, IEsDailyRuntimeSourceAudit? sourceAudit);
}
