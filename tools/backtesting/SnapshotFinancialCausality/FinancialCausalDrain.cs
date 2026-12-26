using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotFinancialCausality;
/// <summary>Joins only already observed callback work and transport descendants in the active frame.
/// A pending future order/quote is an original physical lifetime, never a current-frame causal child.</summary>
public sealed class FinancialCausalDrain
{
 readonly FinancialCausalWorkRegistry messages;readonly SnapshotFinancialDeferredWorkOwner broker;readonly AttemptSupervisor owner;
 public FinancialCausalDrain(SnapshotFinancialClock clock,AttemptSupervisor originalOwner,FinancialCausalWorkRegistry messages,SnapshotFinancialDeferredWorkOwner broker)
 {messages.RequireOriginalOwner(clock,originalOwner);broker.RequireOriginalOwner(clock,originalOwner);this.messages=messages;this.broker=broker;owner=originalOwner;}
 public async ValueTask JoinCurrentFrameAsync(CancellationToken token)
 {
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.PhysicalTime);
  using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,owner.CleanupToken,deadline.Token);
  do
  {
   var callback=broker.JoinCurrentFrameAsync(stop.Token).AsTask();try{owner.TrackExpectedWait(callback);}catch{stop.Cancel();try{await callback.ConfigureAwait(false);}catch(OperationCanceledException){}throw;}await callback.ConfigureAwait(false);
   await messages.JoinCurrentFrameChildrenAsync(stop.Token).ConfigureAwait(false);
  }while(broker.Inspect().Unsettled!=0||messages.CaptureUsage().PendingReceipts!=0);
 }
 public async ValueTask CompleteCurrentFrameAsync(CancellationToken token)
 {await JoinCurrentFrameAsync(token).ConfigureAwait(false);await messages.CompleteCurrentFrameAsync(token).ConfigureAwait(false);}
}
