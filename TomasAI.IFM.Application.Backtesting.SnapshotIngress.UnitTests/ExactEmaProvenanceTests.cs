using MessagePack;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using static SnapshotAdapterFixture;
public sealed class ExactEmaProvenanceTests
{
 static readonly Guid Event=Guid.Parse("fbb909a5-288b-4f55-b3aa-a12e2e117fcc"),Epoch=Guid.Parse("80ab7769-3d4a-416e-a0d8-2d1d6fd838c0"),Observation=Guid.Parse("d16f8bb5-29a5-4ff4-bdc7-a60004721ceb");
 sealed class Clock:TimeProvider{public long Ns=At;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddTicks(Ns/100);}
 static FuturesEmaSignalGeneratedEvent Ema()=>new(){Id=Event,EventId=73,ReceivedOn=DateTime.UnixEpoch.AddTicks((At-1000)/100),FuturesEmaSignal=new(){IsWarm=true,Ema20=6001m,Ema50=6000m,Ema200=5999m,Metadata=new(){SchemaVersion=1,CalculationVersion="ControlledOriginalEma.v1",IsValid=true,SourceSequence=47,ContractId="ES20261218",ValueDate=new(2026,11,4),ObservationId=new(Observation),CalculatedAtUtc=DateTimeOffset.UnixEpoch.AddTicks((At-179_900_000_000)/100),MarketDataAsOfUtc=DateTimeOffset.UnixEpoch.AddTicks((At-180_000_000_100)/100)}},Observation=new(){IntervalEndUtc=DateTimeOffset.UnixEpoch.AddTicks((At-180_000_000_000)/100)}};
 static EsDailyIndicatorEvidence Evidence()=>new(){EmaEventId=Event,EmaEventLogId=73,Ema20=6001,Ema50=6000,Ema200=5999,Atr14=10,BarEndNs=At-180_000_000_000,PublishedNs=At-10000};
 static EsDailySnapshotCaptureTrigger Trigger()=>new("EmaSourceComponent","ES.Daily",Guid.NewGuid(),Epoch.ToString("D"),10,At,At,SignalCreatedNs:At);
 static EsDailyWaveCheckpoint Wave()=>new(){Direction=1,DcOrdinal=1,DcNs=At-60_000_000_000,DcPrice=6000m,Threshold=10,RthDc=true,DcSourceTuple=new(1,At-60_000_000_000,6000),Indicators=Evidence(),GuardInput=new(.8,.5,.1,0),First15DownsideT=.1,SourceFactsCompleteSinceDc=true};
 static EsDailyField<EsDailyIndicatorFacts> Raw()=>P(new EsDailyIndicatorFacts{Ema20=F(6001),Ema50=F(6000),Ema200=F(5999),EmaReceipt=P(new EsDailySourceReceipt{EventId=P(Event.ToString("D")),LogId=N(73,"eventLogId")})});
 [Fact]public void ActualProjectorFactEnrichesOriginalDcWithoutChangingNativeSerializedBytes()
 {
  var memory=new EsDailyEmaProvenanceMemory(8);FuturesEmaSourcePublication.Publish(Ema(),[memory],new Clock());var store=new EsDailySourceFactStore(4);var frame=new EsDailySourceFrame(10,At,6002.5m,1,Evidence()){OriginalSourceOrdinal=10};var before=MessagePackSerializer.Serialize(frame);store.Record(Epoch,frame,Wave(),null,availableNs:At-1000);
  var view=new EsDailyRetainedSnapshotSourceReader(store,Limits,memory).Read(Trigger())!;var bull=view.Targets[EsDailyStrategyCode.MorningBull];Assert.True(bull.DcIndicators.Value!.Warm.Value!.Value);Assert.True(bull.DcIndicators.Value.Valid.Value!.Value);Assert.Equal(BitConverter.DoubleToUInt64Bits(6001d).ToString("x16"),bull.DcIndicators.Value.Ema20.Value!.BitsHex);Assert.Equal(At,view.AvailableNs);Assert.Equal(before,MessagePackSerializer.Serialize(frame));
  Assert.Equal(EsDailyNativeClockIdentity.Bull,bull.MorningBull.Value!.Wave.Value!.ClockId.Value);Assert.Equal(BitConverter.DoubleToUInt64Bits(.8d).ToString("x16"),bull.MorningBull.Value.Features.Value!.AtrRatio.Value!.BitsHex);Assert.Equal(BitConverter.DoubleToUInt64Bits(.1d).ToString("x16"),bull.MorningBull.Value.Features.Value.First15DownsideT.Value!.BitsHex);Assert.Equal(EsDailyFieldStatus.NotCaptured,bull.MorningBull.Value.Features.Value.PrecedingDownDc.Status);
  Assert.Equal("6001",memory.ReadObservation("ES20261218",new(2026,11,4),Observation,At).Value!.Ema20.Value!.ExactText);
 }
 [Fact]public async Task ColdReceiptReadOccursOutsideCaptureAndCannotRetroactivelyFillEarlierCut()
 {
  var memory=new EsDailyEmaProvenanceMemory(8);var original=Raw();Assert.Equal(EsDailyFieldStatus.NotCaptured,memory.Enrich(original,At).Value!.Warm.Status);var calls=0;var clock=new Clock{Ns=At+10000};using var services=new ServiceCollection().BuildServiceProvider();var owner=new EsDailyEmaProvenanceOwner(services,memory,clock,NullLogger<EsDailyEmaProvenanceOwner>.Instance);
  Assert.Equal(0,calls);await owner.RefreshRequestedAsync((id,token)=>{calls++;Assert.Equal(73,id);return Task.FromResult<EsDailyExactEmaReceipt?>(new(Ema(),73));},default);Assert.Equal(1,calls);Assert.Equal(EsDailyFieldStatus.NotCaptured,memory.Enrich(original,At).Value!.Warm.Status);Assert.True(memory.Enrich(original,At+10000).Value!.Warm.Value!.Value);Assert.Equal("ColdExactReceiptRead",memory.Enrich(original,At+10000).Value!.EmaReceipt.Value!.SourceId.Value);
 }
 [Fact]public void LegacyUnknownFlagsAndUnreadyFactsNeverBecomeTrueByDefault(){var source=Ema();var memory=new EsDailyEmaProvenanceMemory(4);FuturesEmaSourcePublication.Publish(source with{FuturesEmaSignal=source.FuturesEmaSignal with{Metadata=source.FuturesEmaSignal.Metadata with{SchemaVersion=0}}},[memory],new Clock());Assert.Equal(EsDailyFieldStatus.NotCaptured,memory.Enrich(Raw(),At).Value!.Warm.Status);memory=new(4);FuturesEmaSourcePublication.Publish(source with{FuturesEmaSignal=source.FuturesEmaSignal with{IsWarm=false,Metadata=source.FuturesEmaSignal.Metadata with{IsValid=false}}},[memory],new Clock());var current=memory.Enrich(Raw(),At).Value!;Assert.False(current.Warm.Value!.Value);Assert.False(current.Valid.Value!.Value);}
 [Fact]public void DifferentEventLatestHeadCannotFillDcAndConflictingExactEventBecomesFault(){var memory=new EsDailyEmaProvenanceMemory(8);var source=Ema();FuturesEmaSourcePublication.Publish(source with{Id=Guid.NewGuid()},[memory],new Clock());Assert.Equal(EsDailyFieldStatus.NotCaptured,memory.Enrich(Raw(),At).Value!.Warm.Status);FuturesEmaSourcePublication.Publish(source,[memory],new Clock());FuturesEmaSourcePublication.Publish(source with{FuturesEmaSignal=source.FuturesEmaSignal with{IsWarm=false}},[memory],new Clock());Assert.Equal(EsDailyFieldStatus.SourceFault,memory.Enrich(Raw(),At).Status);}
 [Fact]public void MissingDataOnlySchedulesBoundedColdRetriesNeverAnExecutableStrategy(){var memory=new EsDailyEmaProvenanceMemory(2);for(var i=0;i<100;i++)memory.Enrich(Raw(),At);var now=DateTimeOffset.UnixEpoch.AddTicks(At/100);Assert.Single(memory.TakeReady(now));Assert.Empty(memory.TakeReady(now));Assert.Single(memory.TakeReady(now.AddSeconds(30)));Assert.Single(memory.TakeReady(now.AddSeconds(60)));Assert.Empty(memory.TakeReady(now.AddSeconds(90)));memory.Enrich(Raw(),At);Assert.Empty(memory.TakeReady(now.AddSeconds(120)));}
}
