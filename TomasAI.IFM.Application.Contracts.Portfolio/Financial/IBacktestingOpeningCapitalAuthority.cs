namespace TomasAI.IFM.Domain.Portfolio.Shared.Financial;

/// <summary>Trusted run-host authority for one explicitly configured simulated
/// opening balance. This grants no spending, migration or fund qualification
/// exemption. Normal transaction, source, revision and journal fences still apply.</summary>
public interface IBacktestingOpeningCapitalAuthority
{
    bool Allows(IFinancialRequest request, FinancialBookConfiguration book, LedgerPostingRequest posting);
    Guid OpeningOperationId => Guid.Empty;
    /// <summary>Checks an exact committed opening receipt before normal
    /// reconciliation/source fences qualify this fresh simulated book.</summary>
    bool AllowsQualification(ConfigureLedgerCommand request, FinancialBookConfiguration book,
        LedgerPostingCompletedEvent opening) => false;
}
