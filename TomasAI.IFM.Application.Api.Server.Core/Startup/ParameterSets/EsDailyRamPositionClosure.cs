using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Pure release predicate over normal authoritative broker coverage. The caller has
/// already reconciled the same cut through normal financial accounting; no flat-only shortcut.</summary>
public static class EsDailyRamPositionClosure
{
 public static bool CanRelease(BrokerSubmissionRecovery coverage,Guid grantId,Guid openingOperationId,bool closeJoined)
 {
  if(!closeJoined||!coverage.Account.Complete||coverage.Account.Positions.Any(p=>p.SignedQuantity!=0)||
   coverage.Orders.Any(o=>!o.Filled&&!o.Cancelled)||coverage.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown))return false;
  var openings=coverage.Orders.Where(o=>o.Request.OperationId==openingOperationId&&!o.Request.IsClosing&&o.Filled&&o.Identity?.GrantId==grantId).ToArray();
  if(openings.Length!=1)return false;
  var trade=openings[0].Identity!.TradeId;
  return coverage.Orders.Any(o=>o.Request.IsClosing&&o.Filled&&o.Identity?.GrantId==grantId&&o.Identity.TradeId==trade);
 }
}
