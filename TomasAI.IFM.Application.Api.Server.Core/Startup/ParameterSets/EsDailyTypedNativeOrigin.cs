using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Saved raw coordinates stay distinct from native trade and committed journal coordinates.</summary>
public sealed record EsDailyTypedPreparedSourceCoordinate(Guid ResidentSourceEpoch, long PreparedRowOrdinal,
    long OriginalRawOrdinal, long EventNs, long ReceiveNs, long AvailableNs, decimal Price,
    string SourceSha256, string? OriginalRowSha256);

/// <summary>Observed actual apply plus original committed association. An apply is not an input ACK.
/// Missing association carries no invented native coordinate or committed receipt.</summary>
public sealed record EsDailyTypedNativeOrigin(EsDailyFieldStatus Status, Guid RunId, Guid ResidentSourceEpoch,
    long OriginalRawOrdinal, ulong ActualApplySequence, long ActualAvailableNs, Guid ActualSourceCausalFrameId,
    Guid NativeTradeEpoch, long? NativeOrdinal, Guid? OriginalCommandId, string? OriginalCommandSha256,
    EsDailyCommittedExitFrame? Committed, string? Reason = null);

/// <summary>Actual resident producer observation. Calculation coordinates are not native journal coordinates.</summary>
public sealed record EsDailyTypedRamOrigin(Guid RunId, Guid ResidentSourceEpoch,
    EsDailyRamObservation Observation, long CalculationSourceOrdinal);

public sealed record EsDailyTypedOriginCapture(
    TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCaptureTrigger Trigger,
    EsDailyTypedNativeOrigin? Origin, EsDailyFactOnlyNativePublication? NativePublication, string? FinancialBlockReason)
{
    public EsDailyTypedRamOrigin? RamOrigin { get; init; }
}
