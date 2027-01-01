using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.TradeBroker;

/// <summary>Normalizes authoritative acknowledgement, never a local enqueue or dispatch result.</summary>
public static class BrokerSubmissionOutcomeNotifications
{
 /// <summary>Pending is not a terminal outcome; this maps only actual broker response facts.</summary>
 public static string WorkflowPhase(IBrokerSubmissionNotification notification)=>notification switch {
  OrderSubmissionAcceptedEvent=>"Accepted",
  OrderSubmissionFailedEvent{Certainty:BrokerSubmissionFailureCertainty.DefiniteRejected}=>"Rejected",
  OrderSubmissionFailedEvent{Certainty:BrokerSubmissionFailureCertainty.DefiniteNotSubmitted}=>"Failed",
  _=>"Unknown"};

 /// <summary>Late authoritative evidence may resolve unknown; duplicates cannot undo a known outcome.</summary>
 public static bool CanAdvance(IBrokerSubmissionNotification? previous,IBrokerSubmissionNotification next)
 {
  ArgumentNullException.ThrowIfNull(next);
  if(previous is null || previous.Context!=next.Context)return true;
  if(previous is not OrderSubmissionFailedEvent{Certainty:BrokerSubmissionFailureCertainty.OutcomeUnknown})return false;
  return next is not OrderSubmissionFailedEvent{Certainty:BrokerSubmissionFailureCertainty.OutcomeUnknown};
 }

 public static IBrokerSubmissionNotification FromAcknowledged(BrokerSubmissionContext context,
  BrokerAcknowledgedSubmissionReceipt receipt, string evidenceId)
 {
  ArgumentNullException.ThrowIfNull(receipt);
  if(receipt.OperationId!=context.OperationId || receipt.OwnerEpoch!=context.BrokerOwnerEpoch)
   throw new ArgumentException("BrokerSubmission.ACKNOWLEDGEMENT_CORRELATION_MISMATCH",nameof(receipt));
  return FromOwnerOutcome(context,receipt.AcceptedForProcessing?"Accepted":"Refused",receipt.Category,
   receipt.BrokerOrderId,evidenceId,receipt.AcknowledgedAtUtc);
 }
 /// <summary>Accepted/Refused must come from the single actor's awaited SubmitAcknowledgedAsync receipt.</summary>
 public static IBrokerSubmissionNotification FromOwnerOutcome(BrokerSubmissionContext context,string outcome,
  string category,string? brokerOrderId,string evidenceId,DateTime occurredAtUtc)
 {
  ArgumentNullException.ThrowIfNull(context);
  if(context.RunId==Guid.Empty || context.OwnerGeneration==Guid.Empty || context.BrokerOwnerEpoch<0 ||
   context.Environment==BrokerEnvironment.Unknown || !Enum.IsDefined(context.Environment) ||
   context.RequestedAtUtc.Kind!=DateTimeKind.Utc || occurredAtUtc.Kind!=DateTimeKind.Utc || occurredAtUtc<context.RequestedAtUtc ||
   string.IsNullOrWhiteSpace(context.WorkflowId) || string.IsNullOrWhiteSpace(context.SourceEventId) ||
   string.IsNullOrWhiteSpace(context.Broker) || string.IsNullOrWhiteSpace(context.AccountAlias) ||
   string.IsNullOrWhiteSpace(context.Contract) || string.IsNullOrWhiteSpace(evidenceId) || string.IsNullOrWhiteSpace(outcome))
   throw new ArgumentException("BrokerSubmission.INVALID_RESPONSE_CONTEXT",nameof(context));
  if(outcome=="Accepted" && context.OperationId!=Guid.Empty && context.SignedQuantity is not null and not 0 && !string.IsNullOrWhiteSpace(brokerOrderId))
   return new OrderSubmissionAcceptedEvent(Guid.NewGuid(),context,brokerOrderId,evidenceId,occurredAtUtc,category);
  var certainty=outcome switch {
   "Refused"=>BrokerSubmissionFailureCertainty.DefiniteRejected,
   "Rejected"=>BrokerSubmissionFailureCertainty.DefiniteNotSubmitted,
   _=>BrokerSubmissionFailureCertainty.OutcomeUnknown};
  var explanation=certainty switch {
   BrokerSubmissionFailureCertainty.DefiniteRejected=>"Broker rejected the submission: "+category+".",
   BrokerSubmissionFailureCertainty.DefiniteNotSubmitted=>"Financial admission did not submit the order: "+category+".",
   _=>"Broker submission outcome is unresolved ("+category+"); additional entries remain blocked."};
  return new OrderSubmissionFailedEvent(Guid.NewGuid(),context,certainty,string.IsNullOrWhiteSpace(category)?"BrokerSubmission.RESPONSE_UNKNOWN":category,
   explanation,brokerOrderId,evidenceId,occurredAtUtc);
 }
}
