using System.Collections.Immutable;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotWorker;
internal sealed class SnapshotPreparedEvidenceWriter(int maximumItems,long maximumBytes,Action<string,byte[],long> write)
{
 readonly Dictionary<string,string> observed=[];public long Bytes{get;private set;}public int Count=>observed.Count;
 public void Persist(ImmutableArray<EsDailySnapshotOpeningReceipt> receipts)
 {
  foreach(var value in receipts){
   if(value.PreparedRequest.IsDefaultOrEmpty)continue;
   if(value.RequestHash.Length!=64||!value.RequestHash.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.EVIDENCE.PREPARED_HASH");
   var bytes=value.PreparedRequest.ToArray();var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
   if(hash!=value.RequestHash)throw new InvalidDataException("SNAPSHOT.EVIDENCE.PREPARED_BYTES");
   if(observed.TryGetValue(value.EvaluationId,out var prior)){if(prior!=hash)throw new InvalidDataException("SNAPSHOT.EVIDENCE.PREPARED_CONFLICT");continue;}
   if(observed.Count>=maximumItems||bytes.Length>maximumBytes-Bytes)throw new InvalidDataException("SNAPSHOT.EVIDENCE.PREPARED_BOUND");
   write("prepared-"+hash+".risk-v1",bytes,maximumBytes);observed.Add(value.EvaluationId,hash);Bytes+=bytes.Length;
  }
 }
}
internal sealed record SnapshotAuditDelegateTiming(long Calls,long Completed,long FailedResults,long Thrown,long InFlight,long TotalElapsedNanoseconds,long MaximumElapsedNanoseconds,string Scope="ActualSourceAppendAndBoundedProjectionAdmission",string DurationAuthority="PhysicalMonotonic",long SourceCommitConfirmed=0,long SourceCommitUnconfirmed=0,long ProjectionAdmissionFailed=0);
internal sealed class SnapshotAuditDelegateMetrics(TimeProvider physical)
{
 readonly object gate=new();long calls,completed,failed,thrown,active,total,maximum,sourceConfirmed,sourceUnconfirmed,admissionFailed;
 public async Task<T> ObserveAsync<T>(Func<Task<T>> action,Func<T,bool> failedResult)
 {
  var start=physical.GetTimestamp();lock(gate){calls++;active++;}
  try{var result=await action().ConfigureAwait(false);lock(gate){completed++;if(failedResult(result))failed++;if(result is EsDailyAuditAppendReceipt receipt){if(receipt.Committed==true)sourceConfirmed++;else sourceUnconfirmed++;if(receipt.Committed==true&&receipt.FailureCategory is not null)admissionFailed++;}}return result;}
  catch{lock(gate)thrown++;throw;}
  finally{var elapsed=checked(physical.GetElapsedTime(start).Ticks*100);lock(gate){active--;total=checked(total+elapsed);maximum=Math.Max(maximum,elapsed);}}
 }
 public SnapshotAuditDelegateTiming Snapshot(){lock(gate)return new(calls,completed,failed,thrown,active,total,maximum,SourceCommitConfirmed:sourceConfirmed,SourceCommitUnconfirmed:sourceUnconfirmed,ProjectionAdmissionFailed:admissionFailed);}
}
