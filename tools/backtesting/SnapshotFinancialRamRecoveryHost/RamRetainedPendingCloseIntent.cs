using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialRamRecoveryHost;
/// <summary>Original immutable broker intent plus its independently exported committed financial proposal. No new order is authorized.</summary>
public sealed record RamRetainedPendingCloseIntent(string Contract,BrokerRecoveredSubmission Original,EsDailyExecutionProposal Proposal)
{
 public static RamRetainedPendingCloseIntent Read(WorkerPinnedFile pin){RamRecoveryFiles.Verify(pin);return RamRecoveryFiles.ReadJson<RamRetainedPendingCloseIntent>(pin.Path,1048576);}
 public void Require(RamRetainedFinancialRecoveryBinding binding,EsDailyExecutionProposal opening,BrokerRecoveredSubmission actual)
 {
  var request=actual.Request;var identity=actual.Identity;
  if(Contract!="RAM.RetainedMatchedCloseIntent.v1"||Original.Identity is null||identity is null||
   FinancialCanonicalHash.Compute(request)!=FinancialCanonicalHash.Compute(Original.Request)||FinancialCanonicalHash.Compute(identity)!=FinancialCanonicalHash.Compute(Original.Identity)||
   !request.IsClosing||request.AccountAlias!=binding.Account||request.Legs.Length!=1||request.Legs[0].ContractId!=binding.Contract||request.Legs[0].SignedQuantity!=-opening.SignedQuantity||
   request.ComponentId!=opening.DecisionId||identity.DecisionId!=binding.CloseDecisionId||identity.OperationId!=request.OperationId||identity.TradeId!=binding.TradeId||identity.OrderId<=0||
   request.BrokerOrderId!=$"ESD/{binding.PortfolioId}/{binding.FundId}/{identity.OrderId}/{binding.TradeId}"||actual.Cancelled||actual.Revision!=Original.Revision||
   actual.FilledUnits!=(actual.Filled?1:0)||!actual.Filled&&request.ValidUntilUtc<binding.RecoveryBusinessUtc||
   Proposal.PayloadHash!=EsDailyExecutionPayloadHash.Compute(Proposal)||request.ApprovalHash!=Proposal.PayloadHash||request.ContractReferenceHash!=Proposal.PolicyHash||request.SignedNetDebitLimit!=Proposal.LimitPrice*Proposal.SignedQuantity||request.ValidUntilUtc!=Proposal.ValidUntilUtc||Proposal.IntentId!=request.OperationId||Proposal.DecisionId!=identity.DecisionId||Proposal.ExistingTradeId!=binding.TradeId||Proposal.SignedQuantity!=-opening.SignedQuantity||Proposal.Contract!=binding.Contract)
   throw new InvalidDataException("RECOVERY.EXACT_PERSISTED_PENDING_CLOSE_REQUIRED");
 }
 public void RequireSameDurableProposal(EsDailyExecutionProposal proposal)
 {if(FinancialCanonicalHash.Compute(proposal)!=FinancialCanonicalHash.Compute(Proposal))throw new InvalidDataException("RECOVERY.PINNED_CLOSE_RESERVATION_REQUIRED");}
}
