using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ViewModels;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyWorkflowConsoleObserver
{
 sealed record Opening(Guid TechnicalDecisionId,string Namespace,string Scope,string EvaluationId,string SnapshotId,string Contract,string Account,Guid GrantId,long GrantRevision,long OwnerEpoch);
 readonly object financialGate=new();
 readonly Dictionary<Guid,Opening> openingRequests=[];
 readonly Queue<Guid> openingOrder=[];
 readonly HashSet<Guid> financialNotified=[];
 readonly Queue<Guid> financialNotificationOrder=[];

 /// <summary>Called only at actual frozen snapshot financial forwarding, never on risk approval.
 /// Records provenance without approving, submitting, waiting for or retrying an order.</summary>
 public void TrackOpening(EsDailySnapshotRiskInputEnvelope input,EsDailyExecutionGrant grant,long ownerEpoch)
 {
  var contract=input.Snapshot.InstrumentSession.Value?.Contract;
  if(input.TechnicalDecisionId==Guid.Empty||grant.GrantId==Guid.Empty||ownerEpoch<=0||input.EvaluationId!=input.Snapshot.Identity.EvaluationId||
   contract is not{Status:EsDailyFieldStatus.Present,Value:not null}||contract.Value!=grant.ExactContract)return;
  var identity=input.Snapshot.Identity;
  var actual=new Opening(input.TechnicalDecisionId,identity.Namespace,identity.EvaluationScopeId,identity.EvaluationId,identity.SnapshotId,contract.Value,grant.AccountAlias,grant.GrantId,grant.GrantRevision,ownerEpoch);
  lock(financialGate)
  {
   if(openingRequests.TryGetValue(input.TechnicalDecisionId,out var prior)){if(prior!=actual)Interlocked.Increment(ref dropped);return;}
   if(openingRequests.Count>=256){openingRequests.Remove(openingOrder.Dequeue());Interlocked.Increment(ref dropped);}
   openingRequests.Add(input.TechnicalDecisionId,actual);openingOrder.Enqueue(input.TechnicalDecisionId);
  }
 }

 /// <summary>Consumes the normal monitor's already-read atomic broker cut. No broker read or financial mutation.</summary>
 public void ObserveFinancialCoverage(BrokerSubmissionRecovery coverage)
 {
  lock(financialGate)
  {
   foreach(var order in coverage.Orders)
   {
    if(order.Request.IsClosing||order.Identity is not{} identity||!openingRequests.TryGetValue(identity.DecisionId,out var source))continue;
    if(coverage.AccountAlias!=source.Account||order.Request.AccountAlias!=source.Account||identity.OwnerEpoch!=source.OwnerEpoch||coverage.OwnerEpoch<source.OwnerEpoch||
     identity.GrantId!=source.GrantId||identity.GrantRevision!=source.GrantRevision||identity.OperationId!=order.Request.OperationId||
     order.Request.Legs.Length!=1||order.Request.Legs[0].ContractId!=source.Contract)continue;
    var accepted=coverage.Receipts.FirstOrDefault(r=>r.Outcome==BrokerDispatchOutcome.AcceptedForDispatch&&r.OperationId==order.Request.OperationId&&r.BrokerOrderId==order.Request.BrokerOrderId);
    if(accepted is null||accepted.RecordedAtUtc.Kind!=DateTimeKind.Utc||accepted.RecordedAtUtc==default)continue;
    // Acceptance comes from the matching opening operation. Pending/unknown/refused proposals emit nothing.
    var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"EsDailyOpeningConsole/v1/{source.Namespace}/{source.Scope}/{source.TechnicalDecisionId:D}/{source.GrantId:D}/{source.OwnerEpoch}/{accepted.OperationId:D}")).AsSpan(0,16));
    if(financialNotified.Contains(id))continue;
    var message=new StatusConsoleLoggedEvent{Id=id,CommandId=id,Subject=new(ActorType.Notify,StatusConsoleLoggedEvent.Actor,StatusConsoleLoggedEvent.Verb,LogSourceType.Trade.ToString()),EntityId=new(LogSourceType.Trade.ToString()),ReceivedOn=accepted.RecordedAtUtc,
     StatusConsoleLog=new(accepted.RecordedAtUtc,0,LogSourceType.Trade,$"Order Submitted: {(order.Request.Legs[0].SignedQuantity>0?"Buy":"Sell")} {Math.Abs((long)order.Request.Legs[0].SignedQuantity)} {source.Contract}, order {accepted.BrokerOrderId}, accepted at {accepted.RecordedAtUtc:O} (trade {identity.TradeId}). "+accepted.Detail)};
    if(!pending.Writer.TryWrite((null,null,message))){Interlocked.Increment(ref dropped);continue;}
    financialNotified.Add(id);financialNotificationOrder.Enqueue(id);if(financialNotificationOrder.Count>1024)financialNotified.Remove(financialNotificationOrder.Dequeue());
   }
  }
 }
}
