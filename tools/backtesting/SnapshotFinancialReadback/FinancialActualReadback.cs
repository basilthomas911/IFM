using System.Globalization;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialReadback;
/// <summary>Financial observations only. No expected PnL, evaluator, order, posting, exit or clock action.</summary>
public static class FinancialActualReadback
{
 public static FinancialActualReadbackAssessment Assess(FinancialActualReadbackInputs x,FinancialActualReadbackLimits limits)
 {
  limits.Require();var s=x.Subject;
  if(s.RunId==Guid.Empty||s.ControlGeneration<=0||!int.TryParse(s.PortfolioId,NumberStyles.None,CultureInfo.InvariantCulture,out var portfolio)||portfolio<=0||!int.TryParse(s.FundId,NumberStyles.None,CultureInfo.InvariantCulture,out var fund)||fund<=0||string.IsNullOrWhiteSpace(s.AccountId)||x.Coverage.AccountAlias!=s.AccountId||x.Coverage.Account.AccountAlias!=s.AccountId||x.Ownership.AccountAlias!=s.AccountId)throw new InvalidDataException("FINANCIAL.READBACK.ORIGINAL_SUBJECT_MISMATCH");
  if(x.Coverage.Orders.Length>limits.MaximumOrders||x.Coverage.Observations.Length>limits.MaximumObservations||x.Coverage.Receipts.Length>limits.MaximumObservations||x.PostingReceipts.Length>limits.MaximumOrders||x.Coverage.Account.Positions.Length>limits.MaximumOrders||(x.Paper?.Sources.Length??0)>limits.MaximumSourceEvents||(x.Paper?.ExitFrames.Length??0)>limits.MaximumExitFrames||(x.Ledger.Value?.Capacity.Scopes.Length??0)>limits.MaximumCapacityScopes)throw new InvalidDataException("FINANCIAL.READBACK.COLLECTION_BOUND");
  if(x.ActualDrainBoundary is {} boundary)Ifm.SnapshotFinancialOwnedInvocation.FinancialNativeDrainRules.Require(s,boundary.NativeTradeEpoch,x.Cut,boundary);
  var pending=new HashSet<string>(StringComparer.Ordinal);void Need(bool condition,string code){if(!condition)pending.Add(code);}
  Need(x.Coverage.Account.Complete,"BrokerAccountIncomplete");Need(x.Ownership.BrokerGeneration==x.Coverage.BrokerGeneration&&x.Ownership.CommitRevision==x.Coverage.CommitRevision,"BrokerReadCutChanged");
  Need(!x.Ownership.ExclusiveOwnerActive,"ExclusiveBrokerOwnerStillActive");Need(!x.NativeFrameUnconfirmed&&x.ActualNativeAcknowledgedSequence==(x.ActualDrainBoundary?.ActualDrainCut??x.Cut).NativeAcknowledgedSequence,"NativeSourceCutNotConfirmed");
  if(x.Paper is{} paper){if(paper.Grant.PortfolioId!=portfolio||paper.Grant.FundId!=fund||paper.Grant.AccountAlias!=s.AccountId||paper.Grant.ExactContract!=s.Contract||paper.Session.ScopeId!=s.RunId||paper.Session.Contract!=s.Contract)throw new InvalidDataException("FINANCIAL.READBACK.PAPER_OWNER_MISMATCH");Need(paper.Retired,"PaperOwnerNotRetired");}else pending.Add("PaperEvidenceNotObserved");
  decimal? position=x.Coverage.Account.Complete?x.Coverage.Account.Positions.Sum(p=>(decimal)Math.Abs((long)p.SignedQuantity)):null;if(position is >0)pending.Add("OpenBrokerPositions");
  var unknown=x.Coverage.Receipts.LongCount(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown);Need(unknown==0,"UnconfirmedBrokerWrites");
  var opening=0;var closing=0;var fills=0;var fees=0;
  foreach(var order in x.Coverage.Orders){
   if(order.Request.AccountAlias!=s.AccountId||order.Request.Environment!=BrokerEnvironment.Emulator||order.Identity is{} id&&(id.PortfolioId!=portfolio||id.FundId!=fund||id.OperationId!=order.Request.OperationId))throw new InvalidDataException("FINANCIAL.READBACK.ORDER_OWNER_MISMATCH");
   Need(order.Filled||order.Cancelled,"PendingBrokerOrder:"+order.Request.OperationId.ToString("N"));if(!order.Filled)continue;if(order.Identity is null)throw new InvalidDataException("FINANCIAL.READBACK.FILLED_ORDER_IDENTITY_MISSING");
   if(order.Request.IsClosing)closing++;else opening++;
   var executions=x.Coverage.Observations.Where(f=>f.BrokerOrderId==order.Request.BrokerOrderId&&f.Kind==BrokerObservationKind.Execution).ToArray();var commissions=x.Coverage.Observations.Where(f=>f.BrokerOrderId==order.Request.BrokerOrderId&&f.Kind==BrokerObservationKind.Commission).ToArray();fills+=executions.Length;fees+=commissions.Length;
   Need(executions.Length==1&&commissions.Length==1,"ExactFillFeePairNotObserved:"+order.Request.OperationId.ToString("N"));
   if(executions.Length==1&&commissions.Length==1&&(executions[0].AccountAlias!=s.AccountId||commissions[0].AccountAlias!=s.AccountId||executions[0].ContractId!=s.Contract||executions[0].ExternalExecutionId!=commissions[0].ExternalExecutionId||executions[0].ComponentId!=order.Request.ComponentId||Math.Abs((long)executions[0].SignedQuantity)!=order.FilledUnits))throw new InvalidDataException("FINANCIAL.READBACK.ACTUAL_FILL_FEE_IDENTITY_MISMATCH");
   var receipts=x.PostingReceipts.Where(r=>r.OperationId==order.Request.OperationId).ToArray();if(receipts.Length!=1||receipts[0].Read.Status!=FinancialReadStatus.Found||receipts[0].Read.Value?.Batch is not{} batch){pending.Add("CommittedPostingNotObserved:"+order.Request.OperationId.ToString("N"));continue;}
   if(batch.Id==Guid.Empty||batch.PortfolioId!=portfolio||batch.OperationId!=order.Request.OperationId||batch.Receipt.OperationId!=batch.OperationId||batch.Receipt.CompletedEventId!=batch.Id||batch.Receipt.InputHash!=batch.InputHash||batch.Receipt.Items.Length==0||batch.Receipt.FinancialRevision<=0)throw new InvalidDataException("FINANCIAL.READBACK.POSTING_RECEIPT_IDENTITY_MISMATCH");Need(x.Ledger.FinancialRevision>=batch.Receipt.FinancialRevision,"LedgerBehindCommittedPosting");
  }
  foreach(var trade in x.Coverage.Orders.Where(o=>o.Filled&&o.Identity is not null).GroupBy(o=>o.Identity!.TradeId)){
   Need(trade.Count(o=>!o.Request.IsClosing)==1&&trade.Count(o=>o.Request.IsClosing)==1,"TradeFillPairIncomplete:"+trade.Key.ToString(CultureInfo.InvariantCulture));
   var ids=trade.Select(o=>o.Request.BrokerOrderId).ToHashSet(StringComparer.Ordinal);Need(x.Coverage.Observations.Where(o=>o.Kind==BrokerObservationKind.Execution&&ids.Contains(o.BrokerOrderId)).Sum(o=>(long)o.SignedQuantity)==0,"TradeFillQuantityNotFlat:"+trade.Key.ToString(CultureInfo.InvariantCulture));
  }
  Need(x.Writers.UnsettledOrders==0&&x.Writers.UnsettledAccounts==0,"BrokerObservationCallbacksUnsettled");Need(x.Writers.AccountObservationHealthy||x.Writers.ActualOwnersJoined,"AccountObservationUnhealthy");
  var ledger=x.Ledger.Status==FinancialReadStatus.Found?x.Ledger.Value:null;Need(ledger is not null,"LedgerSnapshotNotObserved");
  if(ledger is not null){Need(ledger.Balances.AvailableCash==x.Coverage.Account.CashBalance,"BrokerLedgerCashMismatch");Need(ledger.Balances.PendingWithdrawals==0,"PendingWithdrawals");Need(ledger.Capacity.ReservedFundLossCapital is 0,"FundLossCapitalNotReleasedOrUnknown");Need(ledger.Capacity.Scopes.All(v=>v.Held==0&&v.Working==0&&v.Position==0),"FinancialCapacityStillConsumed");}
  Need(x.TrialBalance.Status==FinancialReadStatus.Found&&x.TrialBalance.Value?.Balanced==true,"BalancedTrialBalanceNotObserved");Need(x.TrialBalance.FinancialRevision==x.Ledger.FinancialRevision,"FinancialReadCutChanged");
  return new(position,position==0&&x.Coverage.Account.Complete,pending.Order(StringComparer.Ordinal).ToArray(),unknown,x.Writers.ActualOwnersJoined,opening,closing,fills,fees,ledger is null?null:x.Ledger.FinancialRevision);
 }
}
