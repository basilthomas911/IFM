using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

/// <summary>Versioned technical representation, never a business-readiness verdict.</summary>
public sealed record EsDailySchema(string Name, int Major = 1, int Minor = 0, string EncodingVersion = "EsDailyCanonical.v1");
public enum EsDailyFieldStatus { Present, NotObserved, NotAvailableAtCapture, NotCaptured, SourceFault }
public enum EsDailyNumericType { Int64, Decimal, Float32, Float64 }
public enum EsDailyStrategyCode { MorningBull, MorningBear, AfternoonBullFade, AfternoonBearExtension }
public enum EsDailyOperator { RegimeDiscovery = 1, MarketCondition = 2, TradeSelection = 3, OrderComposition = 4, RiskManagement = 5 }
public enum EsDailyExecutionStatus { Pending, Running, Evaluated, Failed, TimedOut, NotExecuted, Interrupted }
public enum EsDailyBusinessDecision { Eligible, NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, Selected, Composed, RiskApproved, BlockedByUpstream, NoDecision }
public enum EsDailyRecordingIdentity { Actor, Controller }
public enum EsDailyParticipation { ExcludedKnownNotApplicable, ExcludedKnownDisabled, ExcludedKnownNoCandidate, EligibleCandidate, PotentialContenderUnknown }
public enum EsDailyProfile { SnapshotDecision, StatefulSnapshotSequence, ApplicationLifecycle, FeedIntegration, SnapshotWorkflowResearchComparison }
public sealed record EsDailyFlag(bool Value);
/// <summary>Exact producer representation. DisplayText is diagnostic, never an economic input.</summary>
public sealed record EsDailyNumber(EsDailyNumericType NumericType, string Unit, string ProducerVersion,
    string? ExactText = null, string? BitsHex = null, string? DisplayText = null);
/// <summary>No readiness/eligibility checks occur during capture. Missing evidence is explicit.</summary>
public sealed record EsDailyField<T> where T : class
{
    public EsDailyFieldStatus Status { get; init; } = EsDailyFieldStatus.NotCaptured;
    public T? Value { get; init; }
    public EsDailySourceReceipt? SourceReceipt { get; init; }
    public string? Reason { get; init; }
    public EsDailySourceReceipt? KnownThroughWatermark { get; init; }
    public string? RawDiagnostic { get; init; }
    public static EsDailyField<T> Missing(string? reason = null) => new() { Reason = reason };
    public static EsDailyField<T> Present(T value, EsDailySourceReceipt? receipt = null) => new() { Status = EsDailyFieldStatus.Present, Value = value, SourceReceipt = receipt };
}
public sealed record EsDailyIdentity(EsDailySchema Schema, string Namespace, string EvaluationScopeId,
    Guid OriginalTriggerId, string EvaluationId, string SnapshotId, string GroupId,
    EsDailyStrategyCode StrategyCode, string Horizon, string BuilderVersion);
public sealed record EsDailyPolicyScalar(string Name, EsDailyField<EsDailyNumber> Value);
public sealed record EsDailyPolicyScalars { public ImmutableArray<EsDailyPolicyScalar> Items { get; init; } = []; }
public sealed record EsDailyWindowRoster { public ImmutableArray<EsDailyWindow> Items { get; init; } = []; }
public sealed record EsDailySessionRoster { public ImmutableArray<EsDailySessionSummary> Items { get; init; } = []; }
public sealed record EsDailyEconomicEventRoster { public ImmutableArray<EsDailyEconomicEvent> Items { get; init; } = []; }
public sealed record EsDailyManifestReference(string Kind, string Id, string ContentSha256, string? Locator = null);
public sealed record EsDailyManifestReferences { public ImmutableArray<EsDailyManifestReference> Items { get; init; } = []; }
public sealed record EsDailyResultReference(string DecisionId, string ContentSha256, EsDailyOperator Operator);
public sealed record EsDailyResultReferences { public ImmutableArray<EsDailyResultReference> Items { get; init; } = []; }

public sealed record EsDailyObservationCut
{
    public EsDailyField<EsDailyNumber> SignalCreatedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> ExchangeEventNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> OriginalCreatedOnNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> GeneratedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> ReceivedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> CapturedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> KnowledgeCutNs { get; init; } = new();
    public EsDailyField<string> SourceEpoch { get; init; } = new();
    public EsDailyField<EsDailyNumber> SourceOrdinal { get; init; } = new();
    public EsDailyField<EsDailyNumber> ProviderSequence { get; init; } = new();
    public EsDailyField<EsDailyNumber> SessionRevision { get; init; } = new();
    public EsDailyField<string> ClockDomain { get; init; } = new();
}

