namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed record QueueSnapshot(int Items,long Bytes,int InFlight,int HighWaterItems,long HighWaterBytes,int HighWaterInFlight);
public sealed partial class BoundedWorkQueue<T>
{
 readonly object gate=new();readonly Queue<(T Value,long Bytes)> items=[];readonly AttemptSupervisor owner;TaskCompletionSource changed=SignalSource();long bytes,highBytes;int flight,highItems,highFlight;bool closed;
 static TaskCompletionSource SignalSource()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 public BoundedWorkQueue(AttemptSupervisor supervisor)=>owner=supervisor;
 void Signal(){var old=changed;changed=SignalSource();old.TrySetResult();}
 public async ValueTask EnqueueAsync(T item,long size,CancellationToken token=default)
 {
  if(size<=0||size>owner.Profile.QueueBytes){owner.FailResource("SUPERVISION.QUEUE_ITEM_BYTES");throw new SupervisionException("SUPERVISION.QUEUE_ITEM_BYTES");}
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,owner.AdmissionToken);
  while(true){owner.RequireAdmission();Task wait;lock(gate){if(closed)throw new SupervisionException("SUPERVISION.QUEUE_CLOSED");if(items.Count+pendingMetadata.Count<owner.Profile.QueueItems&&bytes<=owner.Profile.QueueBytes-size){items.Enqueue((item,size));bytes+=size;highBytes=Math.Max(highBytes,bytes);highItems=Math.Max(highItems,items.Count+pendingMetadata.Count);Signal();return;}wait=changed.Task;}await wait.WaitAsync(linked.Token).ConfigureAwait(false);}
 }
 public async ValueTask<WorkLease<T>> DequeueAsync(CancellationToken token=default)
 {
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,owner.CleanupToken);
  while(true){Task wait;lock(gate){if(items.Count>0&&flight<owner.Profile.InFlight){var item=items.Dequeue();flight++;highFlight=Math.Max(highFlight,flight);Signal();return new(item.Value,()=>{lock(gate){flight--;bytes-=item.Bytes;Signal();}});}if(closed&&items.Count==0)throw new SupervisionException("SUPERVISION.QUEUE_DRAINED");wait=changed.Task;}await wait.WaitAsync(linked.Token).ConfigureAwait(false);}
 }
 public void CloseAdmission(){lock(gate){closed=true;Signal();}}
 public QueueSnapshot Snapshot(){lock(gate)return new(items.Count+pendingMetadata.Count,bytes,flight,highItems,highBytes,highFlight);}
}
public sealed class WorkLease<T>(T value,Action release):IDisposable
{Action? release=release;public T Value{get;}=value;public void Dispose()=>Interlocked.Exchange(ref release,null)?.Invoke();}
/// <summary>Acquire before actual connection open, release only after physical connection disposal.</summary>
public sealed class BoundedPool
{
 readonly SemaphoreSlim slots;readonly AttemptSupervisor owner;int active,high;
 public int Capacity{get;}public int Active=>Volatile.Read(ref active);public int HighWater=>Volatile.Read(ref high);
 public BoundedPool(AttemptSupervisor supervisor,bool chart=false){owner=supervisor;Capacity=chart?owner.Profile.Chart.Connections:owner.Profile.DatabaseConnections;slots=new(Capacity,Capacity);}
 public async ValueTask<IDisposable> AcquireAsync(CancellationToken token=default)
 {
  owner.RequireAdmission();using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,owner.AdmissionToken);await slots.WaitAsync(linked.Token).ConfigureAwait(false);
  try{owner.RequireAdmission();var count=Interlocked.Increment(ref active);int observed;do{observed=high;if(observed>=count)break;}while(Interlocked.CompareExchange(ref high,count,observed)!=observed);return new WorkLease<int>(count,()=>{Interlocked.Decrement(ref active);slots.Release();});}catch{slots.Release();throw;}
 }
}
public sealed class ObserverReadGate
{
 readonly object gate=new();readonly AttemptSupervisor owner;readonly TimeProvider time;long? last;bool reading;long skipped,started;
 public ObserverReadGate(AttemptSupervisor supervisor,TimeProvider? physicalTime=null){owner=supervisor;time=physicalTime??TimeProvider.System;}
 public IDisposable? TryBeginRead()
 {
  owner.RequireAdmission();lock(gate){var now=time.GetTimestamp();if(reading||last is{} previous&&time.GetElapsedTime(previous,now)<TimeSpan.FromMilliseconds(owner.Profile.Chart.PollMilliseconds)){skipped++;return null;}last=now;reading=true;started++;return new WorkLease<int>(0,()=>{lock(gate)reading=false;});}
 }
 public void RequirePage(int items,long responseBytes,int chartPoints=0)
 {if(items<0||responseBytes<0||chartPoints<0||items>owner.Profile.PageItems||responseBytes>owner.Profile.ResponseBytes||chartPoints>owner.Profile.Chart.PagePoints)Reject("SUPERVISION.RESPONSE_BOUND");}
 public void RequirePlots(int charts,int series,int largestSeries,int totalPoints,long plotBytes,long metadataBytes)
 {var c=owner.Profile.Chart;if(charts<0||series<0||largestSeries<0||totalPoints<0||plotBytes<0||metadataBytes<0||charts>c.Charts||series>c.Series||largestSeries>c.PointsPerSeries||totalPoints>c.TotalPoints||plotBytes>c.PlotBytes||metadataBytes>c.MetadataBytes)Reject("SUPERVISION.DISPLAY_BOUND");}
 void Reject(string code){owner.FailResource(code);throw new SupervisionException(code);}
 public (long Started,long MissedSkipped,bool InFlight) Snapshot(){lock(gate)return(started,skipped,reading);}
}
