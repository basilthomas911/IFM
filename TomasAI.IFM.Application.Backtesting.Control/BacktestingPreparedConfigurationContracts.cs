using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;

// Input-only values: no run/evaluation identity, positions, broker authority or mutable detector state.
public sealed record BacktestingPreparedLimits(long MaximumPreparedBytes=67108864,int MaximumReplayRows=4096,long MaximumResultBytes=16777216)
{
 // Explicit preparation ceiling; existing saved profiles retain their original smaller limits.
 // This is independent of incremental strategy/replay memory and retained-result budgets.
 public const int MaximumSupportedPreparedBytes=134217728;
 public const int MaximumDisplaySeedBars=4096;
}
public sealed record BacktestingPreparedWindow(string TimeZone,TimeOnly StartInclusive,TimeOnly EndExclusive);
public sealed record BacktestingPreparedStrategySettings(string Strategy,bool Enabled,BacktestingPreparedWindow Window,ImmutableArray<BacktestingPreparedParameter> Parameters);
public sealed record BacktestingPreparedParameter(string Name,EsDailyNumber Value,string Consumer,bool Editable=false,string PreparationImpact="ReadOnly");
public sealed record BacktestingPreparedRangeDefinition(Guid ProfileId,long Revision,string Name,DateOnly StartDate,DateOnly EndDateInclusive,string SourceId,int PayloadContractVersion,ImmutableArray<BacktestingPreparedStrategySettings> Strategies,BacktestingPreparedLimits Limits);
public sealed record BacktestingPreparedSessionReference(DateOnly SessionDate,string PayloadSha256,ImmutableArray<string> CoveredStrategies);
public sealed record BacktestingPreparedSavedConfiguration(BacktestingPreparedRangeDefinition Definition,ImmutableArray<BacktestingPreparedSessionReference> Sessions,DateOnly SelectedSessionDate,ImmutableArray<string> SelectedStrategies);
public enum BacktestingPreparedSourceClassification { SyntheticControlled,IndependentHistoricalDerivation,RecordedSource }
public sealed record BacktestingPreparedProvenance(string SourceId,string SourceSha256,string ProducerVersion,bool AvailabilityModeled,string AvailabilityModel);
public sealed record BacktestingPreparedCalendar(string TimeZone,long SessionOpenNs,long SessionCloseNs,bool IsShortSession,EsDailyField<string>? CalendarId=null,EsDailyField<string>? CalendarVersion=null,EsDailyField<EsDailyNumber>? FlattenNs=null,EsDailyField<EsDailyFlag>? IsTradingSession=null,EsDailyField<EsDailyFlag>? IsHoliday=null);
public sealed record BacktestingPreparedInstrument(string Root,string Contract,long InstrumentId,EsDailyNumber TickSize,EsDailyNumber PointValue,EsDailyField<string>? Currency=null);
public sealed record BacktestingPreparedValue(EsDailyFieldStatus Status,EsDailyNumber? Value,string? Reason,long? AvailableNs,BacktestingPreparedProvenance Provenance);
public sealed record BacktestingPreparedHistory(DateOnly SessionDate,BacktestingPreparedValue Atr,BacktestingPreparedValue Efficiency,BacktestingPreparedValue VwapDistance,BacktestingPreparedValue RthReturn,BacktestingPreparedValue First15Downside,BacktestingPreparedValue PressureActivity,BacktestingPreparedValue PressureEfficiency);
public sealed record BacktestingPreparedIndicatorPublication(long BarEndNs,long EventNs,long ReceiveNs,long AvailableNs,long OriginalSequence,BacktestingPreparedValue Atr14,BacktestingPreparedValue Ema20,BacktestingPreparedValue Ema50,BacktestingPreparedValue Ema200);
public sealed record BacktestingPreparedParameterValue(string Strategy,string Name,BacktestingPreparedValue Value,string Consumer);
public sealed record BacktestingPreparedStrategyBinding(string Strategy,long WindowStartNs,long WindowEndNs,ImmutableArray<BacktestingPreparedParameterValue> ResolvedParameters,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]long? PreparedWindowStartNs=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]long? PreparedWindowEndNs=null);
public enum BacktestingPreparedReplayKind { Trade,Book }
public sealed record BacktestingPreparedBookLevel(EsDailyNumber Price,long Quantity);
// Ordinal is the saved subset coordinate; OriginalSequence is the original archive row, not provider sequence.
public sealed record BacktestingPreparedReplayRecord(long Ordinal,long OriginalSequence,long EventNs,long ReceiveNs,long AvailableNs,long InstrumentId,BacktestingPreparedReplayKind Kind,EsDailyNumber? TradePrice,long? TradeQuantity,ImmutableArray<BacktestingPreparedBookLevel> Bids,ImmutableArray<BacktestingPreparedBookLevel> Asks,BacktestingPreparedProvenance Provenance,long? ProviderSequence=null,string? OriginalRowSha256=null,ushort PublisherId=0)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedQuotePublication? QuoteObservation{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public bool QuoteChannelBound{get;init;}
}
public sealed record BacktestingPreparedInitialSeed(string Kind,long AvailableNs,ImmutableArray<BacktestingPreparedIndicatorPublication> CompletedIndicators,string DetectorInitialization="FreshFromResidentSourcePrefix",long PrefixLastOrdinal=0,long? FirstBusinessAvailableNs=null,EsDailyField<EsDailyIndicatorFacts>? DcIndicators=null);
public sealed record BacktestingPreparedFaultInput(string Point,string Mode,int? Occurrence,string ExpectedOutcome);
public sealed record BacktestingPreparedPolicyDeclarations(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyProtectionConstructionRecipe? ProtectionConstruction,EsDailyCanonicalValue? MarketCalculation,EsDailyCanonicalValue? CohortPolicy,EsDailyCanonicalValue? RiskPolicy,EsDailyCanonicalValue? FundingRecipe);
public sealed record BacktestingPreparedFeedPublication(long RawOrdinal,long EventNs,long AvailableNs,long Sequence,bool Healthy,string Generation);
public sealed record BacktestingPreparedStrategyTemplate(string Strategy,EsDailyField<EsDailyGuardManifest> Guard,EsDailyField<EsDailyH2Manifest> H2,EsDailyField<EsDailyResolvedConfiguration> Configuration,EsDailyField<EsDailyCatalogAssignment> Catalog,EsDailyField<EsDailyProtectionPolicy> Protection,BacktestingPreparedProvenance Provenance,EsDailyField<EsDailyMarketFacts>? MarketTemplate=null,BacktestingPreparedPolicyDeclarations? PolicyDeclarations=null);
public sealed record BacktestingPreparedSessionPayload(int Version,DateOnly SessionDate,BacktestingPreparedSourceClassification Classification,BacktestingPreparedCalendar Calendar,ImmutableArray<BacktestingPreparedInstrument> Instruments,ImmutableArray<BacktestingPreparedHistory> PriorHistory,ImmutableArray<BacktestingPreparedIndicatorPublication> IndicatorPublications,ImmutableArray<BacktestingPreparedParameterValue> ParameterValues,ImmutableArray<BacktestingPreparedStrategyBinding> StrategyBindings,ImmutableArray<BacktestingPreparedReplayRecord> ReplayRecords,BacktestingPreparedInitialSeed InitialSeed,ImmutableArray<BacktestingPreparedFaultInput> FaultInputs,ImmutableArray<BacktestingPreparedStrategyTemplate> StrategyTemplates=default,ImmutableArray<BacktestingPreparedFeedPublication> FeedPublications=default,string? FeedPublicationsSha256=null)
{[System.Text.Json.Serialization.JsonIgnore]public long LoadedByteLength{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedCausalSource? CausalSource{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedQuoteSource? QuoteSource{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedReadinessModel? PreparedReadinessModel{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedEsBarSource? EsBarHistory{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public BacktestingPreparedPresentationHistory? PresentationHistory{get;init;}
}

public sealed record BacktestingPreparedDraft(Guid OperationId,long ExpectedSelectionVersion,BacktestingPreparedRangeDefinition Definition,DateOnly SelectedSessionDate,ImmutableArray<string> SelectedStrategies,string? TrustedInputId=null);
public sealed record BacktestingPreparedPreparationRequest(BacktestingPreparedRangeDefinition Definition,ImmutableArray<DateOnly> Sessions,string TrustedInputId);
public interface IBacktestingPreparedInputPreparer
{
 Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest request,CancellationToken cancellationToken);
}
public sealed record BacktestingPreparedApplyResult(string Action,BacktestingPreparedStoreSelection Selection,int PreparedSessions);

