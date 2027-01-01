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
 public async ValueTask<EsDailySubmissionResult> SubmitSnapshotOpeningAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
 {
  var current=running;
  if(environment.IsDevelopment()&&replay is null&&current is not null)
  {
   try{services.GetService<EsDailyWorkflowConsoleObserver>()?.TrackOpening(input,current.Grant,current.Session.OwnerEpoch);}
   catch(Exception error){logger.LogWarning(error,"Snapshot opening console provenance could not be observed");}
  }
  TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionProposal? preparedProposal=null;
  if(current is not null&&replay?.RamSource is{} ram)
  {
   var captured=PreparedOpeningCallback();
   current.Session.SnapshotOpeningPrepared=proposal=>{preparedProposal=proposal;using var scope=captured?.Enter();ram.BindBrokerOperation(proposal.DecisionId,proposal.IntentId);openingProposals[proposal.IntentId]=proposal;PublishPreparedWaveOpening(proposal.IntentId);NotifyRamFinancialChange();};
  }
  Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch=current is null?null:current.Session.SubmitSnapshotOpeningAsync;
  var notificationContext=CaptureSubmissionNotificationContext(input);
  var originalState=CurrentState;
  var materialResponse=EsDailySnapshotSubmissionForwarder.Forward(input,token,Volatile.Read(ref snapshotDispatchDisposed)!=0,
   current is not null&&Ready&&ReferenceEquals(current,running),current?.Id,dispatch).AsTask();
  async Task<EsDailySubmissionResult> ObserveActualResponse()
  {
   var actual=await materialResponse.ConfigureAwait(false);
   PublishSnapshotSubmissionOutcome(notificationContext,actual);
   if(replay?.RamSource is{} source&&source.TryReleaseDefinitiveNonDispatch(input.TechnicalDecisionId,actual))
   {
    foreach(var cached in openingProposals)
     if(cached.Value.DecisionId==input.TechnicalDecisionId)openingProposals.TryRemove(cached.Key,out _);
    PublishWaveDefinitiveNonDispatch(actual);
    PublishRamFinancialStateChanged();
   }
   return actual;
  }
  // Captured Run lease remains owned until the actual broker task finishes, even after a response timeout.
  var actualResult=RunOwnedSubmissionResponse(ObserveActualResponse);
  if(!originalState.PendingSnapshotSubmissionResponses.TryAdd(input.TechnicalDecisionId,actualResult))
   throw new InvalidOperationException("ES_DAILY.PAPER.DUPLICATE_SUBMISSION_RESPONSE");
  if(current is null)return await actualResult.ConfigureAwait(false);
  return await EsDailyBrokerResponseWait.WaitAsync(actualResult,current.Session.SubmissionResponseDeadline,()=>
  {
   var unknown=new EsDailySubmissionResult(Guid.Empty,preparedProposal?.IntentId??Guid.Empty,"Unresolved","BrokerResponseDeadlineExceeded");
   PublishSnapshotSubmissionOutcome(notificationContext,unknown);
   return unknown;
  }).ConfigureAwait(false);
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
  if(input.Protection is{} proof&&proof.ProofSession!=current)return Rejected("SnapshotSourceSessionMismatch");
  return dispatch(input,token);
 }
 static ValueTask<EsDailySubmissionResult> Rejected(string reason)=>ValueTask.FromResult(new EsDailySubmissionResult(Guid.Empty,Guid.Empty,"Rejected",reason));
}
