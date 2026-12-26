using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialComposition;

/// <summary>Finite process-local callback ownership for the financial clock's join barrier.
/// This is not an event store, transport-arrival tracker or financial reconciliation proof.</summary>
public sealed class SnapshotFinancialDeferredWorkOwner:IReplayDeferredWorkTracker,IReplayClockBinding,IFinancialOriginalDeferredWorkOwner,IDisposable
{
 readonly object gate=new();readonly SnapshotFinancialClock clock;readonly AttemptSupervisor physical;readonly int maximum;
 readonly List<Work> entries=[];Guid? frame;bool disposed;
 public TimeProvider BusinessClock=>clock;
 public void RequireOriginalOwner(SnapshotFinancialClock actualClock,AttemptSupervisor originalOwner)
 {if(!ReferenceEquals(clock,actualClock)||!ReferenceEquals(physical,originalOwner))throw new InvalidDataException("FINANCIAL.DEFERRED.ORIGINAL_OWNER_REPLACED");}
 ValueTask IFinancialOriginalDeferredWorkOwner.JoinActualObservedCurrentFrameAsync(SnapshotFinancialClock actualClock,AttemptSupervisor originalOwner,CancellationToken token)
 {RequireOriginalOwner(actualClock,originalOwner);return JoinCurrentFrameAsync(token);}
 public SnapshotFinancialDeferredWorkOwner(SnapshotFinancialClock clock,AttemptSupervisor originalOwner,int maximumWork)
 {
  if(clock.RunId!=originalOwner.Identity.RunId||maximumWork<1||maximumWork>originalOwner.Profile.InFlight)
   throw new InvalidDataException("FINANCIAL.DEFERRED.ORIGINAL_OWNER_AND_BOUND_REQUIRED");
  this.clock=clock;physical=originalOwner;maximum=maximumWork;
 }
 public IReplayDeferredWork RegisterDeferredWork(MessageOrigin? origin,string owner)
 {
  lock(gate)
  {
   ObjectDisposedException.ThrowIf(disposed,this);
   if(string.IsNullOrWhiteSpace(owner)||owner.Length>256||origin is null||origin.RunId!=clock.RunId||origin.Generation!=clock.Generation||
    origin.ClockDomainId!=clock.ClockDomainId||origin.ReplayFrameId is not{} current||current!=clock.ReplayFrameId||origin.ReplayMessageId is null)
    throw new InvalidDataException("FINANCIAL.DEFERRED.ACTUAL_CAUSAL_ORIGIN_REQUIRED");
   if(frame!=current)
   {
    if(entries.Any(x=>!x.Settled))throw new InvalidOperationException("FINANCIAL.DEFERRED.PREVIOUS_FRAME_UNJOINED");
    entries.Clear();frame=current;
   }
   if(entries.Count>=maximum)throw new InvalidOperationException("FINANCIAL.DEFERRED.WORK_BOUND");
   var work=new Work(this,origin);entries.Add(work);
   try{physical.TrackEstablishedEffect(work.Completion.Task);}catch{entries.Remove(work);work.Completion.TrySetResult();throw;}
   return work;
  }
 }
 public async ValueTask JoinCurrentFrameAsync(CancellationToken token)
 {
  while(true)
  {
   Task[] pending;Guid? expected;
   lock(gate){ObjectDisposedException.ThrowIf(disposed,this);expected=clock.ReplayFrameId;if(frame is not null&&frame!=expected&&entries.Any(x=>!x.Settled))throw new InvalidOperationException("FINANCIAL.DEFERRED.JOIN_FRAME_CHANGED");pending=entries.Where(x=>!x.Settled).Select(x=>x.Completion.Task).ToArray();if(pending.Length==0)return;}
   await Task.WhenAll(pending).WaitAsync(token).ConfigureAwait(false);
   lock(gate)if(clock.ReplayFrameId!=expected)throw new InvalidOperationException("FINANCIAL.DEFERRED.JOIN_FRAME_CHANGED");
  }
 }
 public (int Retained,int Unsettled,Guid? Frame) Inspect(){lock(gate)return(entries.Count,entries.Count(x=>!x.Settled),frame);}
 public void Dispose(){lock(gate){if(entries.Any(x=>!x.Settled))throw new InvalidOperationException("FINANCIAL.DEFERRED.UNJOINED_WORK_MUST_BE_RETAINED");disposed=true;}}
 sealed class Work(SnapshotFinancialDeferredWorkOwner owner,MessageOrigin origin):IReplayDeferredWork
 {
  internal readonly TaskCompletionSource Completion=new(TaskCreationOptions.RunContinuationsAsynchronously);int state;Exception? failure;
  internal bool Settled=>state is 2 or 3;
  public void ConfirmAdmitted(){lock(owner.gate){if(state==3||failure is not null)throw new InvalidOperationException("FINANCIAL.DEFERRED.ADMISSION_AFTER_REJECTION_OR_FAILURE");if(state==0)state=1;}}
  public void RejectBeforeAdmission(){lock(owner.gate){if(state==1||state==2||failure is not null)throw new InvalidOperationException("FINANCIAL.DEFERRED.ADMITTED_WORK_CANNOT_BE_REJECTED");state=3;Completion.TrySetResult();}}
  public IDisposable EnterProcessingContext(){ConfirmAdmitted();return owner.clock.EnterReplayFrame(origin.RunId!.Value,origin.Generation!.Value,origin.ReplayFrameId!.Value);}
  public void ConfirmCompleted(){lock(owner.gate){if(state==2)return;if(state!=1||failure is not null)throw new InvalidOperationException("FINANCIAL.DEFERRED.COMPLETION_WITHOUT_ADMISSION");state=2;Completion.TrySetResult();}}
  public void ReportFailure(Exception error){ArgumentNullException.ThrowIfNull(error);lock(owner.gate){if(Settled)throw new InvalidOperationException("FINANCIAL.DEFERRED.FAILURE_AFTER_COMPLETION");failure??=error;Completion.TrySetException(error);}}
 }
}
