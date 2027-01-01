using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
 /// <summary>Actual awaited broker-owner responses; observers must enqueue persistence off this callback.</summary>
 public event Action<IBrokerSubmissionNotification>? SubmissionNotification;
 public IBrokerSubmissionNotification? LastSubmissionNotification {get;private set;}
 public Exception? SubmissionNotificationDeliveryFailure {get;private set;}

 public async Task JoinSnapshotSubmissionResponsesAsync(CancellationToken token)
 {
  var responses=CurrentState.PendingSnapshotSubmissionResponses;
  await Task.WhenAll(responses.Values).WaitAsync(token).ConfigureAwait(false);
  foreach(var pair in responses)
   if(pair.Value.IsCompletedSuccessfully)responses.TryRemove(pair.Key,out _);
 }
 Task<EsDailySubmissionResult> RunOwnedSubmissionResponse(Func<Task<EsDailySubmissionResult>> response)
 {
  var captured=runContexts?.CaptureCurrent();
  try{return Task.Run(async()=>{using(captured)using(captured?.Enter())return await response().ConfigureAwait(false);},CancellationToken.None);}
  catch{captured?.Dispose();throw;}
 }

 BrokerSubmissionContext? CaptureSubmissionNotificationContext(EsDailySnapshotRiskInputEnvelope input)
 {
  var current=running;
  if(current is null)return null;
  return new(current.Id.ScopeId,input.EvaluationId,input.Snapshot.Identity.OriginalTriggerId.ToString("D"),
   broker.GetType().Name,broker.Environment,broker.AccountAlias,current.Grant.OwnerGeneration,current.Session.OwnerEpoch,
   Guid.Empty,current.Grant.ExactContract,null,(replay?.Clock??TimeProvider.System).GetUtcNow().UtcDateTime,input.TechnicalDecisionId);
 }
 void PublishSnapshotSubmissionOutcome(BrokerSubmissionContext? captured,EsDailySubmissionResult result)
 {
  if(captured is null)return;
  openingProposals.TryGetValue(result.IntentId,out var proposal);
  var context=captured with {OperationId=result.IntentId,Contract=proposal?.Contract??captured.Contract,
   SignedQuantity=proposal?.SignedQuantity,BrokerOwnerEpoch=proposal?.BrokerOwnerEpoch??captured.BrokerOwnerEpoch};
  var now=(replay?.Clock??TimeProvider.System).GetUtcNow().UtcDateTime;
  IBrokerSubmissionNotification notification;
  try{notification=BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,result.Outcome,result.Category,
   result.BrokerOrderId,result.CommandId==Guid.Empty?context.TechnicalRequestId.ToString("D"):result.CommandId.ToString("D"),now);}
  catch(Exception failure){SubmissionNotificationDeliveryFailure=failure;return;}
  LastSubmissionNotification=notification;
  if(SubmissionNotification is not{} observers)return;
  foreach(Action<IBrokerSubmissionNotification> observer in observers.GetInvocationList())
   try{observer(notification);}catch(Exception failure){SubmissionNotificationDeliveryFailure=failure;}
 }
}
