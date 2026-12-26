using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
[assembly:InternalsVisibleTo("SnapshotPaperDispatch.UnitTests")]
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
 int snapshotDispatchDisposed;
 /// <summary>Routes the protected immutable snapshot to the current actual session. The existing
 /// session producer and financial actor remain the only preparation/admission/acknowledgment path.</summary>
 public ValueTask<EsDailySubmissionResult> SubmitSnapshotOpeningAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
 {
  var current=running;
  Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch=current is null?null:current.Session.SubmitSnapshotOpeningAsync;
  return EsDailySnapshotSubmissionForwarder.Forward(input,token,Volatile.Read(ref snapshotDispatchDisposed)!=0,
   current is not null&&Ready&&ReferenceEquals(current,running),current?.Id,dispatch);
 }
 public override void Dispose(){Interlocked.Exchange(ref snapshotDispatchDisposed,1);base.Dispose();}
}
/// <summary>Technical current-owner routing only. No eligibility, sizing, grant creation or retry is added.</summary>
internal static class EsDailySnapshotSubmissionForwarder
{
 internal static ValueTask<EsDailySubmissionResult> Forward(EsDailySnapshotRiskInputEnvelope input,CancellationToken token,
  bool disposed,bool ready,EsDailySessionEntityId? current,Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch)
 {
  ArgumentNullException.ThrowIfNull(input);token.ThrowIfCancellationRequested();
  if(disposed)return Rejected("PaperOwnerDisposed");
  if(!ready||current is null||dispatch is null)return Rejected("SessionNotReady");
  if(input.Protection is{} proof&&proof.Signal.Session!=current)return Rejected("SnapshotSourceSessionMismatch");
  return dispatch(input,token);
 }
 static ValueTask<EsDailySubmissionResult> Rejected(string reason)=>ValueTask.FromResult(new EsDailySubmissionResult(Guid.Empty,Guid.Empty,"Rejected",reason));
}
