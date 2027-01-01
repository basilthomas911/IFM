using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Neutral receipt for an exact Reference-domain publication; avoids a reverse contract dependency.</summary>
[MessagePackObject]
public sealed record EsDailyParameterReference([property: Key(0)] Guid SetId, [property: Key(1)] int Version,
    [property: Key(2)] string ComponentCode, [property: Key(3)] string PayloadSha256);

[MessagePackObject]
public sealed record EsDailyGuardSnapshot
{
    [Key(0)] public EsDailyParameterReference Reference { get; init; } = default!;
    [Key(1)] public DateOnly ForecastMonth { get; init; }
    [Key(2)] public Guid CalculationEventId { get; init; }
    [Key(3)] public string HistoryFenceHash { get; init; } = "";
    [Key(4)] public double AtrQ40 { get; init; }
    [Key(5)] public double EfficiencyQ40 { get; init; }
    [Key(6)] public double VwapQ80 { get; init; }
    [Key(7)] public double RthReturnQ80 { get; init; }
    [Key(8)] public double DownsideQ60 { get; init; }
    [Key(9)] public DateOnly HistoryStart { get; init; }
    [Key(10)] public int HistoryWaves { get; init; }
    [Key(11)] public int Signal15Samples { get; init; }
    [Key(12)] public long MaximumEvidenceNs { get; init; }
    [Key(13)] public long CalculationEventLogId { get; init; }
    [Key(14)] public Guid CalculationCommandId { get; init; }
}

[MessagePackObject]
public sealed record EsDailyIndicatorEvidence
{
    [Key(0)] public Guid EmaEventId { get; init; }
    [Key(1)] public Guid AtrEventId { get; init; }
    [Key(2)] public long BarEndNs { get; init; }
    [Key(3)] public long PublishedNs { get; init; }
    [Key(4)] public double Ema20 { get; init; }
    [Key(5)] public double Ema50 { get; init; }
    [Key(6)] public double Ema200 { get; init; }
    [Key(7)] public double Atr14 { get; init; }
    [Key(8)] public long EmaEventLogId { get; init; }
    [Key(9)] public long AtrEventLogId { get; init; }
}

[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailySourceFrame>), 5)]
public sealed record EsDailySourceFrame([property: Key(0)] long Ordinal, [property: Key(1)] long EventNs,
    [property: Key(2)] decimal Price, [property: Key(3)] long Size, [property: Key(4)] EsDailyIndicatorEvidence Indicators)
{
    [Key(5)] public long? OriginalSourceOrdinal { get; init; }
    /// <summary>Original native raw-source receipt cut, not wall-clock detector publication time.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    [Key(6)] public long? ObservationAvailableNs {get;init;}
}

[MessagePackObject]
public sealed record EsDailyGuardInput([property: Key(0)] double AtrRatio, [property: Key(1)] double ReversalEfficiency,
    [property: Key(2)] double VwapDistanceT, [property: Key(3)] double RthReturnT);

[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyWaveCheckpoint>), 13)]
public sealed record EsDailyWaveCheckpoint
{
    [Key(0)] public int Direction { get; init; }
    [Key(1)] public long DcOrdinal { get; init; }
    [Key(2)] public long DcNs { get; init; }
    [Key(3)] public decimal DcPrice { get; init; }
    [Key(4)] public double Threshold { get; init; }
    [Key(5)] public EsDailyIndicatorEvidence Indicators { get; init; } = new();
    [Key(6)] public bool StrongEmaAtDc { get; init; }
    [Key(7)] public bool RthDc { get; init; }
    [Key(8)] public bool FirstExtensionObserved { get; init; }
    [Key(9)] public bool MorningConsumed { get; init; }
    [Key(10)] public decimal MinimumSinceDc { get; init; }
    [Key(11)] public EsDailyGuardInput? GuardInput { get; init; }
    [Key(12)] public double? First15DownsideT { get; init; }
    [Key(13)] public EsDailySourceTuple? First15Crossing { get; init; }
    [Key(14)] public EsDailySourceTuple? First25Crossing { get; init; }
    [Key(15)] public EsDailySourceTuple? FirstHalfCrossing { get; init; }
    [Key(16)] public EsDailySourceTuple? FirstExtension { get; init; }
    [Key(17)] public EsDailySourceTuple? Replacement { get; init; }
    [Key(18)] public EsDailySourceTuple? DcSourceTuple { get; init; }
    [Key(19)] public bool? SourceFactsCompleteSinceDc { get; init; }
}

