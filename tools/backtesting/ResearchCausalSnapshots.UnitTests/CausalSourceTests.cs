using System.Reflection;
using System.Text.Json;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
public sealed class CausalSourceTests
{
 const long Second=1000000000;static long Ns(DateTime at)=>(at.Ticks-DateTime.UnixEpoch.Ticks)*100;
 static EsDailyArchiveBar Bar(long start,int n){var p=6000m+n*.25m;return new(start,start+300*Second,p,p+2,p-1,p+1,start+299*Second);}
 [Fact]public void Causal_numeric_accumulators_match_actual_normal_private_archive_owner_bits_without_inventing_receipts()
 {
  var source=new CausalIndicators("ES20261218");var originalType=typeof(EsDailyArchiveReplay).GetNestedType("Indicators",BindingFlags.NonPublic)!;var original=Activator.CreateInstance(originalType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,["ES20261218"],null)!;var apply=originalType.GetMethod("Apply")!;var at=originalType.GetMethod("At")!;var start=Ns(new(2026,11,2,0,0,0,DateTimeKind.Utc));
  for(var n=0;n<240;n++){var bar=Bar(start+n*300*Second,n);source.Apply(bar);apply.Invoke(original,[bar]);var when=bar.EndNs+Second;var expected=(EsDailyIndicatorEvidence?)at.Invoke(original,[when]);var actual=source.At(when);Assert.Equal(expected is null,actual is null);if(actual is null)continue;Assert.Equal(BitConverter.DoubleToUInt64Bits(expected!.Ema20),BitConverter.DoubleToUInt64Bits(actual.Ema20));Assert.Equal(BitConverter.DoubleToUInt64Bits(expected.Ema50),BitConverter.DoubleToUInt64Bits(actual.Ema50));Assert.Equal(BitConverter.DoubleToUInt64Bits(expected.Ema200),BitConverter.DoubleToUInt64Bits(actual.Ema200));Assert.Equal(BitConverter.DoubleToUInt64Bits(expected.Atr14),BitConverter.DoubleToUInt64Bits(actual.Atr14));Assert.Equal(expected.BarEndNs,actual.BarEndNs);Assert.Equal(expected.PublishedNs,actual.PublishedNs);Assert.Equal(Guid.Empty,actual.EmaEventId);Assert.Equal(Guid.Empty,actual.AtrEventId);}
 }
 [Fact]public void Current_forming_bar_cannot_publish_before_completed_bar_plus_declared_second()
 {
  var source=new CausalIndicators("ES20261218");var start=Ns(new(2026,11,2,0,0,0,DateTimeKind.Utc));for(var n=0;n<240;n++)source.Apply(Bar(start+n*300*Second,n));var end=start+240*300*Second;Assert.Null(source.Observe(end+Second-1,10000));var before=source.At(end+Second);Assert.NotNull(before);Assert.Equal(before,source.Observe(end+Second,1));Assert.Throws<InvalidDataException>(()=>source.Warm(Bar(end,0),end));
 }
 static string Root=>Environment.GetEnvironmentVariable("SP15_CAUSAL_SNAPSHOT_ROOT")??throw new InvalidOperationException("Explicit source fixture required");
 [Fact]public void Every_derived_ITI_has_exact_four_sealed_targets_and_explicit_absent_authority()
 {
  var json=EsDailySnapshotJson.CreateOptions();var snapshots=JsonSerializer.Deserialize<EsDailyStrategySnapshot[]>(File.ReadAllBytes(Path.Combine(Root,"snapshots.json")),json)!;var limits=new EsDailyCanonicalLimits(128,1048576,100000);Assert.Equal(40,snapshots.Length);foreach(var group in snapshots.GroupBy(s=>s.Identity.GroupId)){Assert.Equal(4,group.Count());Assert.Equal(4,group.Select(s=>s.Identity.StrategyCode).Distinct().Count());foreach(var s in group){Assert.Empty(EsDailyContractStructure.ValidateSnapshot(s,limits));Assert.Equal(s.SnapshotHash,EsDailySnapshotWire.Hash(s,limits));Assert.Null(s.Configuration.Value);Assert.Null(s.Catalog.Value);Assert.Null(s.Market.Value);Assert.Null(s.FinancialObservation.Value);}}
  var producer=JsonSerializer.Deserialize<EsDailyHistoricalProducerManifest>(File.ReadAllBytes(Path.Combine(Root,"producer.json")),json)!;EsDailyHistoricalScenarioCodec.ValidateManifest(producer);Assert.Equal(10,producer.SnapshotGroups.Count);Assert.False(producer.ClaimsObservedNativePublication);Assert.False(producer.ClaimsObservedMarketAndFinancialParity);Assert.Contains(producer.Fields,f=>f.SnapshotPath=="/market"&&f.Kind==EsDailyHistoricalFieldOriginKind.Absent);
 }
 [Fact]public void Current_day_completed_history_is_excluded_and_model_rule_does_not_use_expected_trades()
 {
  using var prior=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root,"causal-history.json")));Assert.Equal("2026-11-03",prior.RootElement.GetProperty("AsOfSession").GetString());Assert.True(prior.RootElement.GetProperty("MaximumPriorEvidenceNs").GetInt64()<prior.RootElement.GetProperty("BeforeOriginalPrefixNs").GetInt64());var rows=prior.RootElement.GetProperty("Entries").EnumerateArray().ToArray();Assert.Equal(132,rows.Length);Assert.All(rows,r=>Assert.True(string.CompareOrdinal(r.GetProperty("Result").GetProperty("Summary").GetProperty("Date").GetString(),"2026-11-03")<0));using var observations=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root,"derived-iti-observations.json")));foreach(var item in observations.RootElement.EnumerateArray()){Assert.Equal(Math.Max(item.GetProperty("originalEventNs").GetInt64(),item.GetProperty("originalProviderReceiveNs").GetInt64())+1000000,item.GetProperty("modeledCreatedNs").GetInt64());Assert.False(item.GetProperty("observedNativePublication").GetBoolean());}
 }
}
