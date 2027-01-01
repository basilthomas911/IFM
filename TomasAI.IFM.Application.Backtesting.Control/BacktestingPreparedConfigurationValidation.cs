using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static partial class BacktestingPreparedConfigurationValidation
{
 public static readonly ImmutableArray<string> DefaultSelectedStrategies=["MorningBull"];
 public static readonly ImmutableArray<string> Strategies=["MorningBull","MorningBear","AfternoonBullFade","AfternoonBearExtension"];
 public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString};
 public static string PayloadSha256(BacktestingPreparedSessionPayload payload)=>BacktestingPreparedPayloadEncoding.Sha256(payload);
 public static void Definition(BacktestingPreparedRangeDefinition d)
 {
  Require(d.ProfileId!=Guid.Empty&&d.Revision>0&&!string.IsNullOrWhiteSpace(d.Name)&&d.Name.Length<=256&&!string.IsNullOrWhiteSpace(d.SourceId)&&d.PayloadContractVersion is 1 or 2,"DEFINITION_INVALID");
  Require(d.StartDate<=d.EndDateInclusive&&d.EndDateInclusive.DayNumber-d.StartDate.DayNumber<=3660,"DATE_RANGE_INVALID");
  Require(d.Limits.MaximumPreparedBytes is >0 and <=BacktestingPreparedLimits.MaximumSupportedPreparedBytes&&d.Limits.MaximumReplayRows>0&&d.Limits.MaximumReplayRows<=(d.PayloadContractVersion==1?4096:BacktestingPreparedCausalSource.MaximumTrades)&&d.Limits.MaximumResultBytes is >0 and <=16777216,"LIMIT_UNSUPPORTED");
  Require(!d.Strategies.IsDefault&&d.Strategies.Length==4&&d.Strategies.Select(x=>x.Strategy).ToHashSet().SetEquals(Strategies),"FOUR_STRATEGIES_REQUIRED");
  foreach(var s in d.Strategies){Require(s.Window.StartInclusive<s.Window.EndExclusive,"WINDOW_INVALID");try{_=TimeZoneInfo.FindSystemTimeZoneById(s.Window.TimeZone);}catch(TimeZoneNotFoundException){throw Failure("TIMEZONE_INVALID");}Require(!s.Parameters.IsDefault&&s.Parameters.IsEmpty,"UNBOUND_PARAMETER_DECLARATION");}
 }
 public static void Selection(BacktestingPreparedSavedConfiguration saved,DateOnly date,ImmutableArray<string> strategies)
 {
  Require(!strategies.IsDefaultOrEmpty&&strategies.Distinct().Count()==strategies.Length,"SELECTION_INVALID");
  var reference=saved.Sessions.SingleOrDefault(x=>x.SessionDate==date);Require(reference is not null&&strategies.All(x=>reference.CoveredStrategies.Contains(x)),"SESSION_NOT_PREPARED");
 }
 public static void Payload(BacktestingPreparedSessionPayload p,BacktestingPreparedRangeDefinition d)
 {
  Require(p.Version==d.PayloadContractVersion&&p.SessionDate>=d.StartDate&&p.SessionDate<=d.EndDateInclusive,"PAYLOAD_VERSION_OR_DATE");
  Require(p.Calendar.SessionOpenNs<p.Calendar.SessionCloseNs&&!string.IsNullOrWhiteSpace(p.Calendar.TimeZone),"CALENDAR_INVALID");
  Require(p.Calendar.CalendarId is not null&&p.Calendar.CalendarVersion is not null&&p.Calendar.FlattenNs is not null,"CALENDAR_METADATA_REQUIRED");
  var compact=p.CausalSource;
  PresentationHistory(p);
  Require((p.Version==1&&compact is null)||(p.Version==2&&compact is not null),"SOURCE_PROFILE_VERSION");
  if(compact is null)Require(!p.ReplayRecords.IsDefaultOrEmpty&&p.ReplayRecords.Length<=d.Limits.MaximumReplayRows,"ROW_LIMIT");
  else {Require(!p.ReplayRecords.IsDefault&&p.ReplayRecords.IsEmpty,"COMPACT_SOURCE_DUPLICATE_ROWS");CausalSourcePayload(p,d,compact);}
  if(p.QuoteSource is{} quotes){Require(!quotes.Publications.IsDefaultOrEmpty&&quotes.Provenance.SourceSha256 is{Length:64}&&!string.IsNullOrWhiteSpace(quotes.Provenance.ProducerVersion),"QUOTE_SOURCE_PROVENANCE");long previousQuote=long.MinValue,previousOrdinal=0;foreach(var q in quotes.Publications){Require(q.OriginalOrdinal>previousOrdinal&&q.EventNs>0&&q.AvailableNs>=Math.Max(q.EventNs,q.ReceiveNs)&&q.AvailableNs>=previousQuote&&p.Instruments.Any(i=>i.InstrumentId==q.InstrumentId),"QUOTE_SOURCE_CAUSAL_ORDER");previousQuote=q.AvailableNs;previousOrdinal=q.OriginalOrdinal;}}
  if(p.EsBarHistory is{} display)DisplayBarHistory(display,compact?.Provenance.SourceSha256);
  if(p.PreparedReadinessModel is{} model)Require(p.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation&&compact is not null&&model.ModelId=="VerifiedArchiveSource.PreparedProducerReady.v1"&&model.SourceSha256==compact.Provenance.SourceSha256&&model.FeedMeaning=="PreparedProducerReady.VerifiedArchiveSource.NotObservedHistoricalLiveHealth"&&model.EconomicCoverageMeaning=="NoSuppliedEconomicEvents.NotAssertionNoActualEvents"&&model.CoverageStartNs<model.CoverageEndNs,"EXPLICIT_PREPARED_READINESS_MODEL_REQUIRED");
  Require(BacktestingPreparedPayloadEncoding.Encode(p).LongLength<=d.Limits.MaximumPreparedBytes,"BYTE_LIMIT");
  Require(!p.Instruments.IsDefaultOrEmpty&&!p.StrategyBindings.IsDefaultOrEmpty&&!p.PriorHistory.IsDefault&&!p.IndicatorPublications.IsDefault&&!p.ParameterValues.IsDefault&&!p.FaultInputs.IsDefault,"PAYLOAD_REQUIRED_FIELDS");
  Require(p.PriorHistory.All(x=>x.SessionDate<p.SessionDate),"FUTURE_HISTORY");
  long previous=long.MinValue;var ordinal=new HashSet<long>();foreach(var r in p.ReplayRecords){Require(r.Ordinal>0&&ordinal.Add(r.Ordinal)&&r.AvailableNs>=Math.Max(r.EventNs,r.ReceiveNs)&&r.AvailableNs>=previous,"SOURCE_CAUSAL_ORDER");previous=r.AvailableNs;Require(p.Instruments.Any(x=>x.InstrumentId==r.InstrumentId),"INSTRUMENT_UNKNOWN");Require(r.Kind!=BacktestingPreparedReplayKind.Trade||(r.TradePrice is not null&&r.TradeQuantity>0),"TRADE_INVALID");Require(!r.Bids.IsDefault&&!r.Asks.IsDefault&&!string.IsNullOrWhiteSpace(r.Provenance.SourceSha256),"SOURCE_PROVENANCE_REQUIRED");Require(r.Provenance.SourceId==d.SourceId,"SOURCE_BINDING_MISMATCH");}
  Require(p.InitialSeed.AvailableNs<=(compact?.Trades[0].AvailableNs??p.ReplayRecords[0].AvailableNs)&&p.InitialSeed.CompletedIndicators.All(x=>x.AvailableNs<=p.InitialSeed.AvailableNs),"FUTURE_SEED");
  Require(p.InitialSeed.PrefixLastOrdinal>=0&&(compact is null?p.InitialSeed.PrefixLastOrdinal<p.ReplayRecords[^1].Ordinal:p.InitialSeed.PrefixLastOrdinal==0),"PREFIX_BOUNDARY_INVALID");
  if(p.InitialSeed.FirstBusinessAvailableNs is{} firstBusiness)Require((compact?.Trades[0].AvailableNs??p.ReplayRecords.First(x=>x.Ordinal>p.InitialSeed.PrefixLastOrdinal).AvailableNs)==firstBusiness,"BUSINESS_CUT_MISMATCH");
  Require(p.StrategyBindings.Select(x=>x.Strategy).Distinct().Count()==p.StrategyBindings.Length&&p.StrategyBindings.All(x=>Strategies.Contains(x.Strategy)&&x.WindowStartNs<x.WindowEndNs),"BINDING_INVALID");
  Require(!p.StrategyTemplates.IsDefault&&p.StrategyTemplates.Select(x=>x.Strategy).Distinct().Count()==p.StrategyTemplates.Length&&p.StrategyBindings.All(b=>p.StrategyTemplates.Any(t=>t.Strategy==b.Strategy)),"STRATEGY_TEMPLATE_REQUIRED");
  foreach(var t in p.StrategyTemplates)if(t.Configuration.Status==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyFieldStatus.Present){var enabled=t.Configuration.Value?.Enabled;Require(enabled?.Status==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyFieldStatus.Present&&enabled.Value?.Value==d.Strategies.Single(x=>x.Strategy==t.Strategy).Enabled,"ENABLED_BINDING_MISMATCH");}
  foreach(var b in p.StrategyBindings){Require((b.PreparedWindowStartNs is null&&b.PreparedWindowEndNs is null)||(b.PreparedWindowStartNs is{} qualifiedStart&&b.PreparedWindowEndNs is{} qualifiedEnd&&qualifiedStart<qualifiedEnd&&b.WindowStartNs>=qualifiedStart&&b.WindowEndNs<=qualifiedEnd),"WINDOW_PREPARED_COVERAGE_INVALID");var settings=d.Strategies.Single(x=>x.Strategy==b.Strategy);Require(b.WindowStartNs==WindowNs(p.SessionDate,settings.Window.StartInclusive,settings.Window.TimeZone)&&b.WindowEndNs==WindowNs(p.SessionDate,settings.Window.EndExclusive,settings.Window.TimeZone),"WINDOW_BINDING_MISMATCH");}
 }
 internal static void DisplayBarHistory(BacktestingPreparedEsBarSource display,string? sourceSha256)
 {
  Require(!display.Bars.IsDefaultOrEmpty&&display.Bars.Length<=BacktestingPreparedLimits.MaximumDisplaySeedBars&&display.Provenance.SourceSha256==sourceSha256&&!string.IsNullOrWhiteSpace(display.Provenance.ProducerVersion),"DISPLAY_BAR_SOURCE_PROVENANCE");
  long previous=0;
  foreach(var bar in display.Bars){Require(bar.BarDateNs>previous&&bar.BarDateNs%15_000_000_000==0&&bar.AvailableNs>=bar.BarDateNs&&bar.Close>0&&bar.Close%.25m==0&&double.IsFinite(bar.UpTrendTrigger)&&double.IsFinite(bar.DownTrendTrigger),"DISPLAY_BAR_CAUSAL_ORDER");previous=bar.BarDateNs;}
 }
 public static long WindowNs(DateOnly date,TimeOnly time,string zone)=>checked((TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time,DateTimeKind.Unspecified),TimeZoneInfo.FindSystemTimeZoneById(zone)).Ticks-DateTime.UnixEpoch.Ticks)*100);
 internal static void Require(bool condition,string code){if(!condition)throw Failure(code);}
 internal static BacktestingControlFailure Failure(string code)=>new(400,"BACKTEST.PREPARED."+code);
}