[MessagePackObject]
public sealed record EsDailyPressureEvidence([property: Key(0)] bool Qualified, [property: Key(1)] double? Activity,
    [property: Key(2)] double Efficiency, [property: Key(3)] double? GapVolumeShare,
    [property: Key(4)] double CoverageSeconds, [property: Key(5)] long MaximumSourceNs,
    [property: Key(6)] bool HistoryQualified, [property: Key(7)] double? FailureSeverity);

[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyEntryDecision>), 19)]
public sealed record EsDailyEntryDecision
{
    [Key(0)] public Guid Id { get; init; }
    [Key(1)] public string Policy { get; init; } = "";
    [Key(2)] public EsDailyHistoryClock Clock { get; init; }
    [Key(3)] public int WaveDirection { get; init; }
    [Key(4)] public int TradeDirection { get; init; }
    [Key(5)] public long DcOrdinal { get; init; }
    [Key(6)] public long DcNs { get; init; }
    [Key(7)] public decimal DcPrice { get; init; }
    [Key(8)] public double Threshold { get; init; }
    [Key(9)] public long SignalOrdinal { get; init; }
    [Key(10)] public long SignalNs { get; init; }
    [Key(11)] public decimal SignalPrice { get; init; }
    [Key(12)] public decimal TrailDistance { get; init; }
    [Key(13)] public decimal? SignalTarget { get; init; }
    [Key(14)] public decimal? EntryFraction { get; init; }
    [Key(15)] public EsDailyIndicatorEvidence DcIndicators { get; init; } = new();
    [Key(16)] public EsDailyPressureEvidence Pressure { get; init; } = default!;
    [Key(17)] public bool Accepted { get; init; }
    [Key(18)] public string Reason { get; init; } = "";
    [Key(19)]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyMorningBearEntry? MorningBear { get; init; }
}

[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailySessionActivation>), 18)]
public sealed record EsDailySessionActivation
{
    [Key(0)] public Guid SourceEpoch { get; init; }
    [Key(1)] public EsDailyParameterReference Portfolio { get; init; } = default!;
    [Key(2)] public EsDailyGuardSnapshot Guard { get; init; } = default!;
    [Key(3)] public EsDailyHistoryDefinition History { get; init; } = default!;
    [Key(4)] public DateOnly[] PriorEligibleSessions { get; init; } = [];
    [Key(5)] public DateTime RthOpenUtc { get; init; }
    [Key(6)] public DateTime FlattenUtc { get; init; }
    [Key(7)] public string CalendarVersion { get; init; } = "";
    [Key(8)] public bool CaptureOnly { get; init; }
    [Key(9)] public string AccountAlias { get; init; } = "";
    [Key(10)] public int PortfolioId { get; init; }
    [Key(11)] public int FundId { get; init; }
    [Key(12)] public long HistorySnapshotEventLogId { get; init; }
    [Key(13)] public long HistorySnapshotStreamVersion { get; init; }
    [Key(14)] public string SourceResolution { get; init; } = "RawTrades.v1";
    [Key(15)] public Guid AssignmentId { get; init; }
    [Key(16)] public long AssignmentRevision { get; init; }
    [Key(17)] public bool PressureHistoryOnly { get; init; }
    [Key(18)]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyMorningBearPolicy? MorningBear { get; init; }
}

