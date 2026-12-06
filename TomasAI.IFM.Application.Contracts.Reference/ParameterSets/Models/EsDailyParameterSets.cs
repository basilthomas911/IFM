using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

/// <summary>Closed scope for the first daily ES strategy deployment; no other product is implied.</summary>
[MessagePackObject]
public sealed record EsDailyScope
{
    [Key(0)] public string Root { get; init; } = "ES";
    [Key(1)] public TimeFrameType Horizon { get; init; } = TimeFrameType.Daily;
    [Key(2)] public string Family { get; init; } = "Future";
    [Key(3)] public string Currency { get; init; } = "USD";
    [Key(4)] public decimal TickSize { get; init; } = .25m;
    [Key(5)] public decimal Multiplier { get; init; } = 50m;
}

public enum EsDailyStrategyKind { MorningBull, AfternoonBullFade, AfternoonBearExtension }

public static class EsDailyPolicyIds
{
    public const string Detector = "ES.ITI.OriginalAsymmetric.v1";
    public const string Morning = "ES.Daily.MorningBull.GuardedEntry.v1";
    public const string BullFade = "ES.Daily.AfternoonBull.ExtensionFade.v1";
    public const string BearExtension = "ES.Daily.AfternoonBear.ExtensionShort.v1";
    public const string Guard = "Q40_S80_E15_GDownsideT60";
    public const string Filter = "H2_FailureConditionedPressure";
    public static string ExecutionCode(EsDailyStrategyKind kind) => "ESDaily" + kind + "Future";
    public static TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey ExecutionDeployment(EsDailyStrategyKind kind)
        => new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment,
            TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogExamples.StableId("ES.Daily.ThreeStrategies.v1/" + ExecutionCode(kind) + "/deployment"), 1);
    public static string For(EsDailyStrategyKind kind) => kind switch
    {
        EsDailyStrategyKind.MorningBull => Morning,
        EsDailyStrategyKind.AfternoonBullFade => BullFade,
        EsDailyStrategyKind.AfternoonBearExtension => BearExtension,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

[MessagePackObject]
public sealed record EsDailyWindow([property: Key(0)] int StartMinute, [property: Key(1)] int EndMinute);

/// <summary>Immutable typed EsDailyPortfolio parameters, published through the reference actor catalog.</summary>
[MessagePackObject]
public sealed record EsDailyPortfolioParameterSet
{
    [Key(0)] public Guid ParameterSetId { get; init; } = Guid.Empty;
    [Key(1)] public int Version { get; init; } = 0;
    [Key(2)] public int SchemaVersion { get; init; } = 1;
    [Key(3)] public EsDailyScope Scope { get; init; } = new();
    [Key(4)] public bool Enabled { get; init; } = false;
    [Key(5)] public string AccountAlias { get; init; } = "";
    [Key(6)] public int FundId { get; init; } = 0;
    [Key(7)] public int PortfolioId { get; init; } = 0;
    [Key(8)] public int MaximumContracts { get; init; } = 1;
    [Key(9)] public BrokerEnvironment Environment { get; init; } = BrokerEnvironment.Emulator;
    [Key(10)] public ParameterVersionRef[] Strategies { get; init; } = [];
    [Key(11)] public ParameterVersionRef? Filter { get; init; } = null;
    [Key(12)] public ParameterVersionRef? Guard { get; init; } = null;
    [Key(13)] public string DetectorPolicy { get; init; } = EsDailyPolicyIds.Detector;
}

/// <summary>Immutable typed EsDailyStrategy parameters, published through the reference actor catalog.</summary>
[MessagePackObject]
public sealed record EsDailyStrategyParameterSet
{
    [Key(0)] public Guid ParameterSetId { get; init; } = Guid.Empty;
    [Key(1)] public int Version { get; init; } = 0;
    [Key(2)] public int SchemaVersion { get; init; } = 1;
    [Key(3)] public EsDailyScope Scope { get; init; } = new();
    [Key(4)] public EsDailyStrategyKind Kind { get; init; } = EsDailyStrategyKind.MorningBull;
    [Key(5)] public string DetectorPolicy { get; init; } = EsDailyPolicyIds.Detector;
    [Key(6)] public decimal BullishAtrFloor { get; init; } = 10m;
    [Key(7)] public decimal BearishThreshold { get; init; } = 15m;
    [Key(8)] public decimal EarlyEntryFraction { get; init; } = .15m;
    [Key(9)] public decimal EntryFraction { get; init; } = .25m;
    [Key(10)] public decimal TrailFraction { get; init; } = 1m;
    [Key(11)] public decimal TargetFraction { get; init; } = .5m;
    [Key(12)] public EsDailyWindow[] EntryWindows { get; init; } = [new(570,660)];
    [Key(13)] public int FlattenMinute { get; init; } = 955;
    [Key(14)] public int ShortenedFlattenMinute { get; init; } = 765;
    /// <summary>Required when activating trading; absent in unconfigured draft/default previews.</summary>
    [Key(15)] public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyWorkflowPolicyReference? Workflow { get; init; }
}

/// <summary>Immutable typed EsDailyFailureFilter parameters, published through the reference actor catalog.</summary>
[MessagePackObject]
public sealed record EsDailyFailureFilterParameterSet
{
    [Key(0)] public Guid ParameterSetId { get; init; } = Guid.Empty;
    [Key(1)] public int Version { get; init; } = 0;
    [Key(2)] public int SchemaVersion { get; init; } = 1;
    [Key(3)] public EsDailyScope Scope { get; init; } = new();
    [Key(4)] public string Policy { get; init; } = EsDailyPolicyIds.Filter;
    [Key(5)] public int PriorSessions { get; init; } = 5;
    [Key(6)] public double FailureCutoff { get; init; } = .5;
    [Key(7)] public double ActivityCutoff { get; init; } = 1;
    [Key(8)] public double ContinuationEfficiencyCutoff { get; init; } = .10;
    [Key(9)] public double FadeEfficiencyCutoff { get; init; } = .50;
    [Key(10)] public int WindowSeconds { get; init; } = 30;
    [Key(11)] public int BaselineSeconds { get; init; } = 1800;
    [Key(12)] public int MinimumCoverageSeconds { get; init; } = 900;
    [Key(13)] public int GapSeconds { get; init; } = 60;
    [Key(14)] public double MaximumGapVolumeShare { get; init; } = .05;
    [Key(15)] public bool InsufficientHistoryKeepsBaseline { get; init; } = true;
}

/// <summary>Immutable typed EsDailyMorningGuard parameters, published through the reference actor catalog.</summary>
[MessagePackObject]
public sealed record EsDailyMorningGuardParameterSet
{
    [Key(0)] public Guid ParameterSetId { get; init; } = Guid.Empty;
    [Key(1)] public int Version { get; init; } = 0;
    [Key(2)] public int SchemaVersion { get; init; } = 1;
    [Key(3)] public EsDailyScope Scope { get; init; } = new();
    [Key(4)] public string Policy { get; init; } = EsDailyPolicyIds.Guard;
    [Key(5)] public DateOnly ForecastMonth { get; init; } = default;
    [Key(6)] public DateOnly HistoryStart { get; init; } = default;
    [Key(7)] public DateOnly HistoryEndExclusive { get; init; } = default;
    [Key(8)] public string HistoryFenceHash { get; init; } = "";
    [Key(9)] public Guid CalculationEventId { get; init; } = Guid.Empty;
    [Key(10)] public string SourceLineage { get; init; } = "RawWithInitialBarCalibration.v1";
    [Key(11)] public int HistoryWaves { get; init; } = 0;
    [Key(12)] public int Signal15Samples { get; init; } = 0;
    [Key(13)] public long MaximumEvidenceNs { get; init; } = 0;
    [Key(14)] public double AtrQ40 { get; init; } = 0;
    [Key(15)] public double EfficiencyQ40 { get; init; } = 0;
    [Key(16)] public double VwapQ80 { get; init; } = 0;
    [Key(17)] public double RthReturnQ80 { get; init; } = 0;
    [Key(18)] public double DownsideQ60 { get; init; } = 0;
}
