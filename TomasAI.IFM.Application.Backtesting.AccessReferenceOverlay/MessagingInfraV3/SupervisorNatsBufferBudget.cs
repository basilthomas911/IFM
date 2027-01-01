using NATS.Client.Core;using System.Threading.Channels;using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;
public sealed record NatsBufferBudgetSnapshot(long Bytes,long HighWaterBytes,long Reservations,int QueuedItems,int HighWaterQueuedItems,int Producers,int Connections,int Subscriptions,int Replies,long BackpressureWaits,long PressureCollections,long FinalizerFailures,int PendingAdmissions,int HighWaterPendingAdmissions,int SharedInboxSubscriptions);
/// <summary>Process-wide physical raw SDK buffer owner; normal strategy admission remains separately enforced.</summary>
public sealed class SupervisorNatsBufferBudget(AttemptSupervisor supervisor):INatsBufferBudget
{
 readonly object gate=new();readonly AsyncLocal<CleanupScope?> cleanup=new();long bytes,high,reservations,waits,collections,lastCollection;int queued,highQueued,producers,connections,subscriptions,replies,inboxes,pendingAdmissions,highPending;TaskCompletionSource quotaChanged=NewSignal();
 static TaskCompletionSource NewSignal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 public int QueueCapacity=>supervisor.Profile.QueueItems;public int MaxPayloadBytes=>checked((int)Math.Min(int.MaxValue,supervisor.Profile.QueueBytes));
 public void Install(){if(QueueCapacity<=supervisor.Profile.InFlight)throw new SupervisionException("SUPERVISION.NATS.SUBSCRIPTION_RESERVE_PROFILE");NatsBufferOwnership.Install(this);}
 public IDisposable BeginEstablishedCleanup(){supervisor.CleanupToken.ThrowIfCancellationRequested();var scope=new CleanupScope(cleanup,cleanup.Value);cleanup.Value=scope;return scope;}
 public NatsBufferBudgetSnapshot Snapshot(){lock(gate)return new(bytes,high,reservations,queued,highQueued,producers,connections,subscriptions+inboxes,replies,waits,collections,NatsBufferOwnership.FinalizerFailures,pendingAdmissions,highPending,inboxes);}
 public void OnReleaseFailure(){try{supervisor.FailResource("SUPERVISION.NATS.FINALIZER_RELEASE_FAILED");}catch{}}
 void Require(string kind){NatsBufferOwnership.CurrentAllocationCancellation.ThrowIfCancellationRequested();supervisor.Check();supervisor.CleanupToken.ThrowIfCancellationRequested();if(kind is "allocation" or "queued-item")return;if(cleanup.Value is {Active:true}){if(kind is "connection" or "subscription" or "shared-inbox-subscription" or "reply")throw new SupervisionException("SUPERVISION.NATS.NEW_OWNER_DURING_CLEANUP");return;}supervisor.RequireAdmission();}
 public void ValidateConcurrentGrowth(long retained,long next){Require("allocation");var code=next>supervisor.Profile.QueueBytes?"SUPERVISION.NATS.SINGLE_ALLOCATION_BYTES":"SUPERVISION.NATS.SELF_HELD_GROWTH_BYTES";if(retained<0||next<=0||retained>supervisor.Profile.QueueBytes||next>supervisor.Profile.QueueBytes||retained>supervisor.Profile.QueueBytes-next){supervisor.FailResource(code);throw new SupervisionException(code);}}
 public IDisposable Reserve(long amount,string purpose)
 {
  Require("allocation");if(amount<=0||amount>supervisor.Profile.QueueBytes){supervisor.FailResource("SUPERVISION.NATS.SINGLE_ALLOCATION_BYTES");throw new SupervisionException("SUPERVISION.NATS.SINGLE_ALLOCATION_BYTES");}
  WaitFor("allocation",()=>bytes<=supervisor.Profile.QueueBytes-amount,()=>{bytes+=amount;high=Math.Max(high,bytes);reservations++;},true);
  return new Lease(()=>{lock(gate){bytes-=amount;reservations--;Monitor.PulseAll(gate);}});
 }
 public IDisposable Enter(string kind)
 {
  Require(kind);bool admitted;lock(gate){admitted=Available(kind);if(admitted)Change(kind,1);}
  if(!admitted){supervisor.FailResource("SUPERVISION.NATS.SYNC_ADMISSION_SATURATED");throw new SupervisionException("SUPERVISION.NATS.SYNC_ADMISSION_SATURATED");}
  return CountLease(kind);
 }
 IDisposable CountLease(string kind)=>new Lease(()=>{TaskCompletionSource signal;lock(gate){Change(kind,-1);signal=quotaChanged;quotaChanged=NewSignal();Monitor.PulseAll(gate);}signal.TrySetResult();});
 public async ValueTask<IDisposable> EnterAsync(string kind,CancellationToken cancellationToken)
 {
  var origin=supervisor.PhysicalTime.GetTimestamp();bool registered=false;
  try{while(true){cancellationToken.ThrowIfCancellationRequested();Require(kind);Task changed;bool admitted=false;lock(gate){if(Available(kind)){Change(kind,1);admitted=true;}else{if(!registered){if(pendingAdmissions>=QueueCapacity)throw new SupervisionException("SUPERVISION.NATS.ADMISSION_WAITERS");pendingAdmissions++;highPending=Math.Max(highPending,pendingAdmissions);registered=true;}waits++;}changed=quotaChanged.Task;}
   if(admitted)return CountLease(kind);
   var remaining=TimeSpan.FromSeconds(supervisor.Profile.IoSeconds)-supervisor.PhysicalTime.GetElapsedTime(origin);if(remaining<=TimeSpan.Zero)throw new SupervisionException("SUPERVISION.NATS.BACKPRESSURE_TIMEOUT");
   var normal=kind!="queued-item"&&cleanup.Value is not {Active:true};using var linked=normal?CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,supervisor.CleanupToken,supervisor.AdmissionToken):CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,supervisor.CleanupToken);
   try{await changed.WaitAsync(remaining,linked.Token).ConfigureAwait(false);}catch(TimeoutException){throw new SupervisionException("SUPERVISION.NATS.BACKPRESSURE_TIMEOUT");}
  }}catch(SupervisionException e){if(e.Code is "SUPERVISION.NATS.BACKPRESSURE_TIMEOUT" or "SUPERVISION.NATS.ADMISSION_WAITERS" or "SUPERVISION.NATS.UNKNOWN_RESOURCE")supervisor.FailResource(e.Code);throw;}
  finally{if(registered){lock(gate)pendingAdmissions--;}}
 }
 void WaitFor(string kind,Func<bool> available,Action admitted,bool collect)
 {
  var origin=supervisor.PhysicalTime.GetTimestamp();
  try{while(true){Require(kind);bool requestCollection=false;lock(gate){if(available()){admitted();return;}waits++;var now=supervisor.PhysicalTime.GetTimestamp();if(collect&&(lastCollection==0||supervisor.PhysicalTime.GetElapsedTime(lastCollection,now).TotalMilliseconds>=500)){lastCollection=now;collections++;requestCollection=true;}}
   if(supervisor.PhysicalTime.GetElapsedTime(origin).TotalSeconds>=supervisor.Profile.IoSeconds)throw new SupervisionException("SUPERVISION.NATS.BACKPRESSURE_TIMEOUT");
   if(requestCollection)GC.Collect(2,GCCollectionMode.Forced,blocking:false,compacting:false);lock(gate)Monitor.Wait(gate,25);}}
  catch(SupervisionException e){if(e.Code=="SUPERVISION.NATS.BACKPRESSURE_TIMEOUT")supervisor.FailResource(e.Code);throw;}
 }
 bool Available(string kind)=>kind switch{"reply"=>replies<supervisor.Profile.InFlight,"producer"=>producers<supervisor.Profile.InFlight,"connection"=>connections<supervisor.Profile.InFlight,"shared-inbox-subscription"=>inboxes<supervisor.Profile.InFlight,"subscription"=>subscriptions<QueueCapacity-supervisor.Profile.InFlight,"queued-item"=>queued<QueueCapacity,_=>throw new SupervisionException("SUPERVISION.NATS.UNKNOWN_RESOURCE")};
 void Change(string kind,int delta){switch(kind){case "reply":replies+=delta;break;case "producer":producers+=delta;break;case "connection":connections+=delta;break;case "shared-inbox-subscription":inboxes+=delta;break;case "subscription":subscriptions+=delta;break;case "queued-item":queued+=delta;highQueued=Math.Max(highQueued,queued);break;default:throw new SupervisionException("SUPERVISION.NATS.UNKNOWN_RESOURCE");}}
 public void ValidateChannel(int capacity,BoundedChannelFullMode mode){Require("subscription");if(capacity<1||capacity>QueueCapacity||mode!=BoundedChannelFullMode.Wait){supervisor.FailResource("SUPERVISION.NATS.CHANNEL_OVERRIDE");throw new SupervisionException("SUPERVISION.NATS.CHANNEL_OVERRIDE");}}
 sealed class Lease(Action release):IDisposable{Action? held=release;public void Dispose()=>Interlocked.Exchange(ref held,null)?.Invoke();}
 sealed class CleanupScope(AsyncLocal<CleanupScope?> slot,CleanupScope? prior):IDisposable{public volatile bool Active=true;public void Dispose(){Active=false;slot.Value=prior;}}
}
