using TomasAI.IFM.Application.Backtesting.CaseResources;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
if(args.Length!=4)throw new ArgumentException("<readonly-original-control-root> <fresh-file-only-namespace> <readonly-partial-dump> <new-output.json>");
var original=Path.GetFullPath(args[0]);var fresh=Path.GetFullPath(args[1]);var partial=Path.GetFullPath(args[2]);var output=Path.GetFullPath(args[3]);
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
 fence.Require(address,"Prepare"); var files=Path.GetDirectoryName(fresh)!;Directory.CreateDirectory(files);var measurements=new List<object>();var results=new List<(string Kind,string Path,string Hash,long Bytes)>();
 foreach(var kind in new[]{"OriginalFragmentedReadAsync","BoundedLogicalReadAtLeast"})
 {
  using var held=new FileStream(partial,FileMode.Open,FileAccess.Read,FileShare.Read);var originalHash=Convert.ToHexStringLower(SHA256.HashData(held));held.Position=0;using var source=new FragmentedFile(held,8192);var target=Path.Combine(files,kind+".copy");if(File.Exists(target))throw new IOException("Fresh file-copy output required");long fenceCount=0;void Gate(){fence.Require(address,"Prepare");fenceCount++;}
  var beforeReads=store.CurrentReadMeasurements;var started=Stopwatch.GetTimestamp();CaseDumpCopyMeasurement? actual=null;long bytes=0;
  await using(var destination=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.WriteThrough))
  {
   if(kind=="OriginalFragmentedReadAsync"){var buffer=new byte[65536];while(true){var read=await source.ReadAsync(buffer,default);Gate();if(read==0)break;bytes=checked(bytes+read);if(bytes>2147483648L)throw new InvalidDataException("Original bound");await destination.WriteAsync(buffer.AsMemory(0,read));Gate();}}
   else{actual=await CaseDumpCapture.CopyAsync(source,destination,Gate,default);bytes=actual.CopiedBytes;}
   await destination.FlushAsync();destination.Flush(true);Gate();
  }
  var elapsed=checked(Stopwatch.GetElapsedTime(started).Ticks*100);using var verify=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);var hash=Convert.ToHexStringLower(SHA256.HashData(verify));if(hash!=originalHash||verify.Length!=held.Length)throw new InvalidDataException("Exact dump bytes not preserved");results.Add((kind,target,hash,bytes));measurements.Add(new{Kind=kind,Bytes=bytes,PhysicalSourceReads=source.Reads,Fences=fenceCount,PhysicalElapsedNanoseconds=elapsed,LogicalMeasurement=actual,ControlReadsBefore=beforeReads,ControlReadsAfter=store.CurrentReadMeasurements,VerifiedOutputSha256=hash});
 }
 var report=new{Schema="IFM.SP16.FileOnlyDumpBatchBenchmark.v1",Accepted=true,Scope="FileOnlyPartialDumpCopyWithSynthetic8192BytePipeFragmentation_NotFullSourceOrArchiveQualification",OriginalNamespaceReadOnly=true,OriginalPartialDump=Pin(partial),OriginalControlEnvelope=Pin(selected.Path),StateDeepEqual=true,Measurements=measurements,NoDatabase=true,NoNats=true,NoNative=true,NoStrategy=true,FinancialPermission=false};Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.WriteAllBytes(output,JsonSerializer.SerializeToUtf8Bytes(report,new JsonSerializerOptions(json){WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(measurements));
}
finally{owner?.Dispose();}
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
static object Pin(string p){using var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read);return new{Path=Path.GetFullPath(p),Bytes=f.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(f))};}
sealed class FragmentedFile(FileStream file,int maximum):Stream
{
 public long Reads;public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>file.Length;public override long Position{get=>file.Position;set=>throw new NotSupportedException();}
 public override ValueTask<int> ReadAsync(Memory<byte>b,CancellationToken token=default){Reads++;return file.ReadAsync(b[..Math.Min(b.Length,maximum)],token);}public override int Read(byte[]b,int o,int c)=>throw new NotSupportedException();public override void Flush()=>throw new NotSupportedException();public override void Write(byte[]b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
}
