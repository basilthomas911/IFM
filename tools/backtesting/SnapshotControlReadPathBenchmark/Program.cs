using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
if(args.Length!=3)throw new ArgumentException("<readonly-original-control-root> <fresh-file-only-namespace> <new-output.json>");
var original=Path.GetFullPath(args[0]);var fresh=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[2]);
if(Directory.Exists(fresh)||File.Exists(fresh)||File.Exists(output)||fresh.StartsWith(original+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||original.StartsWith(fresh+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||original==fresh)
 throw new InvalidDataException("CONTROL.BENCHMARK.NEW_DISJOINT_NAMESPACE_AND_OUTPUT_REQUIRED");
var json=new JsonSerializerOptions{Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
var candidates=Directory.EnumerateFiles(Path.Combine(original,"snapshots"),"*.json").Select(path=>
{var bytes=File.ReadAllBytes(path);var envelope=JsonNode.Parse(bytes)!;var state=envelope["StateJson"]!.GetValue<string>();return(Path:path,Bytes:bytes,Envelope:envelope,StateJson:state,State:JsonSerializer.Deserialize<CaseControlState>(state,json)!);})
 .Where(row=>row.State.Current is{Phase:ControlPhase.Preparing,UserStopRequested:false} current&&row.State.Effects!.Any(e=>e.RunId==current.RunId&&e.Generation==current.Generation&&e.ControllerEpoch==current.OwnerEpoch&&e.Kind=="Prepare"&&e.Status=="Pending"))
 .OrderByDescending(row=>row.Envelope["Revision"]!.GetValue<long>()).ToArray();
if(candidates.Length==0)throw new InvalidDataException("CONTROL.BENCHMARK.RETAINED_PREPARING_SOURCE_REQUIRED");var selected=candidates[0];var sourceCurrent=selected.State.Current!;
var expectedHash=Path.GetFileNameWithoutExtension(selected.Path);if(Hash(selected.Bytes)!=expectedHash)throw new InvalidDataException("CONTROL.BENCHMARK.ORIGINAL_ENVELOPE_PIN");
var originalInventory=Path.Combine(original,"inventories",selected.Envelope["LegacyInventorySha256"]!.GetValue<string>()+".json");var inventoryBytes=File.ReadAllBytes(originalInventory);var inventory=LegacyControlInventory.Parse(inventoryBytes);
if(inventory.Sha256!=selected.Envelope["LegacyInventorySha256"]!.GetValue<string>()||inventory.AdmissionPolicySha256!=selected.Envelope["LegacyTrustSha256"]!.GetValue<string>())throw new InvalidDataException("CONTROL.BENCHMARK.ORIGINAL_INVENTORY_TRUST_REQUIRED");
var controller=selected.Envelope["ControllerId"]!.GetValue<Guid>();var epoch=selected.Envelope["Epoch"]!.GetValue<long>();if(epoch is <1 or >32||sourceCurrent.OwnerEpoch!=epoch)throw new InvalidDataException("CONTROL.BENCHMARK.BOUNDED_ORIGINAL_EPOCH_REQUIRED");
var store=VersionedControlStore.Open(fresh,inventory);ControlStoreOwnerLease? owner=null;
try
{
 for(var i=0L;i<epoch;i++){owner?.Dispose();owner=store.AcquireOwner(controller,i);}
 var state=JsonNode.Parse(selected.StateJson)!.AsObject();var operations=selected.Envelope["Operations"]!.Deserialize<StoredOperationReceipt[]>()!;
 if(operations.Length>10000)throw new InvalidDataException("CONTROL.BENCHMARK.OPERATION_BOUND");
 foreach(var op in operations)store.Commit(owner!,store.Read().Revision,state,op);
 if(operations.Length==0)store.Commit(owner!,store.Read().Revision,state);
 var imported=store.ReadCurrent(owner!);var importedJson=imported.State.ToJsonString();
 if(!JsonNode.DeepEquals(JsonNode.Parse(selected.StateJson),JsonNode.Parse(importedJson)))throw new InvalidDataException("CONTROL.BENCHMARK.STATE_NOT_EXACT");
 var address=new ControlAttemptAddress(sourceCurrent.RunId,sourceCurrent.Generation,sourceCurrent.SubmittedRequestSha256,sourceCurrent.ResolvedCaseSha256,epoch,Guid.NewGuid());var fence=new ControllerEffectFence(store,owner!);
 fence.Require(address,"Prepare");var before=store.ReadStageMeasurements;var readBefore=store.CurrentReadMeasurements;var effectBefore=ControllerEffectFence.Observe(store);var reuseBefore=store.ImmutableReadReuseMeasurements;
 var began=Stopwatch.GetTimestamp();for(var i=0;i<1000;i++)fence.Require(address,"Prepare");var elapsed=checked(Stopwatch.GetElapsedTime(began).Ticks*100);
 var after=store.ReadStageMeasurements;var result=new{Schema="IFM.SP16.FileOnlyControlReadPathBenchmark.v1",Accepted=true,Scope="FileOnlyPerformanceComponent_NotActualSourceQualification",OriginalNamespaceReadOnly=true,OriginalEnvelope=Pin(selected.Path),OriginalInventory=Pin(originalInventory),FreshNamespace=fresh,OriginalStateSha256=Hash(System.Text.Encoding.UTF8.GetBytes(selected.StateJson)),ImportedStateSha256=Hash(System.Text.Encoding.UTF8.GetBytes(importedJson)),StateDeepEqual=true,Operations=operations.Length,Iterations=1000,ElapsedNanoseconds=elapsed,Before=before,After=after,Delta=after.Select(a=>new{a.Stage,Calls=a.Calls-before.Single(b=>b.Stage==a.Stage).Calls,TotalElapsedNanoseconds=a.TotalElapsedNanoseconds-before.Single(b=>b.Stage==a.Stage).TotalElapsedNanoseconds}),ReadBefore=readBefore,ReadAfter=store.CurrentReadMeasurements,EffectBefore=effectBefore,EffectAfter=ControllerEffectFence.Observe(store),ReuseBefore=reuseBefore,ReuseAfter=store.ImmutableReadReuseMeasurements,OwnerPathProof=store.OwnerPathProofMeasurements,ControlOwner=Pin(typeof(ControllerEffectFence).Assembly.Location),PersistenceOwner=Pin(typeof(VersionedControlStore).Assembly.Location),DatabaseOperations=0,NatsOperations=0,NativeProcesses=0,StrategyInvocations=0,FinancialPermission=false};
 Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.WriteAllBytes(output,JsonSerializer.SerializeToUtf8Bytes(result,new JsonSerializerOptions(json){WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{Iterations=1000,ElapsedMilliseconds=elapsed/1000000d,result.Delta}));
}
finally{owner?.Dispose();}
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
static object Pin(string path){var b=File.ReadAllBytes(path);return new{Path=Path.GetFullPath(path),Bytes=b.Length,Sha256=Hash(b)};}
