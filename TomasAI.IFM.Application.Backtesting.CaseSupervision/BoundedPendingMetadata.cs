namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed partial class BoundedWorkQueue<T>
{
 readonly Dictionary<long,(T Value,long Bytes)> pendingMetadata=[];long nextMetadataId;
 /// <summary>Reserve before a synchronous causal API admits work. Established children still require the caller's live parent-frame proof.</summary>
 public PendingMetadataLease ReservePending(T item,long size,bool establishedChild=false)
 {
  if(establishedChild){owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();}else owner.RequireAdmission();
  string? failure=null;long id=0;lock(gate)
  {
   if(size<1||size>owner.Profile.QueueBytes)failure="SUPERVISION.CAUSAL_QUEUE_ITEM_BYTES";
   else if(items.Count+pendingMetadata.Count>=owner.Profile.QueueItems)failure="SUPERVISION.CAUSAL_QUEUE_ITEMS";
   else if(bytes>owner.Profile.QueueBytes-size)failure="SUPERVISION.CAUSAL_QUEUE_BYTES";
   else{id=checked(++nextMetadataId);pendingMetadata.Add(id,(item,size));bytes+=size;highBytes=Math.Max(highBytes,bytes);highItems=Math.Max(highItems,items.Count+pendingMetadata.Count);Signal();}
  }
  if(failure is not null){owner.FailResource(failure);throw new SupervisionException(failure);}return new(this,id);
 }
 void ResizeMetadata(long id,T value,long size)
 {
  owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();string? failure=null;
  lock(gate){if(!pendingMetadata.TryGetValue(id,out var prior))throw new SupervisionException("SUPERVISION.CAUSAL_QUEUE_LEASE_CLOSED");if(size<1||size>owner.Profile.QueueBytes||bytes-prior.Bytes>owner.Profile.QueueBytes-size)failure="SUPERVISION.CAUSAL_QUEUE_BYTES";else{bytes=checked(bytes-prior.Bytes+size);pendingMetadata[id]=(value,size);highBytes=Math.Max(highBytes,bytes);}}
  if(failure is not null){owner.FailResource(failure);throw new SupervisionException(failure);}
 }
 void ReleaseMetadata(long id){lock(gate){if(pendingMetadata.Remove(id,out var value)){bytes-=value.Bytes;Signal();}}}
 public sealed class PendingMetadataLease:IDisposable
 {
  BoundedWorkQueue<T>? queue;readonly long id;internal PendingMetadataLease(BoundedWorkQueue<T> queue,long id)=>(this.queue,this.id)=(queue,id);
  public void Resize(T value,long size)=>(queue??throw new ObjectDisposedException(nameof(PendingMetadataLease))).ResizeMetadata(id,value,size);
  public void Dispose()=>Interlocked.Exchange(ref queue,null)?.ReleaseMetadata(id);
 }
}
