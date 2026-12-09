namespace TomasAI.IFM.Domain.Portfolio.Shared.Financial;

/// <summary>Uninterpreted committed journal facts for a bounded read-only chart.
/// Deltas come from the actual ledger entries, including reversals.</summary>
public sealed record FinancialChartJournalRow(long JournalId, long FinancialRevision, long SnapshotRevision,
    DateTime CommittedAtUtc, Guid OperationId, LedgerPostingRequest Transaction,
    decimal CashDeltaUsd, decimal RealizedPnlDeltaUsd, decimal CommissionDeltaUsd);

public sealed record FinancialChartHistoryRequest(int PortfolioId, int BookId, int FundId,
    int CashAccountId, int RealizedPnlAccountId, int CommissionAccountId, DateTime CutoffUtc,
    long AfterRevision = 0, long AfterJournalId = 0, long? SnapshotRevision = null, int PageSize = 512);
