using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record ReplayCapitalJournalAuditResult(bool Verified, string[] Differences, int JournalCount,
    int CapitalJournalCount, decimal CapitalCashUsd, decimal TotalCashDeltaUsd, string JournalEvidenceSha256,
    long SnapshotRevision);

/// <summary>Independent actual-journal proof of run funding. A balanced ending
/// cash amount cannot hide a second deposit offset by another cash movement.</summary>
public static class ReplayCapitalJournalAudit
{
    public static async Task<ReplayCapitalJournalAuditResult> ReadAsync(IPortfolioDbReadContext database,
        ReplayPortfolioFinancialInput input, DateTime cutoffUtc, decimal expectedCashUsd,
        bool requireVariationCashSemantics, CancellationToken token)
    {
        var baseline = input.Baseline;
        int Account(string category) => baseline.Ledger.Accounts.Single(row => row.Category == category).AccountId;
        var request = new FinancialChartHistoryRequest(baseline.Portfolio.PortfolioId, baseline.Ledger.BookId,
            baseline.Fund.FundId, Account("Cash"), Account("RealizedPnl"), Account("Expense"), cutoffUtc);
        var rows = new List<FinancialChartJournalRow>();
        long? snapshot = null; long revision = 0, journal = 0;
        for (var page = 0; page < 64; page++)
        {
            var next = await database.ReadFinancialChartHistoryAsync(request with
            { AfterRevision = revision, AfterJournalId = journal, SnapshotRevision = snapshot }, token).ConfigureAwait(false);
            if (next.Count > request.PageSize) throw new InvalidDataException("BACKTEST.CAPITAL_AUDIT.PAGE_BOUND");
            foreach (var row in next)
            {
                snapshot ??= row.SnapshotRevision;
                if (row.SnapshotRevision != snapshot || row.FinancialRevision > snapshot
                    || row.FinancialRevision < revision || row.FinancialRevision == revision && row.JournalId <= journal
                    || row.CommittedAtUtc.Kind != DateTimeKind.Utc || row.CommittedAtUtc > cutoffUtc
                    || row.Transaction.BookId != request.BookId || row.Transaction.FundId != request.FundId || row.Transaction.Currency != "USD")
                    throw new InvalidDataException("BACKTEST.CAPITAL_AUDIT.SOURCE_OR_CURSOR_MISMATCH");
                revision = row.FinancialRevision; journal = row.JournalId; rows.Add(row);
            }
            if (next.Count < request.PageSize) return Verify(rows, input, expectedCashUsd, requireVariationCashSemantics);
        }
        throw new InvalidDataException("BACKTEST.CAPITAL_AUDIT.HISTORY_BOUND");
    }

    public static ReplayCapitalJournalAuditResult Verify(IReadOnlyList<FinancialChartJournalRow> rows,
        ReplayPortfolioFinancialInput input, decimal expectedCashUsd, bool requireVariationCashSemantics)
    {
        var errors = new List<string>();
        var capital = rows.Where(row => row.Transaction.TransactionKind is LedgerTransactionKind.OpeningBalance or LedgerTransactionKind.DepositConfirmed).ToArray();
        if (capital.Length != 1) errors.Add("Actual journal history does not contain exactly one run opening-capital credit.");
        foreach (var row in capital)
            if (row.OperationId != input.OpeningOperationId || row.Transaction.TransactionKind != LedgerTransactionKind.OpeningBalance
                || row.Transaction.Amount != input.InitialCapitalUsd || row.CashDeltaUsd != input.InitialCapitalUsd
                || row.Transaction.Source.System != ReplayOpeningCapitalAuthority.SourceSystem
                || row.Transaction.Source.SourceEventId != input.OpeningSourceEventId
                || row.Transaction.Source.SourceContentHash != input.FrozenInputSha256)
                errors.Add("A capital journal differs from the exact authorized run grant.");
        if (rows.Count == 0 || rows.Sum(row => row.CashDeltaUsd) != expectedCashUsd)
            errors.Add("Actual journal cash deltas do not equal the authoritative ending cash.");
        foreach (var row in rows.Except(capital))
        {
            if (row.Transaction.TransactionKind is LedgerTransactionKind.FundTransfer or LedgerTransactionKind.Adjustment
                or LedgerTransactionKind.WithdrawalSettled or LedgerTransactionKind.Reversal && row.CashDeltaUsd != 0)
                errors.Add("Unexpected non-execution cash movement exists in the isolated run history.");
            if (!requireVariationCashSemantics) continue;
            var expected = row.Transaction.TransactionKind switch
            {
                LedgerTransactionKind.Commission or LedgerTransactionKind.ModeledExecutionCost => -Math.Abs(row.Transaction.Amount),
                LedgerTransactionKind.RealizedPnl => row.Transaction.Amount,
                _ => 0m
            };
            if (row.CashDeltaUsd != expected)
                errors.Add("An intraday futures journal moved principal or disagrees with its actual fee/realized cash amount.");
        }
        return new(errors.Count == 0, errors.Distinct().ToArray(), rows.Count, capital.Length,
            capital.Sum(row => row.CashDeltaUsd), rows.Sum(row => row.CashDeltaUsd),
            Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows))),
            rows.Count == 0 ? 0 : rows.Max(row => row.SnapshotRevision));
    }
}
