using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class TypedFactOnlyNativeSourceTests
{
 static readonly DateOnly Day=new(2026,11,4);static readonly DateTime At=new(2026,11,4,14,29,0,DateTimeKind.Utc);
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>At.AddHours(4);}
 static GenerateFuturesItiSignalCommand Source(Guid epoch,int ordinal,decimal price,DateTime at)
 {
  var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,1234,epoch,ordinal,ordinal,at,at);
  var obs=new EsMorningFrozenObservation{SourceId=Guid.NewGuid(),EventTimestampNanoseconds=(at.Ticks-DateTime.UnixEpoch.Ticks)*100,Size=1,ContractVerified=true,TradeUsable=true,EmaObservationId=Guid.NewGuid(),Ema20=6000,Ema50=6010,Ema200=6020,EmaBarEndUtc=at.AddMinutes(-5),EmaPublishedAtUtc=at.AddMinutes(-5).AddSeconds(1)};
  var atr=new DailyItiAtrThreshold("ES20261218",10,at.AddMinutes(-5),at.AddMinutes(-5).AddSeconds(1),ordinal);
  return new("ES20261218",Day,TimeFrameType.Daily,at,(double)price,0){SourceCursor=cursor,InputsFrozen=true,VerifiedEpochStart=ordinal==1,CommandId=EsDailyNativeCommandFactory.SourceIdentity("ES20261218",Day,cursor),Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,GenerateFuturesItiSignalCommand.Actor,GenerateFuturesItiSignalCommand.Verb,new FuturesItiSignalEntityId("ES20261218",Day,TimeFrameType.Daily).Format()),EsDailyInputs=new(obs,atr,Day)};
 }
 static GenerateFuturesItiSignalCommand[] Inputs(Guid epoch)=>[Source(epoch,1,6000,At),Source(epoch,2,6000,At.AddMinutes(1)),Source(epoch,3,5985,At.AddHours(3)),Source(epoch,4,6000,At.AddHours(3).AddSeconds(1)),Source(epoch,5,6001.5m,At.AddHours(3).AddSeconds(2)),Source(epoch,6,6002.5m,At.AddHours(3).AddSeconds(3))];
 static EsDailySnapshotCaptureTrigger Trigger(EsDailyFactOnlyNativePublication p)=>new("Qualified.SourceOnly","NoFinancialOwner",Guid.NewGuid(),p.Facts.SourceEpoch.ToString("D"),p.Facts.Frame.OriginalSourceOrdinal,p.Facts.Frame.EventNs,p.Facts.AvailableNs,p.Facts.AvailableNs,p.Facts.AvailableNs);
 [Fact] public async Task Typed_intake_and_runtime_capture_preserve_source_without_canonical_serialization_or_hash_claims()
 {
  var epoch=Guid.NewGuid();var input=Inputs(epoch);var memory=new EsDailyFactOnlyNativeMemory(16);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true);
  using(EsDailyRuntimeHotPathScope.Enter())await owner.ConsumeAsync(input,default);
  Assert.Equal(0,owner.SourceFailures);Assert.Equal(0,owner.AcceptedDecisions);Assert.True(memory.TryRead(epoch,5,out var p));Assert.Empty(p!.OriginalInputSha256);Assert.Empty(p.ProfileSha256);Assert.NotNull(p.OriginalSource);Assert.True(EsDailyOriginalSourceIdentity.Same(input[4],p.OriginalSource!));
  EsDailySnapshotSourceView? view;using(EsDailyRuntimeHotPathScope.Enter())view=memory.ReadRuntime(Trigger(p));
  Assert.NotNull(view);Assert.All(view!.Targets.Values,s=>Assert.Null(s.SnapshotHash));var milestone=p.MilestoneObservation!;Assert.Contains("ProducerCoordinates.v2",milestone.TechnicalIdentity);Assert.Equal(5,milestone.OriginalRow);Assert.NotEqual(Guid.Empty,milestone.TriggerId);
  var extension=view.Targets[EsDailyStrategyCode.MorningBull].Extensions[EsDailyNativeMilestonePublication.Version];Assert.IsType<EsDailyCanonicalValue.Map>(extension);
  Assert.NotNull(view.Targets[EsDailyStrategyCode.MorningBull].MorningBull.Value!.Features.Value);Assert.False(view.Targets[EsDailyStrategyCode.MorningBull].DcIndicators.Value!.Warm.Status==EsDailyFieldStatus.Present);
 }
 [Fact] public async Task Typed_and_legacy_paths_produce_identical_native_strategy_facts()
 {
  var epoch=Guid.NewGuid();var inputs=Inputs(epoch);var typed=new EsDailyFactOnlyNativeMemory();var legacy=new EsDailyFactOnlyNativeMemory();
  await new EsDailyFactOnlyNativeIntake(typed,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true).ConsumeAsync(inputs,default);
  await new EsDailyFactOnlyNativeIntake(legacy,new CmeFuturesMarketSessionCalendar(),new Clock()).ConsumeAsync(inputs,default);
  Assert.True(typed.TryRead(epoch,6,out var t));Assert.True(legacy.TryRead(epoch,6,out var l));Assert.Equal(l!.Facts,t!.Facts);Assert.NotEqual(l.MilestoneObservation!.TriggerId,t.MilestoneObservation!.TriggerId);
  var trigger=Trigger(t);var a=legacy.Read(trigger,new(128,4*1024*1024,100000),null)!;var b=typed.ReadRuntime(trigger)!;
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>()){
   var expected=a.Targets[code];var actual=b.Targets[code];Assert.Equal(expected.DcIndicators,actual.DcIndicators);
   Assert.Equal(expected.MorningBull.Value?.Wave,actual.MorningBull.Value?.Wave);Assert.Equal(expected.MorningBull.Value?.Features,actual.MorningBull.Value?.Features);
   Assert.Equal(expected.MorningBear,actual.MorningBear);Assert.Equal(expected.AfternoonBullFade.Value?.Wave,actual.AfternoonBullFade.Value?.Wave);Assert.Equal(expected.AfternoonBearExtension.Value?.Wave,actual.AfternoonBearExtension.Value?.Wave);
   Assert.Equal(expected.MorningBull.Value?.Pressure.Value?.Efficiency,actual.MorningBull.Value?.Pressure.Value?.Efficiency);Assert.Equal(expected.MorningBull.Value?.Pressure.Value?.Activity,actual.MorningBull.Value?.Pressure.Value?.Activity);
  }
 }
 [Fact] public void Original_source_identity_strips_local_capabilities_and_compares_all_producer_evidence()
 {
  var a=Inputs(Guid.NewGuid())[4] with{ResidentAdmission=new object(),JournalPayload=new byte[1024],JournalSequence=99,ResidentBatch=new GenerateFuturesItiSignalCommand[64]};var copy=EsDailyOriginalSourceIdentity.Capture(a);
  Assert.Null(copy.ResidentAdmission);Assert.Null(copy.JournalPayload);Assert.Null(copy.ResidentBatch);Assert.Equal(0,copy.JournalSequence);Assert.True(EsDailyOriginalSourceIdentity.Same(a,copy));
  Assert.False(EsDailyOriginalSourceIdentity.Same(a,copy with{SourceEventId=Guid.NewGuid()}));Assert.False(EsDailyOriginalSourceIdentity.Same(a,copy with{VixFuturesPrice=1}));
  var altered=a.EsDailyInputs! with{Observation=a.EsDailyInputs!.Observation with{EmaBarEndUtc=DateTime.SpecifyKind(a.EsDailyInputs.Observation.EmaBarEndUtc!.Value,DateTimeKind.Unspecified)}};
  Assert.False(EsDailyOriginalSourceIdentity.Same(a,copy with{EsDailyInputs=altered}));Assert.True(EsDailyOriginalSourceIdentity.Same(a,copy with{StrategyDelivery=FuturesItiDeliveryOrigin.OperationalRecovery}));
 }
 [Fact] public async Task Changed_duplicate_original_input_is_quarantined_without_hashing()
 {
  var epoch=Guid.NewGuid();var inputs=Inputs(epoch);var memory=new EsDailyFactOnlyNativeMemory();var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true);
  await owner.ConsumeAsync(inputs,default);await owner.ConsumeAsync([inputs[5] with{ResidentAdmission=new object()}],default);Assert.True(memory.TryRead(epoch,6,out _));
  await owner.ConsumeAsync([inputs[5] with{SourceEventId=Guid.NewGuid()}],default);Assert.True(memory.IsConflict(epoch,6));Assert.Null(memory.ReadRuntime(new("Qualified.SourceOnly","NoFinancialOwner",Guid.NewGuid(),epoch.ToString("D"),6,1,1)));
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task Fixed_price_Bear_bootstraps_without_Bull_ATR_while_Bull_remains_uninitialized(bool staleAtr)
 {
  var epoch=Guid.NewGuid();var input=new[]{Source(epoch,1,6000,At),Source(epoch,2,5985,At.AddMinutes(1)),Source(epoch,3,5982.5m,At.AddMinutes(2))};
  for(var i=0;i<input.Length;i++){
   var frozen=input[i].EsDailyInputs!;
   input[i]=staleAtr?input[i] with{EsDailyInputs=frozen with{Atr=frozen.Atr with{ObservedAtUtc=At.AddHours(-1),CalculatedAtUtc=At.AddHours(-1).AddSeconds(1)}}}:input[i] with{EsDailyInputs=null,MorningObservation=frozen.Observation,DailyAtr=null};
  }
  var memory=new EsDailyFactOnlyNativeMemory();var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true);
  await owner.ConsumeAsync(input,default);Assert.Equal(0,owner.SourceFailures);Assert.True(memory.TryRead(epoch,3,out var publication));Assert.Null(publication!.Facts.BullWave);Assert.NotNull(publication.Facts.BearWave);Assert.Equal(15,publication.Facts.BearWave!.Threshold);Assert.Equal(-1,publication.Facts.BearWave.Direction);Assert.Equal(3,publication.Facts.BearWave.First15Crossing!.Ordinal);Assert.Equal(0,owner.AcceptedDecisions);
 }
 sealed class CapturedIngress:IEsDailySnapshotIngress
 {
  public EsDailySnapshotIngressRequest? Request;
  public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default){Request=request;return ValueTask.FromResult(new EsDailySnapshotIngressReceipt("Captured",0,0));}
 }
 [Fact] public async Task Live_completion_binds_opaque_producer_identity_and_exact_raw_nanoseconds_and_rejects_tampering()
 {
  var epoch=Guid.NewGuid();var inputs=Inputs(epoch);var source=inputs[5];var original=source.EsDailyInputs!;
  source=source with{CommandId=Guid.NewGuid(),StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,EsDailyInputs=original with{Observation=original.Observation with{EventTimestampNanoseconds=original.Observation.EventTimestampNanoseconds+37}}};inputs[5]=source;
  var memory=new EsDailyFactOnlyNativeMemory();var clock=new Clock();await new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),clock,typedRuntime:true).ConsumeAsync(inputs,default);Assert.True(memory.TryRead(epoch,6,out var publication));
  var sink=new CapturedIngress();var ingress=new EsDailyLiveSnapshotIngress(sink,clock,"Qualified.SourceOnly","OpaqueProducer",memory);var now=clock.GetUtcNow().UtcDateTime;
  var completion=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=source.CommandId,EntityId=source.EntityId,CreatedOn=now,ReceivedOn=now,GeneratedOnUtc=now,EventSource="Controlled.ActualProducerIdentity",StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,SourceCursor=source.SourceCursor};
  Assert.Equal("Captured",(await ingress.ReceiveAsync(completion)).Disposition);Assert.Equal(publication!.Facts.Frame.EventNs,sink.Request!.Trigger.EventNs);Assert.Equal(epoch.ToString("D"),sink.Request.Trigger.SourceEpoch);Assert.Equal(6,sink.Request.Trigger.SourceOrdinal);
  foreach(var invalid in new[]{completion with{CommandId=Guid.NewGuid()},completion with{SourceCursor=source.SourceCursor! with{SourceSequence=source.SourceCursor.SourceSequence+1}}})
  {
   await ingress.ReceiveAsync(invalid);Assert.Null(sink.Request!.Trigger.EventNs);Assert.Null(sink.Request.Trigger.SourceEpoch);Assert.Null(sink.Request.Trigger.SourceOrdinal);Assert.Contains("RetainedOriginalSourceConflict",sink.Request.Trigger.TriggerFacts!.RawDiagnostic);
  }
 }
 [Theory][InlineData(9000)][InlineData(13000)][InlineData(15000)][InlineData(17000)]public void Runtime_market_read_matches_legacy_asof_and_generation_fencing_without_sorting(long offset)
 {
  var memory=new EsDailySnapshotMarketMemory(16);const long basis=1000000000000;
  var price=MarketSourcePublicationTests.Price(basis+15000,6001,"B") with{HealthObserved=false};
  memory.Observe(price);memory.Observe(MarketSourcePublicationTests.Price(basis+12000,6000,"A"));memory.Observe(MarketSourcePublicationTests.Price(basis+10000,5999,"B"));memory.Observe(MarketSourcePublicationTests.Price(basis+16000,0,"B") with{CurrentPrice=null,HealthObserved=false});
  var trigger=new EsDailySnapshotCaptureTrigger("Qualified.SourceOnly","Market",Guid.NewGuid(),KnowledgeCutNs:basis+offset);
  var expected=memory.Read(trigger,"ES20261218",Day,basis+offset);EsDailySnapshotAuxiliaryPublication? actual;using(EsDailyRuntimeHotPathScope.Enter())actual=memory.ReadRuntime(trigger,"ES20261218",Day,basis+offset);
  Assert.Equal(expected is null,actual is null);if(expected is not null){Assert.Equal(expected.AvailableNs,actual!.AvailableNs);Assert.Equal(expected.Targets[EsDailyStrategyCode.MorningBull].Market,actual.Targets[EsDailyStrategyCode.MorningBull].Market);}
 }
}
