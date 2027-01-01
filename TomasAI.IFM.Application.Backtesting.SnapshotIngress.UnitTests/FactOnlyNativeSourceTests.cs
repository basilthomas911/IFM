using MessagePack;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class FactOnlyNativeSourceTests
{
 static readonly DateOnly Day=new(2026,11,4);static readonly DateTime At=new(2026,11,4,14,29,0,DateTimeKind.Utc);
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 sealed class Clock:TimeProvider{public DateTime Now=At.AddHours(4);public override DateTimeOffset GetUtcNow()=>Now;}
 static GenerateFuturesItiSignalCommand Source(Guid epoch,int ordinal,decimal price,DateTime at,bool missingIndicators=false){
  var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,1234,epoch,ordinal,ordinal,at,at);var obs=new EsMorningFrozenObservation{SourceId=Guid.NewGuid(),EventTimestampNanoseconds=(at.Ticks-DateTime.UnixEpoch.Ticks)*100,Size=1,ContractVerified=true,TradeUsable=true,EmaObservationId=Guid.NewGuid(),Ema20=missingIndicators?null:6000,Ema50=missingIndicators?null:6010,Ema200=missingIndicators?null:6020,EmaBarEndUtc=at.AddMinutes(-5),EmaPublishedAtUtc=at.AddMinutes(-5).AddSeconds(1)};
  var atr=new DailyItiAtrThreshold("ES20261218",10,at.AddMinutes(-5),at.AddMinutes(-5).AddSeconds(1),ordinal);
  return new("ES20261218",Day,TimeFrameType.Daily,at,(double)price,0){SourceCursor=cursor,InputsFrozen=true,VerifiedEpochStart=ordinal==1,CommandId=EsDailyNativeCommandFactory.SourceIdentity("ES20261218",Day,cursor),Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,GenerateFuturesItiSignalCommand.Actor,GenerateFuturesItiSignalCommand.Verb,new FuturesItiSignalEntityId("ES20261218",Day,TimeFrameType.Daily).Format()),EsDailyInputs=new(obs,atr,Day)};
 }
 static GenerateFuturesItiSignalCommand[] Inputs(Guid epoch)=>[Source(epoch,1,6000,At),Source(epoch,2,6000,At.AddMinutes(1)),Source(epoch,3,5985,At.AddHours(3)),Source(epoch,4,6000,At.AddHours(3).AddSeconds(1)),Source(epoch,5,6001.5m,At.AddHours(3).AddSeconds(2))];
 [Theory][InlineData(false)][InlineData(true)]public async Task MissingOrDisabledStrategyConfigurationStillRetainsWeakOutOfWindowDcAndFeaturesWithoutAcceptedDecisions(bool disabled){
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(16);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock());var inputs=Inputs(epoch);var original=inputs.Select(s=>MessagePackSerializer.Serialize(s)).ToArray();
  await owner.ConsumeAsync(inputs,default);Assert.Equal(0,owner.SourceFailures);Assert.Equal(0,owner.AcceptedDecisions);Assert.Equal(5,memory.Count);Assert.True(memory.TryRead(epoch,5,out var publication));
  var bull=publication!.Facts.BullWave!;Assert.False(bull.StrongEmaAtDc);Assert.NotNull(bull.GuardInput);Assert.NotNull(bull.First15Crossing);Assert.Equal(5,bull.First15Crossing!.Ordinal);Assert.NotNull(publication.BullDcObservationId);Assert.Equal(Guid.Empty,bull.Indicators.EmaEventId);
  for(var i=0;i<inputs.Length;i++)Assert.Equal(original[i],MessagePackSerializer.Serialize(inputs[i]));
  var trigger=new EsDailySnapshotCaptureTrigger("ControlledFactOnly","NoFinancialRoot",Guid.NewGuid(),epoch.ToString("D"),5,publication.Facts.Frame.EventNs,publication.Facts.AvailableNs,publication.Facts.AvailableNs,publication.Facts.AvailableNs);
  var reader=new EsDailyRetainedSnapshotSourceReader(new EsDailySourceFactStore(4),Limits,null,memory);var view=reader.Read(trigger);Assert.NotNull(view);
  if(disabled)view=view! with{Targets=view.Targets.ToImmutableDictionary(p=>p.Key,p=>p.Value with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})})};
  var snapshots=EsDailySnapshotCapture.Capture(trigger,view,Limits);Assert.Equal(4,snapshots.Length);Assert.All(snapshots,s=>{if(disabled)Assert.False(s.Configuration.Value!.Enabled.Value!.Value);else Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,s.Configuration.Status);});Assert.NotNull(snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).MorningBull.Value!.Features.Value);
 }
 [Fact]public async Task ChangedDuplicateIsQuarantinedWithoutThrowingOrRewritingOriginalFacts(){
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(8);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock());var input=Inputs(epoch);await owner.ConsumeAsync(input,default);await owner.ConsumeAsync([input[^1]],default);Assert.True(memory.TryRead(epoch,5,out _));
  await owner.ConsumeAsync([input[^1] with{FuturesPrice=6002}],default);Assert.True(memory.IsConflict(epoch,5));Assert.False(memory.TryRead(epoch,5,out _));Assert.Equal(0,owner.AcceptedDecisions);
 }
 [Fact]public async Task MissingNumericSourceAndSkippedOriginalRowsRemainExplicitAndCannotBackfillLatest(){
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(2);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock());
  await owner.ConsumeAsync([Source(epoch,1,6000,At,true),Source(epoch,3,5985,At.AddHours(1)),Source(epoch,4,6000,At.AddHours(1).AddSeconds(1))],default);
  Assert.Equal(0,owner.SourceFailures);Assert.False(memory.TryRead(epoch,1,out _));Assert.True(memory.TryRead(epoch,4,out var last));Assert.False(last!.OriginalPrefixComplete);Assert.Null(last.Facts.BullWave?.GuardInput);Assert.Equal(0,owner.AcceptedDecisions);
 }
 [Fact]public void FinancialCompatibilityStoreCannotFillAnAbsentFactOnlyView(){
  var reader=new EsDailyRetainedSnapshotSourceReader(new EsDailySourceFactStore(1),Limits,null,new EsDailyFactOnlyNativeMemory(1));Assert.Null(reader.Read(new("Controlled","scope",Guid.NewGuid(),Guid.NewGuid().ToString("D"),1,1,1)));
 }
 [Fact]public async Task Fixed15BearClockUsesOnlyPriceAndRetainsMissingIndicatorProof(){
  // The supported typed source owns independent causal Bull and fixed-price Bear clocks.
  // The preserved legacy default's shared ATR bootstrap remains a recorded baseline limitation.
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(8);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true);
  GenerateFuturesItiSignalCommand Missing(int ordinal,decimal price){var s=Source(epoch,ordinal,price,At.AddMinutes(ordinal-1),true);return s with{MorningObservation=s.EsDailyInputs!.Observation,EsDailyInputs=null,DailyAtr=null};}
  await owner.ConsumeAsync([Missing(1,6000),Missing(2,5985),Missing(3,5982.5m)],default);Assert.Equal(0,owner.SourceFailures);Assert.True(memory.TryRead(epoch,3,out var publication));Assert.Null(publication!.Facts.BullWave);var bear=publication.Facts.BearWave;Assert.NotNull(bear);Assert.Equal(15,bear.Threshold);Assert.Equal(-1,bear.Direction);Assert.Equal(3,bear.First15Crossing!.Ordinal);Assert.Equal(Guid.Empty,bear.Indicators.EmaEventId);Assert.Null(publication.BearDcAtrSequence);Assert.Equal(0,owner.AcceptedDecisions);
 }
 [Fact]public async Task OriginalOrdinalGapStartsPressureCoverageFromPostGapObservedSecondsOnly(){
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(8);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock());
  await owner.ConsumeAsync([Source(epoch,1,6000,At),Source(epoch,2,6001,At.AddSeconds(1))],default);Assert.True(memory.TryRead(epoch,2,out var before));Assert.NotNull(before!.PressureFacts);
  var afterGap=At.AddHours(1);await owner.ConsumeAsync([Source(epoch,4,6002,afterGap),Source(epoch,5,6003,afterGap.AddSeconds(1))],default);Assert.True(memory.TryRead(epoch,5,out var after));var pressure=after!.PressureFacts;Assert.NotNull(pressure);Assert.True(pressure.FirstSourceEndNs>=(afterGap.Ticks-DateTime.UnixEpoch.Ticks)*100);Assert.Equal(0,pressure.BaselineCoverageSeconds);Assert.Equal(0,owner.SourceFailures);
 }
 sealed class Financial:IEsDailyOrderedSourceConsumer{
  public readonly TaskCompletionSource Completion=new(TaskCreationOptions.RunContinuationsAsynchronously);public IReadOnlyList<GenerateFuturesItiSignalCommand>? Received;public CancellationToken Token;
  public ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token){Received=sources;Token=token;return new(Completion.Task);}
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task SlowOrFailedFinancialAppendCannotDelayFactPublicationAndRetainsItsOwnOutcome(bool fail){
  var epoch=Guid.NewGuid();var memory=new EsDailyFactOnlyNativeMemory(8);var owner=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock());var financial=new Financial();var composite=new EsDailyCompositeOrderedSourceConsumer(owner,financial);var sources=Inputs(epoch);
  using var cancellation=new CancellationTokenSource();var delivery=composite.ConsumeAsync(sources,cancellation.Token).AsTask();Assert.False(delivery.IsCompleted);Assert.Equal(5,memory.Count);Assert.Same(sources,financial.Received);Assert.Equal(cancellation.Token,financial.Token);
  if(fail){var original=new IOException("Controlled durable append failed");financial.Completion.SetException(original);Assert.Same(original,await Assert.ThrowsAsync<IOException>(()=>delivery));}else{financial.Completion.SetResult();await delivery;}
  Assert.Equal(5,memory.Count);Assert.Equal(0,owner.AcceptedDecisions);
 }
}




