using System.Globalization;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>EOF may observe retirement already completed by the normal independent monitor.</summary>
public static class FinancialPaperEofCompletion
{
 public static bool AlreadyCompleted(FinancialOwnedSubject subject,EsDailyExecutionPlan? plan,EsDailySingleActorEvidence? evidence,bool actualGrantAbsent)
 {
  EsDailyLegacyRouteAdmission.Require(plan?.CapitalPolicy?.Version,plan?.MaximumContracts??1);
  if(evidence is not null)EsDailyLegacyRouteAdmission.Require(evidence.Grant.CapitalPolicy?.Version,evidence.Grant.Envelope.GrossContracts);
  if(evidence is not{Retired:true})return false;
  var grant=evidence.Grant;var broker=evidence.Broker;
  if(!actualGrantAbsent||plan is null||plan.SetId!=subject.RunId||plan.Account!=subject.AccountId||plan.Contract!=subject.Contract||
   plan.Portfolio.ToString(CultureInfo.InvariantCulture)!=subject.PortfolioId||plan.Fund.ToString(CultureInfo.InvariantCulture)!=subject.FundId||
   grant.GrantId!=plan.GrantId||grant.OwnerGeneration!=plan.OwnerGeneration||grant.PortfolioId!=plan.Portfolio||grant.FundId!=plan.Fund||grant.BookId!=plan.Book||
   grant.AccountAlias!=subject.AccountId||grant.ExactContract!=subject.Contract||grant.Lane!=$"Emulator/{Uri.EscapeDataString(subject.AccountId)}/ES/Daily"||
   evidence.Session.ScopeId!=subject.RunId||evidence.Session.Contract!=subject.Contract||evidence.Session.Date!=plan.FirstSession||evidence.Publication.SetId!=plan.SetId)
   throw new InvalidDataException("FINANCIAL.ROOT.RETIRED_PAPER_ORIGINAL_SCOPE_REQUIRED");
  if(broker.AccountAlias!=subject.AccountId||broker.OwnerEpoch<=0||!broker.Account.Complete||broker.Account.AccountAlias!=subject.AccountId||
   broker.Account.SourceSequence!=broker.CommitRevision||broker.Account.Positions.Any(p=>p.SignedQuantity!=0)||
   broker.Orders.Any(o=>!o.Filled&&!o.Cancelled)||broker.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown))
   throw new InvalidDataException("FINANCIAL.ROOT.RETIRED_PAPER_CLOSED_PROOF_REQUIRED");
  var owned=broker.Orders.Where(o=>o.Identity?.GrantId==grant.GrantId).ToArray();
  if(owned.Any(o=>o.Identity!.PortfolioId!=grant.PortfolioId||o.Identity.FundId!=grant.FundId||o.Identity.Lane!=grant.Lane||
   o.Request.AccountAlias!=grant.AccountAlias||o.Request.Legs.Length!=1||o.Request.Legs[0].ContractId!=grant.ExactContract))
   throw new InvalidDataException("FINANCIAL.ROOT.RETIRED_PAPER_MATCHED_ORDERS_REQUIRED");
  foreach(var trade in owned.Where(o=>o.Filled).GroupBy(o=>o.Identity!.TradeId))
   if(!trade.Any(o=>!o.Request.IsClosing)||!trade.Any(o=>o.Request.IsClosing)||trade.Sum(o=>o.Request.Legs[0].SignedQuantity*o.FilledUnits)!=0)
    throw new InvalidDataException("FINANCIAL.ROOT.RETIRED_PAPER_MATCHED_ORDERS_REQUIRED");
  return true;
 }
}
