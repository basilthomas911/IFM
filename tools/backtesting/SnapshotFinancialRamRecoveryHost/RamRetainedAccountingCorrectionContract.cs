using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;

namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>One explicitly reviewed historical mixed-policy repair. All operation IDs are
/// prepared once, pinned and reused; it is not an automatic accounting-model migration.</summary>
public sealed record RamRetainedAccountingCorrectionContract(string Contract,Guid OriginalRunId,int PortfolioId,int BookId,int FundId,
    Guid GrantId,Guid OpeningOperationId,Guid ClosingOperationId,long OriginalPrincipalJournalId,string OriginalPrincipalJournalHash,
    decimal OriginalPrincipalAmount,RamRetainedPrincipalAccountingProof OriginalOpening,WorkerPinnedFile OriginalJournalReadback,
    Guid ReversalOperationId,Guid ReversalRuleId)
{
    public const string Version="RetainedAccounting.PrincipalOpeningCorrection.v1";
    public string CommandDirectory{get;init;}=string.Empty;
    public void Require(RamRetainedFinancialRecoveryBinding binding)
    {
        if(Contract!=Version||OriginalRunId!=binding.OriginalRunId||PortfolioId!=binding.PortfolioId||BookId!=binding.BookId||
            FundId!=binding.FundId||GrantId!=binding.GrantId||OpeningOperationId!=binding.OpeningOperationId||ClosingOperationId==Guid.Empty||
            OriginalPrincipalJournalId<=0||OriginalPrincipalJournalHash.Length!=64||OriginalPrincipalAmount<=0||
            ReversalOperationId==Guid.Empty||ReversalRuleId==Guid.Empty||!Path.IsPathFullyQualified(CommandDirectory)||
            new[]{OpeningOperationId,ClosingOperationId,ReversalOperationId}.Distinct().Count()!=3)
            throw new InvalidDataException("RECOVERY.EXACT_REVIEWED_ACCOUNTING_CORRECTION_REQUIRED");
    }
}

public sealed record RamRetainedAccountingCorrectionReceipt(Guid OriginalRunId,Guid ReversalOperationId,long OriginalPrincipalJournalId,
    string OriginalPrincipalJournalHash,long ReversalJournalId,long FinancialRevision,decimal CashAfterReversal,decimal AssetAfterReversal,
    LedgerPostingBatchCompletedEvent ActualReversalReceipt);
