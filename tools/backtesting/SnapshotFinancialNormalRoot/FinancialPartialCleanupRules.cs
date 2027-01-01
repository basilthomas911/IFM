using System.Globalization;
using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialPartialCleanupRules
{
 internal static void RequireUnboundNoBook(FinancialRawBrokerRead initial,FinancialRawBrokerRead current,long financialRows,long tradingClaims,int unsettledOrders,int unsettledAccounts)
 {
  if(initial.Ownership.ExclusiveOwnerActive||current.Ownership.ExclusiveOwnerActive||initial.Ownership.OwnerEpoch!=0||current.Ownership.OwnerEpoch!=0||initial.Ownership.CommitRevision!=0||current.Ownership.CommitRevision!=0||initial.Checkpoint is not null||current.Checkpoint is not null||initial.Ownership!=current.Ownership||initial.LedgerHash!=current.LedgerHash||initial.CommittedCheckpointHash!=current.CommittedCheckpointHash||current.LedgerStatus.PendingCommit||current.LedgerStatus.Generation!=1||current.LedgerStatus.Sequence!=0||current.LedgerStatus.ReceiptCount!=0||current.LedgerStatus.CommitRevision!=0||!current.Account.Complete||current.Account.Positions.Length!=0||current.Account.CashBalance!=initial.Account.CashBalance||current.Account.AvailableFunds!=current.Account.CashBalance||financialRows!=0||tradingClaims!=0||unsettledOrders!=0||unsettledAccounts!=0)
   throw new InvalidOperationException("PRETRADE.PARTIAL.UNBOUND_OPENING_HAS_FINANCIAL_STATE");
 }
 internal static void RequireDisabledOriginalBook(FinancialCaseOpeningGrant original,FinancialOwnedSubject subject,FinancialBookConfiguration book,decimal actualBrokerCash)
 {
  if(original.PortfolioId.ToString(CultureInfo.InvariantCulture)!=subject.PortfolioId||original.FundId.ToString(CultureInfo.InvariantCulture)!=subject.FundId||original.AccountAlias!=subject.AccountId||original.Amount!=actualBrokerCash||book.PortfolioId!=original.PortfolioId||book.BookId!=original.BookId||book.ExecutionAccountReference!=original.AccountAlias||book.Currency!="USD"||book.Environment!="Emulator"||book.Funds.Length!=1||book.Funds[0].FundId!=original.FundId)
   throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_OPENING_BOOK_IDENTITY_REQUIRED");
  foreach(var f in book.Funds){var r=f.Reference;if(f.CanSpend||f.Limits.Length!=0||f.Deployments.Length!=0||r.AuthorityEpoch!=0||r.PolicyId!=0||r.PolicyVersion!=0||r.EnvelopeId!=Guid.Empty||r.EnvelopeVersion!=0||r.PortfolioVersion!=0||r.AssignmentVersion!=0||r.FundMandateVersion!=0||r.DeploymentKey is not null||!string.IsNullOrEmpty(r.SourceWatermark)||!string.IsNullOrEmpty(r.ValuationWatermark)||!string.IsNullOrEmpty(r.FinancialSnapshotHash))throw new InvalidOperationException("PRETRADE.PARTIAL.DISABLED_ORIGINAL_BOOK_REQUIRED");}
 }
}