public sealed record EsDailySourceReceipt
{
    public EsDailyField<string> SourceId { get; init; } = new();
    public EsDailyField<string> SourceVersion { get; init; } = new();
    public EsDailyField<string> EventId { get; init; } = new();
    public EsDailyField<string> StreamId { get; init; } = new();
    public EsDailyField<EsDailyNumber> StreamRevision { get; init; } = new();
    public EsDailyField<EsDailyNumber> LogId { get; init; } = new();
    public EsDailyField<string> SourceEpoch { get; init; } = new();
    public EsDailyField<EsDailyNumber> SourceOrdinal { get; init; } = new();
    public EsDailyField<EsDailyNumber> EventNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> ObservedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> CalculatedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> AvailableNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> KnownThroughNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> KnownThroughOrdinal { get; init; } = new();
    public EsDailyField<string> ClockDomain { get; init; } = new();
    public EsDailyField<string> PayloadSha256 { get; init; } = new();
    public EsDailyField<string> LineageSha256 { get; init; } = new();
    public EsDailyField<string> ManifestId { get; init; } = new();
}

public sealed record EsDailyInstrumentSession
{
    public EsDailyField<string> Contract { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> RolloverReceipt { get; init; } = new();
    public EsDailyField<EsDailyNumber> RolloverEffectiveNs { get; init; } = new();
    public EsDailyField<string> ValueDate { get; init; } = new();
    public EsDailyField<string> CalendarId { get; init; } = new();
    public EsDailyField<string> CalendarVersion { get; init; } = new();
    public EsDailyField<string> ExchangeTimezone { get; init; } = new();
    public EsDailyField<EsDailyNumber> RthStartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> RthEndNs { get; init; } = new();
    public EsDailyField<EsDailyFlag> IsTradingSession { get; init; } = new();
    public EsDailyField<EsDailyFlag> IsHoliday { get; init; } = new();
    public EsDailyField<EsDailyFlag> IsShortened { get; init; } = new();
    public EsDailyField<EsDailyWindowRoster> Windows { get; init; } = new();
    public EsDailyField<EsDailyNumber> FlattenNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> TickSize { get; init; } = new();
    public EsDailyField<EsDailyNumber> Multiplier { get; init; } = new();
    public EsDailyField<string> Currency { get; init; } = new();
}

public sealed record EsDailyWindow
{
    public EsDailyField<string> WindowId { get; init; } = new();
    public EsDailyField<EsDailyNumber> StartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EndNs { get; init; } = new();
}

public sealed record EsDailyTrigger
{
    public EsDailyField<string> PublicationId { get; init; } = new();
    public EsDailyField<string> PublicationKind { get; init; } = new();
    public EsDailyField<string> CorrelationId { get; init; } = new();
    public EsDailyField<string> CausationId { get; init; } = new();
    public EsDailyField<EsDailyNumber> Price { get; init; } = new();
    public EsDailyField<EsDailyNumber> Size { get; init; } = new();
    public EsDailyField<string> Mode { get; init; } = new();
    public EsDailyField<string> Trend { get; init; } = new();
    public EsDailyField<string> SourceId { get; init; } = new();
    public EsDailyField<string> DatasetId { get; init; } = new();
    public EsDailyField<string> PublisherId { get; init; } = new();
    public EsDailyField<string> PayloadSha256 { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CheckpointReceipt { get; init; } = new();
}

public sealed record EsDailyEventFact
{
    public EsDailyField<string> ObservationId { get; init; } = new();
    public EsDailyField<EsDailyNumber> SourceOrdinal { get; init; } = new();
    public EsDailyField<EsDailyNumber> EventNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> Price { get; init; } = new();
}

public sealed record EsDailyWaveFacts
{
    public EsDailyField<string> ClockId { get; init; } = new();
    public EsDailyField<string> DetectorPolicyId { get; init; } = new();
    public EsDailyField<string> CheckpointId { get; init; } = new();
    public EsDailyField<string> WaveId { get; init; } = new();
    public EsDailyField<string> Direction { get; init; } = new();
    public EsDailyField<EsDailyEventFact> Dc { get; init; } = new();
    public EsDailyField<EsDailyNumber> LockedThreshold { get; init; } = new();
    public EsDailyField<EsDailyFlag> DcInRth { get; init; } = new();
    public EsDailyField<EsDailyEventFact> Replacement { get; init; } = new();
    public EsDailyField<EsDailyEventFact> First15Crossing { get; init; } = new();
    public EsDailyField<EsDailyEventFact> First25Crossing { get; init; } = new();
    public EsDailyField<EsDailyEventFact> FirstHalfCrossing { get; init; } = new();
    public EsDailyField<EsDailyEventFact> FirstExtension { get; init; } = new();
    public EsDailyField<EsDailyEventFact> FirstStrictAboveFullThreshold { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> KnownThrough { get; init; } = new();
}

public sealed record EsDailyIndicatorFacts
{
    public EsDailyField<EsDailyNumber> Ema20 { get; init; } = new();
    public EsDailyField<EsDailyNumber> Ema50 { get; init; } = new();
    public EsDailyField<EsDailyNumber> Ema200 { get; init; } = new();
    public EsDailyField<EsDailyNumber> Atr14 { get; init; } = new();
    public EsDailyField<string> CohortId { get; init; } = new();
    public EsDailyField<EsDailyNumber> IntervalNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> BarEndNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> PublishedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> ObservedNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> AvailableNs { get; init; } = new();
    public EsDailyField<EsDailyFlag> Warm { get; init; } = new();
    public EsDailyField<EsDailyFlag> Valid { get; init; } = new();
    public EsDailyField<string> CompletionPolicyId { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> EmaReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> AtrReceipt { get; init; } = new();
}

public sealed record EsDailyMorningBullFeatures
{
    public EsDailyField<EsDailyEventFact> PrecedingDownDc { get; init; } = new();
    public EsDailyField<EsDailyNumber> AtrRatio { get; init; } = new();
    public EsDailyField<EsDailyNumber> ReversalEfficiency { get; init; } = new();
    public EsDailyField<EsDailyNumber> VwapDistanceT { get; init; } = new();
    public EsDailyField<EsDailyNumber> RthReturnT { get; init; } = new();
    public EsDailyField<EsDailyNumber> First15DownsideT { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Derivation { get; init; } = new();
}

public sealed record EsDailyGuardManifest
{
    public EsDailyField<string> ForecastMonth { get; init; } = new();
    public EsDailyField<string> HistoryStartDate { get; init; } = new();
    public EsDailyField<string> HistoryEndDateExclusive { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> ExpectedSessions { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> EligibleSessions { get; init; } = new();
    public EsDailyField<EsDailyNumber> AtrQ40 { get; init; } = new();
    public EsDailyField<EsDailyNumber> EfficiencyQ40 { get; init; } = new();
    public EsDailyField<EsDailyNumber> VwapQ80 { get; init; } = new();
    public EsDailyField<EsDailyNumber> RthReturnQ80 { get; init; } = new();
    public EsDailyField<EsDailyNumber> DownsideQ60 { get; init; } = new();
    public EsDailyField<EsDailyNumber> AtrSamples { get; init; } = new();
    public EsDailyField<EsDailyNumber> EfficiencySamples { get; init; } = new();
    public EsDailyField<EsDailyNumber> VwapSamples { get; init; } = new();
    public EsDailyField<EsDailyNumber> RthReturnSamples { get; init; } = new();
    public EsDailyField<EsDailyNumber> DownsideSamples { get; init; } = new();
    public EsDailyField<EsDailyNumber> SourceMaximumNs { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CalculationReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> PublicationReceipt { get; init; } = new();
    public EsDailyField<EsDailyPreparationManifest> Manifest { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectivityStartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectivityEndNs { get; init; } = new();
}

public sealed record EsDailySessionSummary
{
    public EsDailyField<string> ValueDate { get; init; } = new();
    public EsDailyField<string> SessionId { get; init; } = new();
    public EsDailyField<EsDailyFlag> Eligible { get; init; } = new();
    public EsDailyField<EsDailyFlag> Complete { get; init; } = new();
    public EsDailyField<EsDailyNumber> ResolvedWaves { get; init; } = new();
    public EsDailyField<EsDailyNumber> FailedWaves { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyH2Manifest
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyField<EsDailyFlag>? Qualified { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyField<EsDailyNumber>? PriorSessions { get; init; }
    public EsDailyField<string> ClockId { get; init; } = new();
    public EsDailyField<string> Direction { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> ExpectedSessions { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> EligibleSessions { get; init; } = new();
    public EsDailyField<EsDailyNumber> ResolvedWaves { get; init; } = new();
    public EsDailyField<EsDailyNumber> FailedWaves { get; init; } = new();
    public EsDailyField<EsDailyNumber> FailureSeverity { get; init; } = new();
    public EsDailyField<EsDailyNumber> MaximumSourceNs { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CompletionReceipt { get; init; } = new();
    public EsDailyField<EsDailyPreparationManifest> Manifest { get; init; } = new();
}

public sealed record EsDailyPressureFacts
{
    public EsDailyField<EsDailyNumber> RecentStartExclusiveNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> RecentEndInclusiveNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> BaselineStartExclusiveNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> BaselineEndInclusiveNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> RecentVolume { get; init; } = new();
    public EsDailyField<EsDailyNumber> BaselineVolume { get; init; } = new();
    public EsDailyField<EsDailyNumber> BaselineUsableSeconds { get; init; } = new();
    public EsDailyField<EsDailyNumber> Activity { get; init; } = new();
    public EsDailyField<EsDailyNumber> Efficiency { get; init; } = new();
    public EsDailyField<EsDailyNumber> GapThresholdSeconds { get; init; } = new();
    public EsDailyField<EsDailyNumber> GapVolume { get; init; } = new();
    public EsDailyField<EsDailyNumber> GapVolumeShare { get; init; } = new();
    public EsDailyField<string> Qualification { get; init; } = new();
    public EsDailyField<string> FallbackReason { get; init; } = new();
    public EsDailyField<EsDailyNumber> MaximumSourceNs { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyMarketFacts
{
    public EsDailyField<EsDailyNumber> Bid { get; init; } = new();
    public EsDailyField<EsDailyNumber> Ask { get; init; } = new();
    public EsDailyField<EsDailyNumber> BidSize { get; init; } = new();
    public EsDailyField<EsDailyNumber> AskSize { get; init; } = new();
    public EsDailyField<EsDailyNumber> Spread { get; init; } = new();
    public EsDailyField<EsDailyNumber> LastTrade { get; init; } = new();
    public EsDailyField<EsDailyNumber> LastTradeSize { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> QuoteReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> TradeReceipt { get; init; } = new();
    public EsDailyField<string> FeedGeneration { get; init; } = new();
    public EsDailyField<EsDailyFlag> FeedContinuous { get; init; } = new();
    public EsDailyField<EsDailyFlag> FeedHealthy { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> FeedReceipt { get; init; } = new();
    public EsDailyField<EsDailyIndicatorFacts> CurrentIndicators { get; init; } = new();
    public EsDailyField<EsDailyEconomicEventRoster> EconomicEvents { get; init; } = new();
    public EsDailyField<EsDailyNumber> EventCoverageStartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EventCoverageEndNs { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> EventCoverageReceipt { get; init; } = new();
}

public sealed record EsDailyEconomicEvent
{
    public EsDailyField<string> EventId { get; init; } = new();
    public EsDailyField<EsDailyNumber> StartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EndNs { get; init; } = new();
    public EsDailyField<string> Kind { get; init; } = new();
    public EsDailyField<string> Severity { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyResolvedConfiguration
{
    public EsDailyField<string> BundleId { get; init; } = new();
    public EsDailyField<string> PolicyId { get; init; } = new();
    public EsDailyField<string> PolicyVersion { get; init; } = new();
    public EsDailyField<string> ContentSha256 { get; init; } = new();
    public EsDailyField<EsDailyFlag> Enabled { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectiveStartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectiveEndNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> SignalMaximumAge { get; init; } = new();
    public EsDailyField<EsDailyNumber> QuoteMaximumAge { get; init; } = new();
    public EsDailyField<EsDailyNumber> LastTradeMaximumAge { get; init; } = new();
    public EsDailyField<EsDailyNumber> FeedStatusMaximumAge { get; init; } = new();
    public EsDailyField<EsDailyNumber> FutureClockSkew { get; init; } = new();
    public EsDailyField<string> CompletedCohortPolicy { get; init; } = new();
    public EsDailyField<string> CalendarCoveragePolicy { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> CoverageLimits { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> CostSettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> RiskSettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> FundingSettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> QuantitySettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> ConstructionSettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> PricingSettings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> RoundingSettings { get; init; } = new();
    public EsDailyField<string> GuardApplicability { get; init; } = new();
    public EsDailyField<string> PressureApplicability { get; init; } = new();
    public EsDailyField<string> ConstructionPolicy { get; init; } = new();
    public EsDailyField<string> PricingPolicy { get; init; } = new();
    public EsDailyField<string> RoundingPolicy { get; init; } = new();
    public EsDailyField<string> CostPolicy { get; init; } = new();
    public EsDailyField<string> RiskPolicy { get; init; } = new();
    public EsDailyField<string> FundingPolicy { get; init; } = new();
    public EsDailyField<string> QuantityPolicy { get; init; } = new();
    public EsDailyField<EsDailyNumber> MinimumMarginPerContract { get; init; } = new();
    public EsDailyField<EsDailyNumber> RequiredCapitalPerContract { get; init; } = new();
    public EsDailyField<EsDailyNumber> MaximumQuantity { get; init; } = new();
    public EsDailyField<EsDailyNumber> RiskLimit { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> PublicationReceipt { get; init; } = new();
}

public sealed record EsDailyCatalogAssignment
{
    public EsDailyField<string> StrategyId { get; init; } = new();
    public EsDailyField<string> DeploymentId { get; init; } = new();
    public EsDailyField<string> VariantId { get; init; } = new();
    public EsDailyField<string> ProductId { get; init; } = new();
    public EsDailyField<string> CapabilityVersion { get; init; } = new();
    public EsDailyField<string> CapabilitySha256 { get; init; } = new();
    public EsDailyField<string> AssignmentScope { get; init; } = new();
    public EsDailyField<EsDailyNumber> AssignmentRevision { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectiveStartNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> EffectiveEndNs { get; init; } = new();
    public EsDailyField<string> PermittedWaveRegime { get; init; } = new();
    public EsDailyField<string> PermittedOrderBias { get; init; } = new();
    public EsDailyField<EsDailyFlag> EsPermitted { get; init; } = new();
    public EsDailyField<EsDailyFlag> FuturesPermitted { get; init; } = new();
    public EsDailyField<EsDailyNumber> MaximumQuantity { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyPreparationManifest
{
    public EsDailyField<string> PreparationId { get; init; } = new();
    public EsDailyField<string> Kind { get; init; } = new();
    public EsDailyField<string> State { get; init; } = new();
    public EsDailyField<string> TargetMonth { get; init; } = new();
    public EsDailyField<string> TargetSession { get; init; } = new();
    public EsDailyField<string> AlgorithmId { get; init; } = new();
    public EsDailyField<string> AlgorithmVersion { get; init; } = new();
    public EsDailyField<string> QuantileConvention { get; init; } = new();
    public EsDailyField<string> SchemaVersion { get; init; } = new();
    public EsDailyField<string> ContentSha256 { get; init; } = new();
    public EsDailyField<string> LineageSha256 { get; init; } = new();
    public EsDailyField<EsDailyNumber> SourceCutoffNs { get; init; } = new();
    public EsDailyField<EsDailyNumber> MaximumSourceNs { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> ExpectedSessions { get; init; } = new();
    public EsDailyField<EsDailySessionRoster> EligibleSessions { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> SampleCounts { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CalculationReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> PublicationReceipt { get; init; } = new();
    public EsDailyField<EsDailyNumber> AvailableNs { get; init; } = new();
}

public sealed record EsDailyFinancialObservation
{
    public EsDailyField<string> AccountId { get; init; } = new();
    public EsDailyField<string> OwnerId { get; init; } = new();
    public EsDailyField<EsDailyNumber> OwnerRevision { get; init; } = new();
    public EsDailyField<EsDailyNumber> Cash { get; init; } = new();
    public EsDailyField<EsDailyNumber> AvailableCapital { get; init; } = new();
    public EsDailyField<EsDailyNumber> Exposure { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> Positions { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> PendingOpenings { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> Limits { get; init; } = new();
    public EsDailyField<EsDailyPolicyScalars> Usage { get; init; } = new();
    public EsDailyField<string> AssignmentState { get; init; } = new();
    public EsDailyField<string> GrantId { get; init; } = new();
    public EsDailyField<EsDailyNumber> GrantRevision { get; init; } = new();
    public EsDailyField<EsDailyNumber> ObservedNs { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyPriorContext
{
    public EsDailyField<string> OpportunityKey { get; init; } = new();
    public EsDailyField<EsDailyFlag> KnownConsumed { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> ConsumptionReceipt { get; init; } = new();
    public EsDailyField<EsDailyResultReferences> Predecessors { get; init; } = new();
    public EsDailyField<string> GroupContextSha256 { get; init; } = new();
}

public sealed record EsDailyProvenance
{
    public EsDailyField<string> Classification { get; init; } = new();
    public EsDailyField<string> SourceModelId { get; init; } = new();
    public EsDailyField<string> SourceModelVersion { get; init; } = new();
    public EsDailyField<string> DerivationId { get; init; } = new();
    public EsDailyField<EsDailyManifestReferences> SourceSegments { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> Receipt { get; init; } = new();
}

public sealed record EsDailyProtectionPolicy
{
    public EsDailyField<string> InstructionId { get; init; } = new();
    public EsDailyField<string> TrailRule { get; init; } = new();
    public EsDailyField<EsDailyNumber> TrailDistance { get; init; } = new();
    public EsDailyField<string> TrailRoundingRule { get; init; } = new();
    public EsDailyField<string> NormalExitRule { get; init; } = new();
    public EsDailyField<EsDailyNumber> SignalProtectionReference { get; init; } = new();
    public EsDailyField<string> TargetRule { get; init; } = new();
    public EsDailyField<EsDailyNumber> LogicalTarget { get; init; } = new();
    public EsDailyField<EsDailyNumber> ExecutableTargetTicks { get; init; } = new();
    public EsDailyField<EsDailyNumber> ExecutableTargetPrice { get; init; } = new();
    public EsDailyField<EsDailyNumber> DrawdownAmount { get; init; } = new();
    public EsDailyField<string> OpeningCostTreatment { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CapabilityReceipt { get; init; } = new();
}

public sealed record EsDailyMorningBullPayload
{
    public EsDailyField<EsDailyWaveFacts> Wave { get; init; } = new();
    public EsDailyField<EsDailyMorningBullFeatures> Features { get; init; } = new();
    public EsDailyField<EsDailyGuardManifest> Guard { get; init; } = new();
    public EsDailyField<EsDailyPressureFacts> Pressure { get; init; } = new();
    public EsDailyField<EsDailyH2Manifest> History { get; init; } = new();
    public EsDailyField<EsDailyProtectionPolicy> Protection { get; init; } = new();
}

public sealed record EsDailyMorningBearPayload
{
    public EsDailyField<EsDailyWaveFacts> Wave { get; init; } = new();
    public EsDailyField<EsDailyIndicatorFacts> SignalIndicators { get; init; } = new();
    public EsDailyField<EsDailyProtectionPolicy> Protection { get; init; } = new();
}

public sealed record EsDailyAfternoonBullFadePayload
{
    public EsDailyField<EsDailyWaveFacts> Wave { get; init; } = new();
    public EsDailyField<EsDailyPressureFacts> Pressure { get; init; } = new();
    public EsDailyField<EsDailyH2Manifest> History { get; init; } = new();
    public EsDailyField<EsDailyProtectionPolicy> Protection { get; init; } = new();
}

public sealed record EsDailyAfternoonBearExtensionPayload
{
    public EsDailyField<EsDailyWaveFacts> Wave { get; init; } = new();
    public EsDailyField<EsDailyPressureFacts> Pressure { get; init; } = new();
    public EsDailyField<EsDailyH2Manifest> History { get; init; } = new();
    public EsDailyField<EsDailyWindow> OriginalEventWindow { get; init; } = new();
    public EsDailyField<EsDailyProtectionPolicy> Protection { get; init; } = new();
}

public sealed record EsDailyFillBoundMonitoringContext
{
    public EsDailyField<string> OpeningSnapshotId { get; init; } = new();
    public EsDailyField<string> OpeningInstructionId { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> ActualOrderReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> ActualFillReceipt { get; init; } = new();
    public EsDailyField<EsDailyNumber> ActualFillPrice { get; init; } = new();
    public EsDailyField<EsDailyNumber> ActualFillQuantity { get; init; } = new();
    public EsDailyField<EsDailyNumber> ActualOpeningFees { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> PositionReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> ProtectionReceipt { get; init; } = new();
    public EsDailyField<EsDailyEventFact> LaterObservation { get; init; } = new();
    public EsDailyField<EsDailyEventFact> NativeExtension { get; init; } = new();
    public EsDailyField<EsDailyMarketFacts> Quote { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> FlattenReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> ClosingReceipt { get; init; } = new();
    public EsDailyField<EsDailySourceReceipt> CashJournalReceipt { get; init; } = new();
}

