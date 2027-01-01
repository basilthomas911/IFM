using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
/// <summary>Pure policy and RAM handover; no broker, database or financial effects.</summary>
public sealed class EsDailyRamProtectionPolicyTests
{
 [Fact] public void DelayedFillAndCommissionPreserveExtensionStopAndOneLatch()
 {
  var run=Guid.NewGuid();var epoch=Guid.NewGuid();var decision=Guid.NewGuid();var execution=Guid.NewGuid();
  var date=new DateOnly(2026,12,4);var at=new DateTime(2026,12,4,14,30,0,DateTimeKind.Utc);var ns=(at.Ticks-DateTime.UnixEpoch.Ticks)*100;
  var source=new EsDailyRamSource(new(EsDailyRamSourceKind.PreparedHistorical,run,epoch,new(run,date,"ES20261218","prepared-test")),8);
  EsDailyRamObservation Row(long ordinal,decimal price,bool extension=false)=>new(source.Identity,ordinal,
   new(epoch,"ES20261218",date,ordinal,ns+ordinal*100,price,1,extension,extension?1:0)
   {ObservationAvailableNs=ns+ordinal*100,TrendExtremeCoverage=EsDailyExitPolicyVersions.CompletePreparedTrendExtremeCoverage,
    TrendExtremeField=extension?new(price,epoch,ordinal,Guid.NewGuid(),ns+ordinal*100,ns+ordinal*100,7,1){AvailabilityBasis=EsDailyExitPolicyVersions.PreparedSourceAvailability}:null},ns+ordinal*100);
  var signal=Row(1,100);source.Publish(signal);source.ArmOpening(decision);source.RecordExecutionCut(decision,execution,1,signal.Frame.EventNs,2);
  var facts=new EsDailyFrozenEntryThresholdExitFacts(signal.Frame.EventNs,execution,decision,10,10,Guid.Empty,1,signal.Frame.EventNs,Guid.Empty,0,new string('a',64),2,"fixed","gross")
   {RamSource=new("PreparedHistorical",epoch,1)};
  var input=new EsDailyFillProtectionInput(decision,EsDailyPolicyIds.Morning,"ES20261218",date,epoch,1,1,signal.Frame.EventNs,10,10,null,at.AddHours(1),at.AddHours(6),null,true)
   {ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050,FrozenEntryThresholdExitFacts=facts};
  var initial=EsDailyMonitoring.Start(input,execution,100,signal.Frame.EventNs,2,10,true,at.AddHours(1),1)
   with{SourceAvailabilityBasis=EsDailyExitPolicyVersions.PreparedSourceAvailability};
  var rows=new[]{Row(2,110,true),Row(3,108),Row(4,120,true),Row(5,110)};
  var immediate=initial;
  foreach(var row in rows){source.Publish(row);if(immediate.ExitReason is null)immediate=EsDailyMonitoring.ObserveOwned(immediate,row.Frame);}
  Assert.False(source.GetOpeningState(decision).FillBound);
  source.BindFill(decision,execution,1,signal.Frame.EventNs,2);var delayed=initial;var closeLatches=0;
  void Observe(EsDailyRamObservation row){if(delayed.ExitReason is not null)return;var before=delayed;delayed=EsDailyMonitoring.ObserveOwned(delayed,row.Frame);if(before.ExitReason is null&&delayed.ExitReason is not null)closeLatches++;}
  source.Consume(decision,Observe);source.Consume(decision,Observe);
  Assert.Equal(immediate,delayed);Assert.Equal(1,closeLatches);Assert.Equal(5,delayed.ExitOrdinal);
  Assert.Equal(111.5m,delayed.Stop);Assert.Equal("PLAN.ES_DAILY.EXPONENTIAL_ENTRY_THRESHOLD",delayed.ExitReason);
  Assert.Empty(delayed.LastFrameHash);Assert.Equal(5,source.GetOpeningState(decision).LastConsumedSequence);
 }
 [Fact] public void OwnedDeliveryPreservesLegacyStopMathWithoutSerializingEachFrame()
 {
  var epoch=Guid.NewGuid();var at=new DateTime(2026,12,4,14,30,0,DateTimeKind.Utc);var ns=(at.Ticks-DateTime.UnixEpoch.Ticks)*100;
  var input=new EsDailyFillProtectionInput(Guid.NewGuid(),EsDailyPolicyIds.Morning,"ES20261218",new(2026,12,4),epoch,1,1,ns,10,10,140,at.AddHours(1),at.AddHours(6),null);
  var initial=EsDailyMonitoring.Start(input,Guid.NewGuid(),100,ns,2,10,true,at.AddHours(1));
  var legacy=initial;var owned=initial;long ordinal=1;
  foreach(var price in new[]{110m,108m,114m,104m})
  {
   ordinal++;var frame=new EsDailyMonitoringFrame(epoch,"ES20261218",new(2026,12,4),ordinal,ns+ordinal*100,price,1);
   legacy=EsDailyMonitoring.Observe(legacy,frame);owned=EsDailyMonitoring.ObserveOwned(owned,frame);
   Assert.Equal(legacy with{LastFrameHash=""},owned);Assert.Equal(64,legacy.LastFrameHash.Length);Assert.Empty(owned.LastFrameHash);
  }
  Assert.Equal("PLAN.ES_DAILY.TRAILING_STOP",owned.ExitReason);
 }
 [Fact] public void VersionedRamThresholdFactsKeepLegacyNativeFieldsEmptyAndRoundTrip()
 {
  var baseFacts=new EsDailyFrozenEntryThresholdExitFacts(100,Guid.NewGuid(),Guid.NewGuid(),10,10,Guid.NewGuid(),1,50,Guid.NewGuid(),1,new string('a',64),2,"fixed","gross");
  var oldBytes=MessagePack.MessagePackSerializer.Serialize(baseFacts);
  Assert.Equal(baseFacts,MessagePack.MessagePackSerializer.Deserialize<EsDailyFrozenEntryThresholdExitFacts>(oldBytes));
  var ram=baseFacts with{JournalEpoch=Guid.Empty,NativeEpoch=Guid.Empty,NativeOrdinal=0,RamSource=new("PreparedHistorical",Guid.NewGuid(),1)};
  var bytes=MessagePack.MessagePackSerializer.Serialize(ram);
  Assert.Equal(ram,MessagePack.MessagePackSerializer.Deserialize<EsDailyFrozenEntryThresholdExitFacts>(bytes));
  Assert.Equal(Guid.Empty,ram.NativeEpoch);Assert.Equal(Guid.Empty,ram.JournalEpoch);Assert.Equal(0,ram.NativeOrdinal);
 }

}
