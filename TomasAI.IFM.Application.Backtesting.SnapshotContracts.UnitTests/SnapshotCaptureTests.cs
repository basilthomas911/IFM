using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class SnapshotCaptureTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static EsDailySnapshotCaptureTrigger Trigger()=>new("test","scope",Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),"epoch",10,100,102,101,102);
 [Fact]public void EveryTriggerCapturesFourTargetsWithoutBusinessAdmission()
 {
  var snapshots=EsDailySnapshotCapture.Capture(Trigger() with{EventNs=null,SourceEpoch=null,SourceOrdinal=null},null,Limits);
  Assert.Equal(4,snapshots.Length);Assert.Equal(4,snapshots.Select(s=>s.Identity.EvaluationId).Distinct().Count());Assert.Single(snapshots.Select(s=>s.Identity.GroupId).Distinct());
  Assert.All(snapshots,s=>{Assert.NotNull(s.SnapshotHash);Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,s.Configuration.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,s.ObservationCut.Value!.SignalCreatedNs.Status);});
 }
 [Fact]public void DelayedSignalNeverSubstitutesLatestHeadOrFutureAvailability()
 {
  var template=EsDailySnapshotCapture.Capture(Trigger(),null,Limits)[0] with{Market=EsDailyField<EsDailyMarketFacts>.Present(new())};
  var map=ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>.Empty.Add(EsDailyStrategyCode.MorningBull,template);
  foreach(var view in new[]{new EsDailySnapshotSourceView("epoch",11,102,map),new("wrong",10,102,map),new("epoch",10,103,map)})
   Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,EsDailySnapshotCapture.Capture(Trigger(),view,Limits)[0].Market.Status);
  Assert.Equal(EsDailyFieldStatus.Present,EsDailySnapshotCapture.Capture(Trigger(),new("epoch",10,102,map),Limits)[0].Market.Status);
 }
 [Fact]public void CapturedInputDoesNotAliasSourceDictionaryMutation()
 {
  var template=EsDailySnapshotCapture.Capture(Trigger(),null,Limits)[0];
  var mutable=new Dictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>{{EsDailyStrategyCode.MorningBull,template}};
  var view=new EsDailySnapshotSourceView("epoch",10,102,mutable.ToImmutableDictionary());
  var before=EsDailySnapshotCapture.Capture(Trigger(),view,Limits);mutable.Clear();
  Assert.Single(view.Targets);Assert.Equal(before[0].SnapshotHash,EsDailySnapshotCapture.Capture(Trigger(),view,Limits)[0].SnapshotHash);
 }
 [Fact]public void PublicationAndOriginalTimesRemainDistinctWithoutNativeView()
 {
  var trigger=Trigger() with{PublicationId="completed-event",SignalCreatedNs=90,OriginalCreatedOnNs=91,GeneratedNs=92,ClockDomain="producer",TriggerFacts=EsDailyField<EsDailyTrigger>.Present(new(){Mode=EsDailySnapshotCapture.Text("ITI")})};
  var snapshot=EsDailySnapshotCapture.Capture(trigger,null,Limits)[0];
  Assert.Equal("completed-event",snapshot.Trigger.Value!.PublicationId.Value);Assert.Equal("ITI",snapshot.Trigger.Value.Mode.Value);
  Assert.Equal("90",snapshot.ObservationCut.Value!.SignalCreatedNs.Value!.ExactText);Assert.Equal("100",snapshot.ObservationCut.Value.ExchangeEventNs.Value!.ExactText);
 }
 [Fact]public void RawAdapterRequiresOriginalOrdinalAvailabilityAndRetainsFloatBits()
 {
  var frame=new EsDailySourceFrame(1,100,6000m,1,new(){Ema20=BitConverter.UInt64BitsToDouble(0x7ff8000000000042UL)}){OriginalSourceOrdinal=10};
  var epoch=Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
  var facts=new EsDailyRetainedSourceFacts(epoch,frame,new(){Direction=1,DcOrdinal=1,DcNs=90,DcPrice=5999m,Indicators=frame.Indicators},null,null,null,102);
  var trigger=Trigger() with{SourceEpoch=epoch.ToString("D")};
  var view=EsDailyRetainedFactsSnapshotAdapter.TryCreate(facts,trigger,Limits)!;
  Assert.Equal(10,view.SourceOrdinal);
  var snapshot=EsDailySnapshotCapture.Capture(trigger,view,Limits)[0];
  Assert.Equal("7ff8000000000042",snapshot.DcIndicators.Value!.Ema20.Value!.BitsHex);
  Assert.Equal(EsDailyFieldStatus.NotCaptured,snapshot.MorningBull.Value!.Wave.Value!.FirstExtension.Status);
  var complete=facts with{BullWave=facts.BullWave! with{DcSourceTuple=new(9,90,5999m),SourceFactsCompleteSinceDc=true}};
  var completeView=EsDailyRetainedFactsSnapshotAdapter.TryCreate(complete,trigger,Limits)!;
  var observed=EsDailySnapshotCapture.Capture(trigger,completeView,Limits)[0].MorningBull.Value!.Wave.Value!.FirstExtension;
  Assert.Equal(EsDailyFieldStatus.NotObserved,observed.Status);Assert.NotNull(observed.KnownThroughWatermark);
  foreach(var proof in new bool?[]{null,false}){
   var unavailable=complete with{BullWave=complete.BullWave! with{SourceFactsCompleteSinceDc=proof}};
   var incompleteView=EsDailyRetainedFactsSnapshotAdapter.TryCreate(unavailable,trigger,Limits)!;
   Assert.Equal(EsDailyFieldStatus.NotCaptured,EsDailySnapshotCapture.Capture(trigger,incompleteView,Limits)[0].MorningBull.Value!.Wave.Value!.FirstExtension.Status);
  }
  Assert.Null(EsDailyRetainedFactsSnapshotAdapter.TryCreate(facts with{AvailableNs=0},trigger,Limits));
  Assert.Null(EsDailyRetainedFactsSnapshotAdapter.TryCreate(facts with{Frame=frame with{OriginalSourceOrdinal=null}},trigger,Limits));
 }
}
