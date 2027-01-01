using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Normal fenced recovery must prove this exact opening cancelled without execution.
/// Flatness alone, an old fence or a lost reply cannot discharge source ownership.</summary>
public static class EsDailyRamCancellationRecovery
{
 public static bool CanRelease(BrokerSubmissionRecovery coverage,BrokerSubmissionOwnership owner,long previousOwnerEpoch,
  Guid grantId,Guid decisionId,Guid operationId,bool normalOwnerReady)
 {
  if(!normalOwnerReady||!owner.ExclusiveOwnerActive||owner.OwnerEpoch<=previousOwnerEpoch||coverage.OwnerEpoch!=owner.OwnerEpoch||
   coverage.BrokerGeneration!=owner.BrokerGeneration||coverage.CommitRevision<owner.CommitRevision||coverage.AccountAlias!=owner.AccountAlias||
   coverage.Account.AccountAlias!=owner.AccountAlias||!coverage.Account.Complete||coverage.Account.Positions.Any(p=>p.SignedQuantity!=0)||
   coverage.Orders.Any(o=>!o.Filled&&!o.Cancelled)||coverage.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown))return false;
  var orders=coverage.Orders.Where(o=>o.Request.OperationId==operationId).ToArray();
  if(orders.Length!=1)return false;
  var order=orders[0];
  return order.Request.AccountAlias==owner.AccountAlias&&!order.Request.IsClosing&&order.Cancelled&&!order.Filled&&order.FilledUnits==0&&
   order.Identity is{} identity&&identity.OperationId==operationId&&identity.DecisionId==decisionId&&identity.GrantId==grantId&&
   !coverage.Observations.Any(o=>o.Kind==BrokerObservationKind.Execution&&(o.OperationId==operationId||o.BrokerOrderId==order.Request.BrokerOrderId));
 }
}
