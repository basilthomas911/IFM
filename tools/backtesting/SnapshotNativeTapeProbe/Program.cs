using Ifm.SnapshotNativeTape;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=5)throw new ArgumentException("DBN SP02Opening FutureScenario Clock NewOutputDirectory");
var output=Path.GetFullPath(args[4]);if(Directory.Exists(output))throw new IOException("Fresh owned output required");
if(!output.StartsWith(Path.GetFullPath(".artifacts/sp12")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Owned artifact output required");
var bytes=File.ReadAllBytes(args[0]);if(bytes.Length>1_048_576||!bytes.AsSpan(0,4).SequenceEqual("DBN\x03"u8))throw new InvalidDataException("Bounded original DBNv3 required");
var rows=NativeTapeDataContract.ReadOriginal(bytes);
var options=EsDailySnapshotJson.CreateOptions();using var fixture=JsonDocument.Parse(File.ReadAllBytes(args[1]));var snapshot=fixture.RootElement.GetProperty("snapshots")[0];
var wave=snapshot.GetProperty("morningBull").GetProperty("value").GetProperty("wave").GetProperty("value");
var threshold=double.Parse(wave.GetProperty("lockedThreshold").GetProperty("value").GetProperty("exactText").GetString()!,CultureInfo.InvariantCulture);
using var scenario=JsonDocument.Parse(File.ReadAllBytes(args[2]));
var openingOrdinal=long.Parse(snapshot.GetProperty("observationCut").GetProperty("value").GetProperty("sourceOrdinal").GetProperty("value").GetProperty("exactText").GetString()!);
var endOrdinal=scenario.RootElement.GetProperty("records").EnumerateArray().Max(r=>long.Parse(r.GetProperty("recordOrdinal").GetString()!));
foreach(var item in scenario.RootElement.GetProperty("records").EnumerateArray()){var row=rows.Single(r=>r.Ordinal==long.Parse(item.GetProperty("recordOrdinal").GetString()!));if(row.Hash!=item.GetProperty("originalRecordSha256").GetString())throw new InvalidDataException("Original scenario identity mismatch");}
var mapping=JsonSerializer.Deserialize<EsDailyClockMapping>(File.ReadAllBytes(args[3]),options)!;var clock=new SnapshotScenarioClock(mapping);clock.RequireFinancialIdentity();
var detector=new EsDailyOriginalAsymmetricDetector();FuturesItiSignalV2ReadModel? current=null;long? actualDcOrdinal=null;byte[]? checkpoint=null;
var transitions=new List<object>();var continuation=new List<NativeTapeRow>();var extensionOrdinals=new List<long>();var codecChecks=0;var clockChecks=0;
foreach(var row in rows.Where(r=>r.Ordinal<=endOrdinal)){
 var receipt=clock.Advance(row.ReceiveNs,row.Ordinal);if(receipt.ScenarioNs!=row.ReceiveNs)throw new InvalidDataException("Virtual identity clock mismatch");clockChecks++;
 if(row.Ordinal>openingOrdinal)continuation.Add(row);
 if(row.Action=="T"){
  var next=detector.Advance("ES20261218",new(2026,11,4),DateTime.UnixEpoch.AddTicks(row.EventNs/100),(double)row.TradePrice,threshold,current);
  if(next is not null){current=next;if(next.IntrinsicTimeMode==IntrinsicTimeModeType.TrendDirectionChanged&&next.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend)actualDcOrdinal=row.Ordinal;
   if(row.Ordinal>=openingOrdinal)transitions.Add(new{row.Ordinal,row.EventNs,row.Hash,next.IntrinsicTimeMode,next.IntrinsicTimeTrend,next.TrendPrice,next.TrendExtreme,next.TrendReversal,next.Threshold});
   if(row.Ordinal>openingOrdinal&&next.IntrinsicTimeMode==IntrinsicTimeModeType.TrendOvershootExtended&&next.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend)extensionOrdinals.Add(row.Ordinal);
  }
 }
 if(row.Ordinal==openingOrdinal){if(current is null)throw new InvalidDataException("Actual native opening seed absent");checkpoint=MessagePackSerializer.Serialize(current);var restored=MessagePackSerializer.Deserialize<FuturesItiSignalV2ReadModel>(checkpoint);if(!checkpoint.AsSpan().SequenceEqual(MessagePackSerializer.Serialize(restored)))throw new InvalidDataException("Checkpoint roundtrip mismatch");current=restored;codecChecks++;}
}
if(checkpoint is null)throw new InvalidDataException("Actual causal checkpoint missing");
if(continuation.Count!=endOrdinal-openingOrdinal||continuation.Select((r,i)=>r.Ordinal==openingOrdinal+i+1).Any(v=>!v))throw new InvalidDataException("Complete continuation required");
var declared=wave.GetProperty("dc").GetProperty("value");var declaredOrdinal=long.Parse(declared.GetProperty("sourceOrdinal").GetProperty("value").GetProperty("exactText").GetString()!);var declaredNs=long.Parse(declared.GetProperty("eventNs").GetProperty("value").GetProperty("exactText").GetString()!);var dc=rows.Single(r=>r.Ordinal==actualDcOrdinal);
var seedHeader=new NativeSeedHeader(NativeTapeDataContract.SeedSchema,"SyntheticControlled",Hash(bytes),"ES20261218",new(2026,11,4),openingOrdinal,rows[(int)openingOrdinal-1].EventNs,detector.Policy,BitConverter.DoubleToUInt64Bits(threshold).ToString("x16"),Hash(checkpoint));
_=NativeTapeDataContract.VerifyCausalSeed(bytes,seedHeader,checkpoint,openingOrdinal,rows[(int)openingOrdinal-1].EventNs,threshold);
continuation=NativeTapeDataContract.VerifyContinuation(bytes,seedHeader,endOrdinal,continuation).ToList();
Directory.CreateDirectory(output);File.WriteAllText(Path.Combine(output,"native-seed-header.json"),JsonSerializer.Serialize(seedHeader,options));File.WriteAllBytes(Path.Combine(output,"actual-opening-native-checkpoint.messagepack"),checkpoint);
File.WriteAllText(Path.Combine(output,"complete-future-tape.json"),JsonSerializer.Serialize(new{Schema="EsDailySyntheticControlledFutureTape.v1",Classification="SyntheticControlled",OriginalSourceSha256=Hash(bytes),StartExclusiveOrdinal=openingOrdinal,EndInclusiveOrdinal=endOrdinal,Records=continuation,FinancialOutputsInjected=false,NativeExtensionEventsInjected=false},options));
File.WriteAllText(Path.Combine(output,"component-result.json"),JsonSerializer.Serialize(new{Schema="IFM.SP12.NativeTapeComponent.v1",Status="PassedDetectorCodecClock_ComponentOnly",DetectorPolicy=detector.Policy,Threshold=threshold,OriginalRecords=rows.Length,CausalPrefixRecords=openingOrdinal,FutureRecords=continuation.Count,ActualExtensionOrdinals=extensionOrdinals,CodecChecks=codecChecks,ClockChecks=clockChecks,ActualDc=dc,DeclaredSnapshotDc=new{Ordinal=declaredOrdinal,EventNs=declaredNs},SnapshotAnchorIdentityMatches=dc.Ordinal==declaredOrdinal&&dc.EventNs==declaredNs,SnapshotReadyForFinancialLifecycle=false,CheckpointSha256=Hash(checkpoint),Transitions=transitions,StrategyWorkflowInvoked=false,FinancialEffectsInvoked=false},options));
Console.WriteLine(JsonSerializer.Serialize(new{ActualExtensionOrdinals=extensionOrdinals,FutureRecords=continuation.Count,ActualDcOrdinal=dc.Ordinal,SnapshotAnchorIdentityMatches=dc.Ordinal==declaredOrdinal&&dc.EventNs==declaredNs,Output=output}));
static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
