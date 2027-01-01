using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static partial class BacktestingPreparedConfigurationValidation
{
 static void CausalSourcePayload(BacktestingPreparedSessionPayload p,BacktestingPreparedRangeDefinition d,BacktestingPreparedCausalSource source)
 {
  Require(p.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation&&source.Kind==BacktestingPreparedCausalSource.SupportedKind,"CAUSAL_SOURCE_KIND");
  Require(source.Provenance.SourceId==d.SourceId&&source.Provenance.AvailabilityModeled&&Hex(source.Provenance.SourceSha256)&&!string.IsNullOrWhiteSpace(source.Provenance.AvailabilityModel),"CAUSAL_SOURCE_PROVENANCE");
  Require(!string.IsNullOrWhiteSpace(source.PreparationProducerVersion)&&Hex(source.PreparationProducerSha256),"CAUSAL_PREPARATION_RECEIPT");
  Require(!p.Instruments.IsDefault&&p.Instruments.Any(i=>i.InstrumentId==source.InstrumentId&&i.Contract==source.Contract),"CAUSAL_SOURCE_INSTRUMENT");
  Require(!source.Trades.IsDefaultOrEmpty&&source.Trades.Length<=d.Limits.MaximumReplayRows&&source.Trades.Length<=BacktestingPreparedCausalSource.MaximumTrades,"CAUSAL_SOURCE_ROW_LIMIT");
  var seed=source.Seed;
  Require(seed is not null&&seed.Version==1&&seed.SessionDate==p.SessionDate&&seed.Contract==source.Contract&&seed.LastSessionOrdinal>0&&seed.LastOriginalSourceOrdinal>0&&seed.LastEventNs>0&&seed.LastPrice>0,"CAUSAL_SEED_BINDING");
  Require(seed!.RthOpenUtc==DateTime.UnixEpoch.AddTicks(p.Calendar.SessionOpenNs/100)&&seed.FlattenUtc==DateTime.UnixEpoch.AddTicks(CausalNs(p.Calendar.FlattenNs)/100),"CAUSAL_SEED_CALENDAR");
  Require(source.SeedAvailableNs>=seed.LastEventNs&&source.SeedAvailableNs<=source.Trades[0].AvailableNs,"CAUSAL_SEED_CUT");
  var ordinal=seed.LastOriginalSourceOrdinal;var eventNs=seed.LastEventNs;var available=source.SeedAvailableNs;
  foreach(var row in source.Trades)
  {
   Require(row.OriginalSourceOrdinal>ordinal&&row.EventNs>=eventNs&&row.AvailableNs>=Math.Max(row.EventNs,row.ReceiveNs)&&row.AvailableNs>=available,"CAUSAL_SOURCE_ORDER");
   Require(row.Price>0&&row.Price%.25m==0&&row.Quantity>0&&Hex(row.OriginalRowSha256),"CAUSAL_SOURCE_TRADE");
   ordinal=row.OriginalSourceOrdinal;eventNs=row.EventNs;available=row.AvailableNs;
  }
  Require(!source.Cohorts.IsDefaultOrEmpty&&source.Cohorts.Length<=4096,"CAUSAL_COHORT_TIMELINE");
  long priorAvailable=long.MinValue;var identities=new HashSet<long>();
  foreach(var field in source.Cohorts)
  {
   Require(field is{Status:EsDailyFieldStatus.Present,Value:not null},"CAUSAL_COHORT_METADATA");var facts=field.Value!;
   var end=CausalNs(facts.BarEndNs);var published=CausalNs(facts.PublishedNs);var cut=CausalNs(facts.AvailableNs);
   Require(end>0&&published>=end&&cut>=published&&cut>=priorAvailable&&identities.Add(published),"CAUSAL_COHORT_ORDER");priorAvailable=cut;
  }
 }
 static bool Hex(string? value)=>value is{Length:64}&&value.All(char.IsAsciiHexDigit);
 static long CausalNs(EsDailyField<EsDailyNumber>? value)
 {
  if(value is not{Status:EsDailyFieldStatus.Present,Value:not null}||!long.TryParse(value.Value.ExactText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var result))throw Failure("CAUSAL_TIME_METADATA");
  return result;
 }
}