[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.PreserveArrayShapeFormatter<EsDailySessionDefinition>))]
public sealed record EsDailySessionDefinition
{
    [Key(0)] public EsDailySessionEntityId Id { get; init; }
    [Key(1)] public long Revision { get; init; }
    [Key(2)] public EsDailySessionActivation Activation { get; init; } = default!;
    [Key(3)] public long LastOrdinal { get; init; }
    [Key(4)] public long LastEventNs { get; init; }
    [Key(5)] public decimal LastPrice { get; init; }
    [Key(6)] public FuturesItiSignalV2ReadModel? BullNative { get; init; }
    [Key(7)] public FuturesItiSignalV2ReadModel? BearNative { get; init; }
    [Key(8)] public EsDailyWaveCheckpoint? BullWave { get; init; }
    [Key(9)] public EsDailyWaveCheckpoint? BearWave { get; init; }
    [Key(10)] public bool HasPrecedingDownDc { get; init; }
    [Key(11)] public decimal DownDcPathLow { get; init; }
    [Key(12)] public double VariationFromDownLow { get; init; }
    [Key(13)] public decimal? RthFirstPrice { get; init; }
    [Key(14)] public double RthPriceVolume { get; init; }
    [Key(15)] public double RthVolume { get; init; }
    [Key(16)] public EsDailyPriceVolumeState? PressureBars { get; init; }
    [Key(17)] public long UnfinishedSecondNs { get; init; }
    [Key(18)] public double UnfinishedSecondClose { get; init; }
    [Key(19)] public double UnfinishedSecondVolume { get; init; }
    [Key(20)] public EsDailyHistoricalWave[] HistoricalWaves { get; init; } = [];
    [Key(21)] public EsDailyMorningHistoryRow[] MorningRows { get; init; } = [];
    [Key(22)] public EsDailyEntryDecision[] Decisions { get; init; } = [];
    [Key(23)] public Guid? CapacityDecisionId { get; init; }
    [Key(24)] public EsDailyHistoryOperation[] Operations { get; init; } = [];
    [Key(25)] public bool Completed { get; init; }
    [Key(26)] public EsDailyCapacitySettlement[] Settlements { get; init; } = [];
    [Key(27)] public EsDailyNativeSourceCursor? NativeCursor { get; init; }
    [Key(28)] public bool SourceInputsIncomplete { get; init; }
    [Key(29)] public long NativeOperationsPruned { get; init; }
    [Key(30)] public EsDailyArchiveProvenance? ArchiveImport { get; init; }
    [Key(31)] public EsDailyInputRecovery? InputRecovery { get; init; }
    /// <summary>Immutable declared source-calibration identity for an opted-in fact-only journal.</summary>
    [Key(32)] public string? NativeFactCalibrationReceiptSha256 { get; init; }
}

/// <summary>Event-sourced recovery of input qualification; original snapshots and source frames remain immutable.</summary>
[MessagePackObject]
public sealed record EsDailyInputRecovery(
    [property: Key(0)] long Episode, [property: Key(1)] long FirstUnavailableNs,
    [property: Key(2)] long LastUnavailableNs, [property: Key(3)] long QualifiedFromNs,
    [property: Key(4)] long VerifiedAtNs, [property: Key(5)] bool HadRthUnavailable);

[MessagePackObject]
public sealed record ActivateEsDailySessionCommand : ICommand<EsDailySessionEntityId>
{
    public const string Actor = "EsDailyStrategySessionCommand";
    public const string Verb = "ActivateEsDailySession";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21910;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public EsDailySessionActivation Activation { get; init; } = default!;
    [IgnoreMember] public string CommandName => nameof(ActivateEsDailySessionCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record ObserveEsDailyFramesCommand : ICommand<EsDailySessionEntityId>
{
    public const string Actor = ActivateEsDailySessionCommand.Actor;
    public const string Verb = "ObserveEsDailyFrames";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21911;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    [Key(7)] public Guid SourceEpoch { get; init; }
    [Key(8)] public EsDailySourceFrame[] Frames { get; init; } = [];
    [Key(9)] public EsDailyNativeSourceCursor? NativeCursor { get; init; }
    /// <summary>Original capture marker; admission independently proves the exact durable epoch bridge.</summary>
    [Key(10)] public bool VerifiedEpochStart { get; init; }
    /// <summary>Live-only recovery; source admission retains all original identity and indicator-proof checks.</summary>
    [Key(11)] public bool AllowInputRecovery { get; init; }
    /// <summary>Explicit capture-only raw source calculation; never authorizes an entry.</summary>
    [Key(12)] public bool FactsOnly { get; init; }
    /// <summary>Identity of the separately declared immutable detector-calibration input.</summary>
    [Key(13)] public string? FactCalibrationReceiptSha256 { get; init; }
    [IgnoreMember] public string CommandName => nameof(ObserveEsDailyFramesCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record EsDailySessionStateSnapshottedEvent : IEvent<EsDailySessionEntityId>, IRequireDurableProjection
{
    public const string Actor = "EsDailyStrategySession";
    public const string Verb = "StateSnapshotted";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailySessionDefinition Definition { get; init; } = default!;
    [Key(9)] public Guid[] NewDecisionIds { get; init; } = [];
    [IgnoreMember] public bool RequiresDurableProjection => true;
    [IgnoreMember] public DurableProjectionRequirement RequiredProjection => new("EsDailyStrategySessionCommandActor", "EsDailySessionEventProjector", EventProjectorStageType.ApplyProjection);
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailySessionStateSnapshottedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}

