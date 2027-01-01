using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.TradeBroker;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyTypedNormalFinancialComposition
{
 EsDailyAsyncHandoffState submissionHandoffOutcome=new("Idle");
 readonly System.Collections.Concurrent.ConcurrentDictionary<string,Guid> submissionGroups=new(StringComparer.Ordinal);
 readonly object submissionNotificationGate=new();
 int submissionNotificationsSubscribed;
 void EnsureSubmissionNotifications()
 {
  if(Interlocked.CompareExchange(ref submissionNotificationsSubscribed,1,0)==0)
   resources.Paper.SubmissionNotification+=ObserveSubmissionResponse;
 }
 void StopSubmissionNotifications()
 {
  if(Interlocked.Exchange(ref submissionNotificationsSubscribed,0)==1)
   resources.Paper.SubmissionNotification-=ObserveSubmissionResponse;
 }
 void ObserveSubmissionResponse(IBrokerSubmissionNotification notification)
 {
  if(submissionGroups.TryGetValue(notification.Context.WorkflowId,out var groupId))ObserveGroupSubmission(groupId,notification);
 }

 IBrokerSubmissionNotification? lastSubmissionNotification;
 public IBrokerSubmissionNotification? LastSubmissionNotification=>Volatile.Read(ref lastSubmissionNotification);
 /// <summary>Normalized notification broadcast for the original material operation, not local handoff admission.</summary>
 public event Action<IBrokerSubmissionNotification>? SubmissionNotification;
 public Exception? SubmissionNotificationDeliveryFailure {get;private set;}
 public EsDailyAsyncHandoffState ReadSubmissionHandoffOutcome(Guid groupId)
 {
  var value=Volatile.Read(ref submissionHandoffOutcome);
  return value.GroupId==groupId?value:new("Unknown",groupId,"BrokerSubmissionResponseUnavailable");
 }
 void ObserveGroupSubmission(Guid groupId,IBrokerSubmissionNotification notification)
 {
  if(notification.Context.RunId!=resources.Replay.RunId || notification.Context.AccountAlias!=plan.Account ||
   notification.Context.OwnerGeneration!=plan.OwnerGeneration)return;
  lock(submissionNotificationGate)
  {
   if(!BrokerSubmissionOutcomeNotifications.CanAdvance(lastSubmissionNotification,notification))return;
   Volatile.Write(ref lastSubmissionNotification,notification);
   var state=new EsDailyAsyncHandoffState(BrokerSubmissionOutcomeNotifications.WorkflowPhase(notification),groupId,
    notification is OrderSubmissionAcceptedEvent accepted?accepted.BrokerOrderId:((OrderSubmissionFailedEvent)notification).Code);
   Volatile.Write(ref submissionHandoffOutcome,state);
  }
  if(SubmissionNotification is not{} observers)return;
  foreach(Action<IBrokerSubmissionNotification> observer in observers.GetInvocationList())
   try{observer(notification);}catch(Exception failure){SubmissionNotificationDeliveryFailure=failure;}
 }
}
