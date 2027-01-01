using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;
public enum CaseEffectKind { Io,ExpectedEventWait }
public interface ICaseEffectObserver { IDisposable Begin(string capability,string destination,string mode,bool mandatoryCleanup=false,CaseEffectKind kind=CaseEffectKind.Io); }
/// <summary>Observes actual effect spans, not idle resource handles. Slots remain held until the physical call finishes.</summary>
public sealed class SupervisorEffectObserver:ICaseEffectObserver
{
 readonly AttemptSupervisor owner;readonly SemaphoreSlim slots;readonly AsyncLocal<ActiveSpan?> current=new();
 sealed class SharedEffect(Action end){readonly object gate=new();int references=1;public IDisposable Borrow(int limit){lock(gate){if(references>=limit)throw new SupervisionException("SUPERVISION.NESTED_IO_BOUND");references++;}return new Effect(Release);}public void Release(){bool finish;lock(gate)finish=--references==0;if(finish)end();}}
 sealed class ActiveSpan(string key,ActiveSpan? parent,SharedEffect effect){public string Key=key;public ActiveSpan? Parent=parent;public SharedEffect Effect=effect;public volatile bool Active=true;}
 public SupervisorEffectObserver(AttemptSupervisor supervisor){owner=supervisor;slots=new(supervisor.Profile.InFlight,supervisor.Profile.InFlight);}
 public IDisposable Begin(string capability,string destination,string mode,bool mandatoryCleanup=false,CaseEffectKind kind=CaseEffectKind.Io)
 {
  if(!mandatoryCleanup)owner.RequireAdmission();var key=capability+"\n"+destination+"\n"+mode+"\n"+kind;
  if(current.Value is{Active:true} existing&&existing.Key==key){try{return existing.Effect.Borrow(Math.Max(2,owner.Profile.InFlight));}catch{owner.FailResource("SUPERVISION.NESTED_IO_BOUND");throw;}}
  bool acquired=false;
  if(kind==CaseEffectKind.ExpectedEventWait){}
  else if(mandatoryCleanup){acquired=slots.Wait(0);if(!acquired)owner.FailResource("SUPERVISION.CLEANUP_INFLIGHT_BOUND");}
  else{using var waiting=CancellationTokenSource.CreateLinkedTokenSource(owner.AdmissionToken);var wait=slots.WaitAsync(waiting.Token);try{wait.WaitAsync(TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.PhysicalTime,waiting.Token).GetAwaiter().GetResult();acquired=true;}catch(TimeoutException){waiting.Cancel();if(wait.IsCompletedSuccessfully)slots.Release();owner.FailResource("SUPERVISION.IO_ADMISSION_TIMEOUT");throw new SupervisionException("SUPERVISION.IO_ADMISSION_TIMEOUT");}catch{waiting.Cancel();if(wait.IsCompletedSuccessfully)slots.Release();throw;}}
  var physical=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  try{if(kind==CaseEffectKind.ExpectedEventWait)owner.TrackExpectedWait(physical.Task);else owner.TrackEstablishedEffect(physical.Task);}catch{if(!mandatoryCleanup){if(acquired)slots.Release();throw;}}
  var timeout=kind==CaseEffectKind.ExpectedEventWait?null:owner.PhysicalTime.CreateTimer(_=>owner.FailResource(mandatoryCleanup?"SUPERVISION.CLEANUP_TIMEOUT":"SUPERVISION.IO_TIMEOUT"),null,TimeSpan.FromSeconds(mandatoryCleanup?owner.Profile.CleanupSeconds:owner.Profile.IoSeconds),Timeout.InfiniteTimeSpan);
  var shared=new SharedEffect(()=>{timeout?.Dispose();physical.TrySetResult();if(acquired)slots.Release();});var active=new ActiveSpan(key,current.Value,shared);current.Value=active;
  return new Effect(()=>{active.Active=false;if(ReferenceEquals(current.Value,active))current.Value=active.Parent;shared.Release();});
 }
 sealed class Effect(Action end):IDisposable{Action? end=end;public void Dispose()=>Interlocked.Exchange(ref end,null)?.Invoke();}
}
