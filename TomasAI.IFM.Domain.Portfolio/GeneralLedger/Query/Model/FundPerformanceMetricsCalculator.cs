using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Model;

/// <summary>Calculates posting-based performance after applying committed journal reversals to their original dates.</summary>
public static class FundPerformanceMetricsCalculator
{
    public const string Basis = "NetLedgerPostings/v2: postings net of linked reversals at the read revision; corrections restate original accounting dates; "
        + "realized postings / period opening balances and deposits; "
        + "sample Sharpe annualized by sqrt(252) per posting (not daily returns); "
        + "drawdown includes deposits, withdrawals, commissions and realized P&L; no cash-flow adjustment.";

    public static FundPerformanceMetrics Calculate(IReadOnlyList<FinancialTransactionRow> rows, GetFundPerformanceMetricsRequest request,
        IReadOnlyDictionary<long, decimal>? journalDebitTotals = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(request);
        if (request.From == default || request.Through < request.From)
            throw new ArgumentException("An inclusive accounting date range is required.", nameof(request));
        var ordered = NetOfReversals(rows, journalDebitTotals).Where(r => r.Transaction.AccountingDate >= request.From && r.Transaction.AccountingDate <= request.Through)
            .OrderBy(r => r.FinancialRevision).ThenBy(r => r.Ordinal).ToArray();
        var report = new FundPerformanceMetrics { From = request.From, Through = request.Through, CalculationBasis = Basis };
        if (ordered.Length == 0) return report;
        var realized = ordered.Where(r => r.Transaction.TransactionKind == LedgerTransactionKind.RealizedPnl).Select(r => r.Transaction.Amount).ToArray();
        var wins = realized.Where(v => v > 0).ToArray(); var losses = realized.Where(v => v < 0).ToArray();
        var pnl = realized.Sum(); var count = realized.Length;
        var commission = ordered.Where(r => r.Transaction.TransactionKind == LedgerTransactionKind.Commission).Sum(r => Math.Abs(r.Transaction.Amount));
        var capital = ordered.Where(r => r.Transaction.TransactionKind is LedgerTransactionKind.OpeningBalance or LedgerTransactionKind.DepositConfirmed).Sum(r => Math.Abs(r.Transaction.Amount));
        var averageProfit = wins.Length == 0 ? 0 : wins.Average(); var averageLoss = losses.Length == 0 ? 0 : Math.Abs(losses.Average());
        var returns = capital == 0 ? [] : realized.Select(v => v / capital).ToArray(); var mean = returns.Length == 0 ? 0 : returns.Average();
        var variance = returns.Length < 2 ? 0 : returns.Sum(v => (v - mean) * (v - mean)) / (returns.Length - 1);
        decimal balance = 0, peak = 0, drawdown = 0;
        foreach (var row in ordered)
        {
            balance += row.Transaction.TransactionKind switch {
                LedgerTransactionKind.WithdrawalSettled or LedgerTransactionKind.Commission or LedgerTransactionKind.ModeledExecutionCost => -Math.Abs(row.Transaction.Amount),
                LedgerTransactionKind.RealizedPnl => row.Transaction.Amount,
                LedgerTransactionKind.OpeningBalance or LedgerTransactionKind.DepositConfirmed => Math.Abs(row.Transaction.Amount), _ => 0m };
            peak = Math.Max(peak, balance); drawdown = Math.Max(drawdown, peak - balance);
        }
        return report with { HasHistory = true, WinRate = count == 0 ? 0 : (decimal)wins.Length / count,
            AverageProfit = averageProfit, LossRate = count == 0 ? 0 : (decimal)losses.Length / count, AverageLoss = averageLoss,
            WinLossRatio = averageLoss == 0 ? 0 : averageProfit / averageLoss,
            ActualSharpeRatio = variance <= 0 ? 0 : mean / TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.FromDouble(
                Math.Sqrt(TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.ToDouble(variance)))
                * TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.FromDouble(Math.Sqrt(252d)),
            PnlAmount = pnl, PnlPercent = capital == 0 ? 0 : pnl / capital, TradeCommission = commission,
            MaximumDrawdownPercent = peak <= 0 ? null : drawdown / peak, MaximumDrawdownAmount = drawdown };
    }

    static IReadOnlyList<FinancialTransactionRow> NetOfReversals(IReadOnlyList<FinancialTransactionRow> rows,
        IReadOnlyDictionary<long, decimal>? journalDebitTotals)
    {
        if (!rows.Any(row => row.Transaction.TransactionKind == LedgerTransactionKind.Reversal)) return rows;
        if (journalDebitTotals is null) throw new InvalidDataException("Journal debit totals are required to resolve performance reversals.");
        var journals = rows.Where(row => row.JournalId is not null).ToDictionary(row => row.JournalId!.Value);
        var remaining = journals.ToDictionary(pair => pair.Key, pair =>
            journalDebitTotals.TryGetValue(pair.Key, out var total) && total > 0 ? total
                : throw new InvalidDataException("A performance journal has no positive debit total."));
        // Children were committed after their parents. Resolve reversal-of-reversal chains
        // first, so only each reversal's remaining financial effect reduces its parent.
        foreach (var row in rows.OrderByDescending(row => row.FinancialRevision).ThenByDescending(row => row.Ordinal))
        {
            if (row.Transaction.TransactionKind != LedgerTransactionKind.Reversal) continue;
            if (row.JournalId is not { } id || row.Transaction.RelatedJournalId is not { } parentId ||
                !journals.TryGetValue(parentId, out var parent) ||
                parent.Transaction.BookId != row.Transaction.BookId || parent.Transaction.FundId != row.Transaction.FundId ||
                parent.FinancialRevision > row.FinancialRevision ||
                parent.FinancialRevision == row.FinancialRevision && parent.Ordinal >= row.Ordinal)
                throw new InvalidDataException("Performance reversal has no qualified earlier journal in the same Fund/book.");
            remaining[parentId] -= remaining[id];
            if (remaining[parentId] < 0) throw new InvalidDataException("Performance reversals exceed their original journal.");
        }
        var effective = new List<FinancialTransactionRow>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Transaction.TransactionKind == LedgerTransactionKind.Reversal) continue;
            if (row.JournalId is not { } id) { effective.Add(row); continue; }
            if (remaining[id] == 0) continue; // Voided postings contribute neither a trade nor a cash movement.
            var amount = row.Transaction.Amount * remaining[id] / journalDebitTotals[id];
            if (decimal.Round(amount, 2) != amount) throw new InvalidDataException("Net performance posting is not an exact currency amount.");
            effective.Add(row with { Transaction = row.Transaction with { Amount = amount } });
        }
        return effective;
    }

}
