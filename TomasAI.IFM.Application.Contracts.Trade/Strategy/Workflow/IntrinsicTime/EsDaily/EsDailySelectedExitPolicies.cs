using MessagePack;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Explicit opt-in versions. A missing version retains the historical exit behavior.</summary>
public static class EsDailyExitPolicyVersions
{
 public const string MorningBullDual="MorningBull.DualExtension.EntryFrozenAtr.FullExtremeField.v1";
 public const string MorningBullDualEntryThreshold="MorningBull.DualExtension.EntryTradeLockedThreshold.FullExtremeField.v2";
 public const string MorningBullDualEntryThresholdExp050="MorningBull.DualExtension.EntryTradeLockedThreshold.Exponential050.FullExtremeField.v3";
 public static bool IsEntryThresholdDual(string? version)=>version is MorningBullDualEntryThreshold or MorningBullDualEntryThresholdExp050;
 public static bool IsMorningBullDual(string? version)=>version==MorningBullDual||IsEntryThresholdDual(version);
 public const string MorningBear1750="MorningBear.PeakMarkedDrawdown1750.PerContract.v1";
 public const string FillAtrTimeframe="CompletedFiveMinute.Atr14.v1";
 public const string OriginalSourceReceiptAvailability="OriginalNativeSourceReceivedAtUtc.v1";
 public const string PreparedSourceAvailability="PreparedHistorical.SourceAvailability.v1";
 public const string CompletePreparedTrendExtremeCoverage="CompletePreparedHistoricalBullModes1_2_7.v1";
 public const string CompleteTrendExtremeCoverage="CompleteOriginalBullNativeModes1_2_7.v1";
}

/// <summary>Completed-five-minute ATR and full declared round-trip costs available at the actual fill cut.</summary>
[MessagePackObject]
public sealed record EsDailyFrozenFillExitFacts(
 [property:Key(0)] long ActualFillNs,[property:Key(1)] EsDailyIndicatorEvidence Indicators,
 [property:Key(2)] decimal RoundTripCostUsd,[property:Key(3)] string CostModelId,[property:Key(4)] string CostPriceBasis,
 [property:Key(5)] string IndicatorTimeframe);

/// <summary>Entry locked threshold from the committed risk input and exact journal anchor; no ATR publication is asserted.</summary>
[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyFrozenEntryThresholdExitFacts>),14)]
public sealed record EsDailyFrozenEntryThresholdExitFacts(
 [property:Key(0)] long ActualFillNs,[property:Key(1)] Guid FillObservationId,
 [property:Key(2)] Guid DecisionId,[property:Key(3)] double LockedThreshold,[property:Key(4)] decimal RoundedDistance,
 [property:Key(5)] Guid JournalEpoch,[property:Key(6)] long SignalOrdinal,[property:Key(7)] long SignalNs,
 [property:Key(8)] Guid NativeEpoch,[property:Key(9)] long NativeOrdinal,[property:Key(10)] string SnapshotHash,
 [property:Key(11)] decimal RoundTripCostUsd,[property:Key(12)] string CostModelId,[property:Key(13)] string CostPriceBasis)
{
 [Key(14),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyRamEntryThresholdProvenance? RamSource {get;init;}
}
[MessagePackObject]
public sealed record EsDailyRamEntryThresholdProvenance([property:Key(0)] string SourceKind,[property:Key(1)] Guid SourceEpoch,[property:Key(2)] long SignalOrdinal);

/// <summary>An original complete native TrendExtreme field observation, never a raw-price substitute.</summary>
[MessagePackObject]
public sealed record EsDailyTrendExtremeField(
 [property:Key(0)] decimal Price,[property:Key(1)] Guid SourceEpoch,[property:Key(2)] long SourceOrdinal,
 [property:Key(3)] Guid ObservationId,[property:Key(4)] long EventNs,[property:Key(5)] long AvailableNs,
 [property:Key(6)] int NativeMode,[property:Key(7)] int Direction)
{
 [Key(8)] public string? AvailabilityBasis {get;init;}
}

/// <summary>Durable actual-fill facts and the ratcheted selected Morning Bull stop.</summary>
[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyMorningBullDualStop>),8)]
public sealed record EsDailyMorningBullDualStop(
 [property:Key(0)] EsDailyFrozenFillExitFacts? FillFacts,[property:Key(1)] decimal FrozenAtrDistance,
 [property:Key(2)] decimal CostCoveredFloor,[property:Key(3)] bool Activated,
 [property:Key(4)] long? ActivationOrdinal,[property:Key(5)] decimal? ExtremeAnchor,
 [property:Key(6)] decimal? ActiveStop,[property:Key(7)] EsDailyTrendExtremeField? LastExtremeField)
{
 [Key(8),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyFrozenEntryThresholdExitFacts? EntryThresholdFacts {get;init;}
 [Key(9),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public decimal? FrozenEntryThresholdDistance {get;init;}
 [Key(10),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyExponentialTighteningState? ExponentialTightening {get;init;}
}

/// <summary>Version-bound curve and durable first activation anchor; widths are ES price distances.</summary>
[MessagePackObject]
public sealed record EsDailyExponentialTighteningState(
 [property:Key(0)] decimal SeedDistance,[property:Key(1)] decimal MilestoneDistance,
 [property:Key(2)] decimal MinimumWidth,[property:Key(3)] decimal? ActivationAnchor,
 [property:Key(4)] int Stage,[property:Key(5)] decimal CurrentWidth)
{
 [Key(6)] public EsDailyTrendExtremeField? ActivationField {get;init;}
}
