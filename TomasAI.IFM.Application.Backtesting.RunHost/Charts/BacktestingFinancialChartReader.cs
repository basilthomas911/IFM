using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

public sealed record BacktestingFinancialChartObservation(DateTimeOffset AsOfUtc, long Revision,
    decimal? CashUsd, decimal? GrossPnlUsd, decimal? NetPnlUsd, decimal? FeesUsd,
    decimal? HeldReserve, decimal? WorkingReserve, decimal? PositionReserve, int? OpenPositions,
    string? NoCoverage, DateTimeOffset ReadStartedUtc, DateTimeOffset LedgerObservedUtc,
    DateTimeOffset? BrokerObservedUtc, long? BrokerSourceSequence, BacktestingChartPoint[] History,
    bool JournalHistoryComplete, IReadOnlyDictionary<string, string> Coverage, string HistoryProgressIdentity,
    FrameworkAccountPosition[] BrokerPositions, CapacityUsed[] CapacityScopes, decimal? MaximumDrawdownUsd,
    DateTimeOffset? MarketHistoryThroughUtc = null, BacktestingChartReadContext? CurrentSession = null);

/// <summary>Read-only presentation of actual ledger entries and current owner
/// projections. No reconciliation grant, account refresh, actor call or write.</summary>
public sealed class BacktestingFinancialChartReader(IFinancialQueryStore financial, IPortfolioDbReadContext portfolio,
    FinancialReadScope scope, DateOnly from, int bookId, int cashAccountId, int realizedPnlAccountId,
    int commissionAccountId, Func<FrameworkAccountSnapshot> brokerSnapshot, Func<DateTimeOffset>? actualLogicalClock = null)
{
    // Each captured session independently scans the committed prefix. This keeps
    // cumulative cash correct without consuming another session's unseen page.
    sealed class HistoryCursor
    {
        internal long Revision, Journal;
        internal long? Snapshot;
        internal DateTimeOffset Cutoff;
        internal decimal Cash, Gross, Fees;
    }
    readonly Dictionary<DateOnly, HistoryCursor> histories = [];
    public void ResetHistory() => histories.Clear();
    public async Task<BacktestingFinancialChartObservation> ReadAsync(DateTimeOffset capturedLogical, CancellationToken token)
    {
        if (capturedLogical.Offset != TimeSpan.Zero || scope.PortfolioId <= 0 || scope.FundId is not > 0 || from == default)
            throw new ArgumentException("Explicit USD run scope and UTC observation required.");
        var readStarted = actualLogicalClock?.Invoke() ?? capturedLogical;
        var through = TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(capturedLogical);
        // A single nonlocking read-only MVCC snapshot pins every ledger value
        // to the same authority revision; it cannot authorize or mutate business.
        var snapshot = await financial.ReadObserverSnapshotAsync(scope, new GetFundPerformanceMetricsRequest(from, through), token).ConfigureAwait(false);
        var balances = new FinancialRead<FinancialBalanceSnapshot>(snapshot.Status, snapshot.Value?.Balances, snapshot.FinancialRevision, snapshot.ObservedAtUtc);
        var metrics = new FinancialRead<FundPerformanceMetrics>(snapshot.Status, snapshot.Value?.Metrics, snapshot.FinancialRevision, snapshot.ObservedAtUtc);
        var capacity = new FinancialRead<FinancialCapacityUsage>(snapshot.Status, snapshot.Value?.Capacity, snapshot.FinancialRevision, snapshot.ObservedAtUtc);
        var broker = brokerSnapshot();
        var observed = new[] { balances.ObservedAtUtc, metrics.ObservedAtUtc, capacity.ObservedAtUtc }.Max();
        var ledgerAt = new DateTimeOffset(DateTime.SpecifyKind(observed, DateTimeKind.Utc));
        var asOf = ledgerAt > capturedLogical ? ledgerAt : capturedLogical;
        var brokerAt = new DateTimeOffset(DateTime.SpecifyKind(broker.AsOfUtc, DateTimeKind.Utc));
        if (brokerAt > asOf) asOf = brokerAt;
        var valid = balances.Status == FinancialReadStatus.Found && balances.Value is not null
            && metrics.Status == FinancialReadStatus.Found && metrics.Value is { Currency: "USD" }
            && capacity.Status == FinancialReadStatus.Found && capacity.Value is not null
            && balances.FinancialRevision == metrics.FinancialRevision && balances.FinancialRevision == capacity.FinancialRevision
            && balances.Value.BookId == bookId;
        var cashRows = balances.Value?.Accounts.Where(value => value.AccountId == cashAccountId
            && value.FundId == scope.FundId && value.Currency == "USD").ToArray() ?? [];
        valid &= cashRows.Length == 1;
        var margin = capacity.Value?.Scopes.Where(value => value.ScopeKind == CapacityScopeKind.Fund
            && value.ScopeKey == FinancialScopeKeys.Fund(scope.FundId.Value)
            && value.Measure == CapacityMeasure.Margin && value.Unit == CapacityUnit.Usd).ToArray() ?? [];
        valid &= margin.Length <= 1;

        var history = await HistoryAsync(capturedLogical, token).ConfigureAwait(false);
        var coverage = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["journalHistory"] = history.Complete ? "All original journal-entry cash/realized/expense deltas through the captured logical cutoff and pinned revision."
                : "Bounded journal-history page capacity reached; history is incomplete.",
            ["currentSnapshot"] = "One nonlocking repeatable-read read-only ledger snapshot; actual observation provenance retained. Broker observation is separate; this is not a cross-store reconciliation.",
            ["reserveHistory"] = "NoCoverage: current capacity projection does not retain the complete reservation transition history.",
            ["drawdownHistory"] = "NoCoverage: current ledger metrics provide drawdown amount, not a complete intratrade equity/drawdown curve.",
            ["brokerHistory"] = "NoCoverage: this adapter exposes the current actual broker snapshot, not reconstructed historical exposure."
        };
        return new(asOf, balances.FinancialRevision, valid ? cashRows[0].Balance : null,
            valid ? metrics.Value!.PnlAmount : null, valid ? metrics.Value!.PnlAmount - metrics.Value.TradeCommission : null,
            valid ? metrics.Value!.TradeCommission : null, valid ? margin.Sum(value => value.Held) : null,
            valid ? margin.Sum(value => value.Working) : null, valid ? margin.Sum(value => value.Position) : null,
            broker.Complete ? broker.Positions.Count(value => value.SignedQuantity != 0) : null,
            valid ? null : "Owning financial snapshots are missing, foreign or observed different revisions; previous values must not be presented as current.",
            readStarted, ledgerAt, broker.Complete ? brokerAt : null, broker.Complete ? broker.SourceSequence : null,
            history.Points, history.Complete, coverage, history.Progress,
            broker.Complete ? broker.Positions.ToArray() : [], valid ? capacity.Value!.Scopes.ToArray() : [],
            valid ? metrics.Value!.MaximumDrawdownAmount : null, capturedLogical);
    }

    async Task<(BacktestingChartPoint[] Points, bool Complete, string Progress)> HistoryAsync(DateTimeOffset cutoff, CancellationToken token)
    {
        var date = TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(cutoff);
        if (!histories.TryGetValue(date, out var state)) histories.Add(date, state = new());
        if (cutoff < state.Cutoff)
            throw new InvalidDataException("BACKTEST.FINANCIAL_CHART.CUTOFF_REGRESSION");
        List<BacktestingChartPoint> points = [];
        long revision = state.Revision, journal = state.Journal; long? snapshot = state.Snapshot;
        decimal cash = state.Cash, gross = state.Gross, fees = state.Fees;
        const int size = 512;
        // One bounded page per observer cycle. The publisher drains additional
        // pages independently at final archive; it never delays replay work.
        {
            var request = new FinancialChartHistoryRequest(scope.PortfolioId, bookId, scope.FundId!.Value,
                cashAccountId, realizedPnlAccountId, commissionAccountId, cutoff.UtcDateTime, revision, journal, snapshot, size);
            ValidateHistoryRequest(request);
            var rows = await portfolio.ReadFinancialChartHistoryAsync(request, token).ConfigureAwait(false);
            if (rows.Count > size) throw new InvalidDataException("BACKTEST.FINANCIAL_CHART.PAGE_BOUND");
            foreach (var row in rows)
            {
                snapshot ??= row.SnapshotRevision;
                if (row.SnapshotRevision != snapshot || row.FinancialRevision > snapshot || row.CommittedAtUtc.Kind != DateTimeKind.Utc
                    || row.CommittedAtUtc > cutoff.UtcDateTime || row.Transaction.BookId != bookId
                    || row.Transaction.FundId != scope.FundId || row.Transaction.Currency != "USD"
                    || row.FinancialRevision < revision || row.FinancialRevision == revision && row.JournalId <= journal)
                    throw new InvalidDataException("BACKTEST.FINANCIAL_CHART.SOURCE_OR_CURSOR_MISMATCH");
                revision = row.FinancialRevision; journal = row.JournalId;
                cash += row.CashDeltaUsd; gross += row.RealizedPnlDeltaUsd; fees += row.CommissionDeltaUsd;
                var at = new DateTimeOffset(row.CommittedAtUtc);
                // Earlier journals establish this session's opening cumulative
                // balance; their points belong to their own dated reader cursor.
                if (TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(at) != date) continue;
                void Point(string chart, string series, string color, decimal value) => points.Add(new(
                    $"financial/{bookId}/{row.JournalId}/{series}", chart, series, color, at, (double)value,
                    $"Committed journal {row.JournalId}; financial revision {row.FinancialRevision}"));
                Point("cash", "Ledger cash", "#61afef", cash);
                Point("pnl", "Gross P&L", "#98c379", gross);
                Point("pnl", "Commissions", "#e5c07b", fees);
                Point("pnl", "Net P&L", "#56b6c2", gross - fees);
            }
            state.Revision = revision; state.Journal = journal;
            state.Cutoff = cutoff;
            state.Snapshot = rows.Count < size ? null : snapshot;
            state.Cash = cash; state.Gross = gross; state.Fees = fees;
            return (points.ToArray(), rows.Count < size, $"{date:yyyyMMdd}/{revision}/{journal}");
        }
    }
    static void ValidateHistoryRequest(FinancialChartHistoryRequest request)
    {
        if (request.PortfolioId <= 0 || request.BookId <= 0 || request.FundId <= 0
            || request.CashAccountId <= 0 || request.RealizedPnlAccountId <= 0 || request.CommissionAccountId <= 0
            || new[] { request.CashAccountId, request.RealizedPnlAccountId, request.CommissionAccountId }.Distinct().Count() != 3
            || request.CutoffUtc.Kind != DateTimeKind.Utc || request.CutoffUtc == default || request.AfterRevision < 0
            || request.AfterJournalId < 0 || request.SnapshotRevision is < 0 || request.PageSize is < 1 or > 2048)
            throw new ArgumentException("Explicit scoped, bounded UTC journal-history read required.", nameof(request));
    }
}
