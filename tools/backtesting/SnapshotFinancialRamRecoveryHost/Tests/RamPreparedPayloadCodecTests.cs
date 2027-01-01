using System.Text.Json;
using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class RamPreparedPayloadCodecTests
{
 [Theory]
 [InlineData(true)]
 [InlineData(false)]
 public void Pinned_saved_payload_reads_string_and_numeric_enums_before_any_broker_access(bool named)
 {
  var bytes=Fixture(named?(object)"SyntheticControlled":0,named?(object)"Book":1);
  WithPinned(bytes,pin=>{
   var value=RamRetainedRecoveryRuntime.ReadPreparedPayload(pin);
   Assert.Equal(BacktestingPreparedSourceClassification.SyntheticControlled,value.Classification);
   Assert.Equal(new DateOnly(2026,11,4),value.SessionDate);
   var row=Assert.Single(value.ReplayRecords);Assert.Equal(BacktestingPreparedReplayKind.Book,row.Kind);
   Assert.Equal(12,row.Ordinal);Assert.Equal(44123,row.OriginalSequence);Assert.Equal(1001,row.EventNs);Assert.Equal(1003,row.AvailableNs);
  });
 }
 [Fact]
 public void Unrecognized_source_classification_remains_rejected()
  =>WithPinned(Fixture("unknown-source","Book"),pin=>Assert.Throws<JsonException>(()=>RamRetainedRecoveryRuntime.ReadPreparedPayload(pin)));
 static byte[] Fixture(object classification,object kind)=>JsonSerializer.SerializeToUtf8Bytes(new{
  Version=1,SessionDate="2026-11-04",Classification=classification,
  Calendar=new{TimeZone="America/New_York",SessionOpenNs=1000,SessionCloseNs=2000,IsShortSession=false},
  Instruments=Array.Empty<object>(),PriorHistory=Array.Empty<object>(),IndicatorPublications=Array.Empty<object>(),ParameterValues=Array.Empty<object>(),StrategyBindings=Array.Empty<object>(),
  ReplayRecords=new[]{new{Ordinal=12,OriginalSequence=44123,EventNs=1001,ReceiveNs=1002,AvailableNs=1003,InstrumentId=7,Kind=kind,
   Bids=Array.Empty<object>(),Asks=Array.Empty<object>(),Provenance=new{SourceId="SavedSource",SourceSha256=new string('a',64),ProducerVersion="v1",AvailabilityModeled=true,AvailabilityModel="event+delay"}}},
  InitialSeed=new{Kind="SavedPrefix",AvailableNs=1000,CompletedIndicators=Array.Empty<object>()},FaultInputs=Array.Empty<object>(),StrategyTemplates=Array.Empty<object>()});
 static void WithPinned(byte[] bytes,Action<WorkerPinnedFile> check)
 {
  var path=Path.Combine(Path.GetTempPath(),"ifm-recovery-payload-codec-"+Guid.NewGuid().ToString("N")+".json");
  File.WriteAllBytes(path,bytes);try{check(new(path,bytes.LongLength,WorkerV2Files.Hash(bytes)));}finally{File.Delete(path);}
 }
}
