using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeFeedOwner;
/// <summary>Technical per-frame admission around the existing awaited scheduler. No alternative timer ordering.</summary>
public sealed class BoundedNativeBusinessSchedules: IReplayBusinessScheduler
{
 readonly ReplayBusinessScheduler actual;readonly ReplayTimeProvider clock;readonly int maximum;readonly object gate=new();Guid? frame;int calls;bool failed;
 public TimeProvider BusinessClock=>clock;
 public int MaximumCallbacks=>maximum;
 public BoundedNativeBusinessSchedules(ReplayBusinessScheduler actual,ReplayTimeProvider clock,int maximum)
 {if(!ReferenceEquals(actual.BusinessClock,clock)||maximum is <1 or >1024)throw new ArgumentException("Exact scheduler clock and explicit finite callback limit required.");this.actual=actual;this.clock=clock;this.maximum=maximum;}
 public IDisposable Schedule(string owner,TimeSpan dueTime,TimeSpan period,Func<CancellationToken,ValueTask> execute)
 {
  ArgumentNullException.ThrowIfNull(execute);
  return actual.Schedule(owner,dueTime,period,async token=>
  {
   lock(gate){if(failed||clock.ReplayFrameId is not{} active)throw new InvalidOperationException("FEED.SCHEDULE.ACTIVE_OWNER_REQUIRED");
    if(frame!=active){frame=active;calls=0;}if(calls>=maximum){failed=true;throw new InvalidOperationException("FEED.SCHEDULE.FRAME_CALLBACK_BOUND");}calls++;}
   await execute(token).ConfigureAwait(false);
  });
 }
}
