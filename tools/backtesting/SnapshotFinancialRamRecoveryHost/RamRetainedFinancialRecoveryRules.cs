using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
namespace Ifm.SnapshotFinancialRamRecoveryHost;
public static class RamRetainedFinancialRecoveryRules
{
 public static void RequireHistory(RamRetainedFinancialRecoveryBinding b,EsDailyExecutionGrant grant,EsDailyExecutionProposal original,BrokerSubmissionRecovery c,long actualOwner,bool afterRecovery)
 {
  if(c.AccountAlias!=b.Account||!c.Account.Complete||c.Account.AccountAlias!=b.Account||c.OwnerEpoch!=actualOwner||c.CommitRevision<b.MinimumBrokerCommitRevision||c.Orders is null||c.Identities is null||c.Observations is null||c.Receipts is null||
   c.Orders.Any(x=>x.Identity is null||x.Identity.GrantId!=grant.GrantId||x.Identity.Lane!=b.Lane||x.Identity.PortfolioId!=b.PortfolioId||x.Identity.FundId!=b.FundId||x.Identity.TradeId!=b.TradeId||x.Request.AccountAlias!=b.Account||x.Request.Legs.Length!=1||x.Request.Legs[0].ContractId!=b.Contract)||
   c.Identities.Length!=c.Orders.Length||c.Identities.Any(x=>!c.Orders.Any(o=>o.Identity==x))||
   c.Receipts.Any(x=>x.Outcome==BrokerDispatchOutcome.OutcomeUnknown||!c.Orders.Any(o=>o.Request.OperationId==x.OperationId&&o.Request.BrokerOrderId==x.BrokerOrderId)))Fail();
  var opens=c.Orders.Where(x=>!x.Request.IsClosing).ToArray();var closes=c.Orders.Where(x=>x.Request.IsClosing).ToArray();
  if(opens.Length!=1||!opens[0].Filled||opens[0].Cancelled||opens[0].FilledUnits!=1||opens[0].Request.OperationId!=b.OpeningOperationId||opens[0].Identity!.OperationId!=b.OpeningOperationId||
   opens[0].Identity!.OrderId!=b.OpeningOrderId||opens[0].Identity!.DecisionId!=b.OpeningDecisionId||opens[0].Request.Legs[0].SignedQuantity!=original.SignedQuantity||
   opens[0].Request.BrokerOrderId!=$"ESD/{b.PortfolioId}/{b.FundId}/{b.OpeningOrderId}/{b.TradeId}"||closes.Length>1||
   closes.Any(x=>x.Identity!.DecisionId!=b.CloseDecisionId||x.Request.Legs[0].SignedQuantity!=-original.SignedQuantity||x.Identity!.OperationId!=x.Request.OperationId))Fail();
  if(b.OriginalPendingClose is{} pending){if(closes.Length!=1)Fail();RamRetainedPendingCloseIntent.Read(pending).Require(b,original,closes[0]);}
  else if(!afterRecovery&&closes.Length!=0)Fail();
  var positions=c.Account.Positions.Where(x=>x.SignedQuantity!=0).ToArray();
  if(closes.Length==1&&closes[0].Filled){if(positions.Length!=0)Fail();}
  else if(positions.Length!=1||positions[0].ContractId!=b.Contract||positions[0].SignedQuantity!=original.SignedQuantity)Fail();
  if(c.Observations.Any(x=>x.AccountAlias!=b.Account||!string.IsNullOrEmpty(x.ContractId)&&x.ContractId!=b.Contract||
   !c.Orders.Any(o=>o.Request.BrokerOrderId==x.BrokerOrderId&&o.Request.OperationId==x.OperationId)))Fail();
 }
 [System.Diagnostics.CodeAnalysis.DoesNotReturn]
 static void Fail()=>throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_BROKER_HISTORY_REQUIRED");
}
