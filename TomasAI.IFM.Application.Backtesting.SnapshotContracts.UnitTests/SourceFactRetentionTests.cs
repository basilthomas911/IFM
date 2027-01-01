using System.Buffers;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class SourceFactRetentionTests
{
 static EsDailySourceFrame Frame(long n, decimal price)=>new(n,n*1000,price,1,new(){Ema20=BitConverter.UInt64BitsToDouble(0x8000000000000000)});
 static EsDailyWaveCheckpoint Wave(int direction=1)=>new(){DcOrdinal=10,DcNs=10000,DcPrice=6000,Direction=direction,Threshold=10,SourceFactsCompleteSinceDc=true};
 [Fact] public void FirstFactsHaveNoEligibilityPrerequisiteAndNeverMoveForward()
 {
  var wave=Wave();Assert.Null(EsDailyWaveSourceFacts.Observe(wave,Frame(10,6010)).First15Crossing);
  wave=EsDailyWaveSourceFacts.Observe(wave,Frame(11,6002.5m));Assert.Equal(11,wave.First15Crossing!.Ordinal);Assert.Equal(11,wave.First25Crossing!.Ordinal);Assert.Null(wave.FirstHalfCrossing);
  wave=EsDailyWaveSourceFacts.Observe(wave,Frame(12,6005));Assert.Equal(11,wave.First15Crossing!.Ordinal);Assert.Equal(12,wave.FirstHalfCrossing!.Ordinal);
 }
 [Fact] public void NativeOrdinalIsNotSessionOrdinal()
 {
  var wave=EsDailyWaveSourceFacts.Observe(Wave(-1) with{Threshold=15},Frame(11,5992.5m) with{OriginalSourceOrdinal=1407});
  Assert.Equal(new EsDailySourceTuple(1407,11000,5992.5m),wave.FirstHalfCrossing);
 }
 [Fact] public void DelayedReadsKeepOriginalBitsAndNeverUseLatestHeadAfterEviction()
 {
  var epoch=Guid.NewGuid();var store=new EsDailySourceFactStore(2);var frame=Frame(11,6002.5m);var wave=Wave();
  store.Record(epoch,frame,wave,null);store.Record(epoch,Frame(12,6005),wave with{MorningConsumed=true},null);
  Assert.True(store.TryGet(epoch,11,out var old));Assert.False(old!.BullWave!.MorningConsumed);Assert.Equal(0x8000000000000000UL,BitConverter.DoubleToUInt64Bits(old.Frame.Indicators.Ema20));
  Assert.False(store.TryGet(Guid.NewGuid(),11,out _));store.Record(epoch,Frame(13,6006),wave,null);Assert.False(store.TryGet(epoch,11,out _));
 }
 [Fact] public void DuplicateConflictsAreExplicit()
 {
  var epoch=Guid.NewGuid();var store=new EsDailySourceFactStore(2);var frame=Frame(11,6002);
  store.Record(epoch,frame,Wave(),null);store.Record(epoch,frame,Wave(),null);store.Record(epoch,frame with{Price=6003},Wave(),null);
  Assert.True(store.IsConflicted(epoch,11));Assert.False(store.TryGet(epoch,11,out _));
  store.Record(epoch,frame,Wave(),null);Assert.False(store.TryGet(epoch,11,out _));
  store.Record(epoch,Frame(12,6004),Wave(),null);store.Record(epoch,Frame(13,6005),Wave(),null);Assert.False(store.IsConflicted(epoch,11));
 }
 [Fact] public void ReplacementDoesNotMutatePriorCapture()
 {
  var epoch=Guid.NewGuid();var store=new EsDailySourceFactStore(2);var prior=Wave();store.Record(epoch,Frame(11,5990),Wave(-1) with{DcOrdinal=11},null,prior);
  Assert.True(store.TryGet(epoch,11,out var observation));Assert.Equal(11,observation!.ReplacedBullWave!.Replacement!.Ordinal);Assert.Null(prior.Replacement);
 }
 [Fact] public void LegacyOrGappedPrefixCannotClaimAFreshFirstCrossing()
 {
  foreach(var completeness in new bool?[]{null,false}){
   var wave=EsDailyWaveSourceFacts.Observe(Wave() with{SourceFactsCompleteSinceDc=completeness},Frame(11,6010));
   Assert.Null(wave.First15Crossing);Assert.Null(wave.First25Crossing);Assert.Null(wave.FirstHalfCrossing);Assert.Equal(completeness,wave.SourceFactsCompleteSinceDc);
  }
 }
 [Fact] public void NullTailExtensionsKeepExactLegacyFiveAndThirteenElementBytes()
 {
  static byte[] Legacy<T>(T value,int count){
   var full=MessagePackSerializer.Serialize(value);var reader=new MessagePackReader(full);Assert.Equal(count,reader.ReadArrayHeader());
   var output=new ArrayBufferWriter<byte>();var writer=new MessagePackWriter(output);writer.WriteArrayHeader(count);
   for(var n=0;n<count;n++)writer.WriteRaw(reader.ReadRaw());writer.Flush();return output.WrittenSpan.ToArray();
  }
  var frame=Frame(11,6000);var oldFrame=Legacy(frame,5);
  Assert.Equal(oldFrame,MessagePackSerializer.Serialize(MessagePackSerializer.Deserialize<EsDailySourceFrame>(oldFrame)));
  Assert.Equal(oldFrame,MessagePackSerializer.Serialize(frame with{OriginalSourceOrdinal=null}));
  var wave=Wave() with{SourceFactsCompleteSinceDc=null};var oldWave=Legacy(wave,13);
  Assert.Equal(oldWave,MessagePackSerializer.Serialize(MessagePackSerializer.Deserialize<EsDailyWaveCheckpoint>(oldWave)));
  Assert.Equal(oldWave,MessagePackSerializer.Serialize(wave with{DcSourceTuple=null,First15Crossing=null,First25Crossing=null,FirstHalfCrossing=null,FirstExtension=null,Replacement=null,SourceFactsCompleteSinceDc=null}));
 }
}
