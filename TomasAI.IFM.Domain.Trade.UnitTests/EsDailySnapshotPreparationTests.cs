using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
public sealed class EsDailySnapshotPreparationTests
{
 static readonly DateOnly Date=new(2026,11,4);
 static readonly ImmutableArray<DateOnly> GuardRoster=[new(2026,5,1)];
 static readonly ImmutableArray<DateOnly> Prior=[new(2026,10,28),new(2026,10,29),new(2026,10,30),new(2026,11,2),new(2026,11,3)];
 static EsDailyPreparationKey Key()=>new("scope","ES20261218",Date,"recipe","RawWithInitialBarCalibration.v1","actual-calculator-hash","fence","reference");
 static EsDailyHistoryDefinition History()=>new(new(Guid.NewGuid(),Key().SourceLineage),1,
  GuardRoster.Concat(Prior).Select(d=>new EsDailyHistorySession{Date=d,Contract="ES20261218",Eligible=true,EligibilityReason="ControlledCompleteSource",SourceLineage=Key().SourceLineage,SourceResolution="RawTrades.v1",CompletionEventId=Guid.NewGuid(),CompletionEventLogId=71,CompletionStreamVersion=9,SourceOrdinal=1000,CompletedThroughNs=(d.ToDateTime(new TimeOnly(22,0),DateTimeKind.Utc).Ticks-DateTime.UnixEpoch.Ticks)*100,MorningRows=[new(1,1,.5,.1,.2,.1)],Waves=[]}).ToArray(),[]);
 [Fact] public void RepeatedCasesReusePreparedHistoryAndRetainOriginalAvailability()
 {
  var owner=new EsDailySnapshotPreparation(4);var input=History();var first=owner.Prepare(Key(),input,GuardRoster,Prior,100,90);
  Assert.Same(first,owner.Prepare(Key(),input,GuardRoster,Prior,200,190));Assert.Equal(1,owner.CalculationCount);Assert.Equal(100,first.AvailableNs);
 }
 [Fact] public void ZeroWaveSessionsAreCompleteHistoryAndMorningBearRequiresNeitherHistoryFamily()
 {
  var prepared=new EsDailySnapshotPreparation(4).Prepare(Key(),History(),GuardRoster,Prior,100,90);
  var bull=prepared.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull);Assert.Equal("Ready",bull.State);Assert.False(bull.H2!.Qualified);Assert.Equal(5,bull.H2.PriorSessions);Assert.Equal(0,bull.H2.Resolved);
  var bear=prepared.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBear);Assert.Equal("NotRequired",bear.State);Assert.Null(bear.H2);Assert.Null(bear.Guard);
 }
 [Fact] public void MissingExpectedSessionIsNotAnInsufficientHistoryFallback()
 {
  var input=History();input=input with{Sessions=input.Sessions.Where(s=>s.Date!=Prior[0]).ToArray()};
  var prepared=new EsDailySnapshotPreparation(4).Prepare(Key(),input,GuardRoster,Prior,100,90);
  Assert.NotNull(prepared.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).Guard);
  Assert.All(prepared.Targets.Where(t=>t.Target!=EsDailyStrategyCode.MorningBear),t=>{Assert.Equal("Incomplete",t.State);Assert.Contains("EXPECTED_SESSION_MISSING",t.Reason);});
 }
 [Fact] public void DailyH2UpdatesDoNotRecalculateUnchangedMonthlyGuard()
 {
  var owner=new EsDailySnapshotPreparation(4);var input=History();owner.Prepare(Key(),input,GuardRoster,Prior,100,90);
  var updated=input with{Revision=2,Sessions=input.Sessions.Select(s=>s.Date==Prior[^1]?s with{CompletionEventLogId=9}:s).ToArray()};
  owner.Prepare(Key() with{HistoryFenceHash="new-daily-fence"},updated,GuardRoster,Prior,200,190);Assert.Equal(2,owner.CalculationCount);Assert.Equal(1,owner.GuardCalculationCount);
 }
 [Fact] public void SourceMutationAndRolloverCannotRewritePriorPublication()
 {
  var owner=new EsDailySnapshotPreparation(4);var input=History();var first=owner.Prepare(Key(),input,GuardRoster,Prior,100,90);
  input.Sessions[0].MorningRows[0]=input.Sessions[0].MorningRows[0] with{AtrRatio=99};
  Assert.Equal(1,first.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).Guard!.AtrQ40);
  var next=owner.Prepare(Key() with{Contract="ES20270319"},input,GuardRoster,Prior,200,190);Assert.NotEqual(first.Key,next.Key);Assert.NotEqual(first.HistoryBytesHash,next.HistoryBytesHash);
 }
}
