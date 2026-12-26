using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
public sealed class HistoricalSnapshotComparisonTests
{
 static readonly string Hash=new('a',64);static readonly DateOnly Date=new(2026,11,4);
 static readonly EsDailyCanonicalLimits Limits=new(96,16*1024*1024,10000);
 static ResearchLegacyOpportunity Old(string id="old")=>new(id,Hash,"Ticks",Date,"ES20261218",EsDailyStrategyCode.MorningBull,5,8);
 static ResearchActualOpportunity Actual()=>new("canonical",Hash,Old().Mode,Date,Old().Contract,Old().Strategy,105,108,Hash);
 static ResearchOrdinalMapping Mapping()=>new(1,Hash,Old().Mode,Date,Old().Contract,Old().Strategy,5,8,105,108,Hash);
 static EvaluateEsDailyStrategySnapshotCommand[] Commands(){
  var snapshots=EsDailySnapshotCapture.Capture(new("ResearchComponent","IndependentInputs",Guid.NewGuid()),null,Limits);
  var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","ExplicitComponentClock",ExactText:"1");
  var clock=new EsDailyClockMapping("ExplicitComponent","1","Source","Scenario","UTC",n,n,n with{Unit="ratio"},n with{Unit="ratio"});
  return snapshots.Select(s=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),clock,s.Identity.EvaluationId)).ToArray();
 }
 [Fact]public void Raw12RetainsOriginalEqualTimeOrderingAndQuarterPrices(){
  using var stream=new MemoryStream();using(var w=new BinaryWriter(stream,System.Text.Encoding.UTF8,true)){w.Write(100L);w.Write(24000);w.Write(100L);w.Write(24001);}stream.Position=0;
  var rows=LegacyRaw12PriceReader.Read(stream).ToArray();Assert.Equal(new long[]{1,2},rows.Select(r=>r.OriginalRow));Assert.Equal(6000.25m,rows[1].Price);Assert.Equal(rows[0].EventNs,rows[1].EventNs);
 }
 [Fact]public async Task StandaloneComparisonRefusesUnownedExecutionBeforeReadingAnyInput(){var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>HistoricalSnapshotComparisonRoute.RunAsync(["--snapshot-workflow-input","not-read.jsonl","--output","not-created"]));Assert.Contains("RESEARCH.OWNED_PROFILE_REQUIRED",error.Message);}
 [Fact]public void Raw12RejectsPartialOrReversedOriginalSources(){
  Assert.Throws<InvalidDataException>(()=>LegacyRaw12PriceReader.Read(new MemoryStream(new byte[11])).ToArray());
  using var stream=new MemoryStream();using(var w=new BinaryWriter(stream,System.Text.Encoding.UTF8,true)){w.Write(200L);w.Write(1);w.Write(100L);w.Write(1);}stream.Position=0;Assert.Throws<InvalidDataException>(()=>LegacyRaw12PriceReader.Read(stream).ToArray());
 }
 [Fact]public void OpportunityIdentityRequiresExactIndependentSourceOrdinalMapping(){
  Assert.Contains(HistoricalOpportunityMatcher.Match([Old()],[Actual()],[]),m=>m.Disposition=="MappingUnavailable");
  Assert.Single(HistoricalOpportunityMatcher.Match([Old()],[Actual()],[Mapping()]),m=>m.Disposition=="ExactIdentityMapping");
  Assert.DoesNotContain(HistoricalOpportunityMatcher.Match([Old()],[Actual() with{NativeSignalOrdinal=109}],[Mapping()]),m=>m.Disposition=="ExactIdentityMapping");
 }
 [Fact]public void ManyToOneNeverChoosesAConvenientRepresentative(){
  var result=HistoricalOpportunityMatcher.Match([Old("first"),Old("second")],[Actual()],[Mapping()]);Assert.Equal(2,result.Count(r=>r.Disposition=="AmbiguousManyToOne"));Assert.DoesNotContain(result,r=>r.Disposition=="ExactIdentityMapping");
 }
 [Fact]public void SamePnlDoesNotHideDecisionDifferenceOrMissingObservedFinancialSources(){
  var qualified=new ResearchComparisonQualification(ResearchComparisonScope.DeclaredModelPipeline,true,true,Hash);
  var mismatch=HistoricalLayerComparison.Discrete("Selection","Decision","Selected","NotEligible",qualified);
  var samePnl=HistoricalLayerComparison.Numerical("Accounting","PnL",10,10,qualified,ResearchComparedFieldKind.ExactMoney);
  Assert.Equal(ResearchComparisonVerdict.UnexplainedMismatch,HistoricalLayerComparison.Overall([mismatch,samePnl]));
  var notObserved=qualified with{Scope=ResearchComparisonScope.ObservedMarketAndFinancial};Assert.Equal(ResearchComparisonVerdict.NotQualifiedForScope,HistoricalLayerComparison.Numerical("Accounting","PnL",10,10,notObserved,ResearchComparedFieldKind.ExactMoney).Verdict);
 }
 [Fact]public void PinnedNumericalToleranceCannotRelaxMoneyTickTimeOrOrdinalEquality(){
  var q=new ResearchComparisonQualification(ResearchComparisonScope.PreservedSourceFields,true,false,Hash);var tol=new ResearchPinnedTolerance(1,"field",1m,Hash,"independent reviewed numerical tolerance");
  foreach(var kind in Enum.GetValues<ResearchComparedFieldKind>().Where(k=>k!=ResearchComparedFieldKind.NumericalDiagnostic))Assert.Equal(ResearchComparisonVerdict.UnexplainedMismatch,HistoricalLayerComparison.Numerical("source","field",1m,1.1m,q,kind,tol).Verdict);
  Assert.Equal(ResearchComparisonVerdict.WithinPinnedNumericalTolerance,HistoricalLayerComparison.Numerical("diagnostic","field",1m,1.1m,q,ResearchComparedFieldKind.NumericalDiagnostic,tol).Verdict);
 }
 [Fact]public async Task MissingHistoricalSourcesStillProduceTwentyActualExplainedDecisionsWithoutFinancialAuthority(){
  using var evaluator=new HistoricalSnapshotWorkflowEvaluator(Limits,TimeProvider.System,TimeSpan.FromMilliseconds(100),4,16);var commands=Commands();
  var actual=await evaluator.EvaluateGroupAsync(commands);Assert.Equal(20,actual.Decisions.Length);Assert.All(actual.Decisions,r=>Assert.False(string.IsNullOrWhiteSpace(r.Explanation)));Assert.False(actual.FinancialActionsPerformed);Assert.False(actual.ObservedMarketAndFinancialParityQualified);Assert.DoesNotContain(actual.Decisions,r=>r.BusinessDecision==EsDailyBusinessDecision.RiskApproved);
  await Assert.ThrowsAsync<InvalidDataException>(()=>evaluator.EvaluateGroupAsync(commands.Take(3).ToArray()));
  await Assert.ThrowsAsync<InvalidDataException>(()=>evaluator.EvaluateGroupAsync(commands.Select(c=>c with{Snapshot=c.Snapshot with{SnapshotHash=Hash}}).ToArray()));
 }
 [Fact]public void HistoricalSourceViewsUseOriginalOrdinalsAndModelsWithoutLatestHeadOrInventedProof(){
  var epoch=Guid.NewGuid();var at=new DateTime(2026,11,4,14,29,0,DateTimeKind.Utc);long Ns(DateTime t)=>(t.Ticks-DateTime.UnixEpoch.Ticks)*100;
  var adapter=new HistoricalNativeSnapshotAdapter(new(Guid.NewGuid(),Date,"ES20261218","RawTrades.v1"),new(){SourceEpoch=epoch,RthOpenUtc=at.AddMinutes(1),FlattenUtc=at.AddHours(7)},Limits,2);
  EsDailySourceFrame Frame(long local,long original,decimal price)=>new(local,Ns(at.AddSeconds(local)),price,1,null!){OriginalSourceOrdinal=original};
  HistoricalNativeAvailability Model(long n)=>new("IndependentControlledAvailability","1",Hash,Hash,Ns(at.AddSeconds(n+1)));
  var trigger=new EsDailySnapshotCaptureTrigger("ResearchComponent","scope",Guid.NewGuid(),epoch.ToString("D"),1,Ns(at.AddSeconds(1)),Ns(at.AddSeconds(3)),Ns(at.AddSeconds(3)),Ns(at.AddSeconds(3)));
  adapter.Observe(Frame(1,1,6000),Model(1));var original=adapter.Capture(trigger);adapter.Observe(Frame(2,3,5985),Model(2));Assert.Equal(original.Select(s=>s.SnapshotHash),adapter.Capture(trigger).Select(s=>s.SnapshotHash));Assert.Equal(0,adapter.LegacyEntryDecisions);
  var gap=adapter.Capture(trigger with{OriginalTriggerId=Guid.NewGuid(),SourceOrdinal=3,EventNs=Ns(at.AddSeconds(2)),KnowledgeCutNs=Ns(at.AddSeconds(4))});Assert.All(gap,s=>Assert.Equal(new EsDailyCanonicalValue.Boolean(false),((EsDailyCanonicalValue.Map)s.Extensions["Research.SourceQualification.v1"]).Entries.Single(p=>p.Key=="originalSourcePrefixComplete").Value));
  adapter.Observe(Frame(3,4,6000),null);Assert.All(adapter.Capture(trigger with{SourceOrdinal=4}),s=>Assert.Equal(new EsDailyCanonicalValue.String("SourceAvailabilityAbsent"),((EsDailyCanonicalValue.Map)s.Extensions["Research.SourceQualification.v1"]).Entries.Single(p=>p.Key=="classification").Value));
  Assert.Throws<InvalidDataException>(()=>adapter.Observe(Frame(4,4,6000),Model(4)));Assert.Equal(3,adapter.LastSessionOrdinal);
 }
 [Fact]public void PriceOnlyHistoricalBearRetainsIndicatorAbsenceInsteadOfInventingZeroNumbers(){
  var epoch=Guid.NewGuid();var at=new DateTime(2026,11,4,14,29,0,DateTimeKind.Utc);long Ns(int second)=>(at.AddSeconds(second).Ticks-DateTime.UnixEpoch.Ticks)*100;
  var adapter=new HistoricalNativeSnapshotAdapter(new(Guid.NewGuid(),Date,"ES20261218","RawTrades.v1"),new(){SourceEpoch=epoch,RthOpenUtc=at.AddMinutes(1),FlattenUtc=at.AddHours(7)},Limits,4);var prices=new[]{6000m,5985m,5982.5m};
  for(var i=0;i<prices.Length;i++)adapter.Observe(new(i+1,Ns(i+1),prices[i],1,null!){OriginalSourceOrdinal=i+1},new("ControlledAvailability","1",Hash,Hash,Ns(i+2)));
  var snapshot=adapter.Capture(new("ResearchComponent","price-only",Guid.NewGuid(),epoch.ToString("D"),3,Ns(3),Ns(5),Ns(5),Ns(5))).Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBear);
  Assert.NotNull(snapshot.MorningBear.Value!.Wave.Value);Assert.Equal(EsDailyFieldStatus.NotCaptured,snapshot.DcIndicators.Value!.Ema20.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,snapshot.DcIndicators.Value.Atr14.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,snapshot.MorningBear.Value.SignalIndicators.Value!.Ema20.Status);
 }
}

