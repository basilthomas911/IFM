using System.Globalization;
using TomasAI.IFM.Application.Backtesting.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.ResultViews;

// Prepared outside checkout. Inputs may only be supplied by the owning committed-read adapter.
public sealed record ResultFillFact(Guid ExecutionFillId, Guid ExecutionAttemptId, Guid ComponentId,
    Guid TradeLegId, string ExternalExecutionId, string ContractId, int SignedQuantity,
    decimal Price, decimal CommissionUsd, DateTimeOffset FilledAtUtc);
public sealed record ResultTradeFact(string PositionId, string TradeId, Guid OpeningExecutionAttemptId,
    string Policy, string ContractId, decimal CashMultiplier, Guid DecisionId, Guid OpeningWorkflowId,
    string DetectorPolicy, DateOnly EntryValueDate, ResultFillFact[] OpeningFills, ResultFillFact[] ClosingFills)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BacktestingResultExecutionContext? ExecutionContext { get; init; }
}
public sealed record ResultJournalFact(long JournalId, long FinancialRevision, DateOnly ValueDate,
    DateTimeOffset CommittedAtUtc, decimal GrossDeltaUsd, decimal FeeDeltaUsd, decimal CashDeltaUsd = 0, decimal ExternalFlowUsd = 0);
public sealed record ResultClosedCashflow(string TradeId, DateTimeOffset ClosedAtUtc, decimal GrossUsd, decimal FeesUsd)
{
    public decimal NetUsd => GrossUsd - FeesUsd;
}

public sealed record ResultDailyEquityFact(DateOnly ValueDate, decimal BeginningEquityUsd,
    decimal EndingEquityUsd, decimal NetExternalFlowsUsd, bool Complete, string EquityBasis,
    string SourceProofSha256);

public static class BacktestingResultMetrics
{
    const string ClosedBasis = "VerifiedAcceptedClosedRoundTrips.v1;wholeTradeAllocatedOnFinalCloseCmeValueDate;feesOnce";
    const string LedgerBasis = "CommittedLedgerValueDate.v1;originalReversalDeltas;fundingExcluded";
    const string DrawdownBasis = "WithinPeriodClosedEquityDrawdown.v1;simultaneousCloseCashflowsBucketed;notMarkedOrTickDrawdown";
    const string EntryCohortBasis = "AcceptedOpeningPositionEntryCohort.v1;distinctPositionsWithFirstAcceptedOpeningFillAtOrBeforeCutoff;firstFillCmeValueDateInPeriod";
    const string RemainingQuantityBasis = EntryCohortBasis + ";absoluteRemainingContractsAtCutoff;openingAndClosingFillsThroughCutoffOnly;notCloseDateCohort";
    static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    static BacktestingResultMetric Metric(decimal value, string unit, string basis) => new(Number(value), unit, basis, null);
    static BacktestingResultMetric Missing(string unit, string basis, string reason) => new(null, unit, basis, reason);

    public static ResultClosedCashflow? ClosedAt(ResultTradeFact trade, DateTimeOffset cutoff)
    {
        Validate(trade);
        var opening = trade.OpeningFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray();
        var closing = trade.ClosingFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray();
        if (opening.Length != trade.OpeningFills.Length || closing.Length == 0
            || opening.Sum(fill => fill.SignedQuantity) + closing.Sum(fill => fill.SignedQuantity) != 0) return null;
        var fills = opening.Concat(closing).ToArray();
        return new(trade.TradeId, closing.Max(fill => fill.FilledAtUtc),
            -fills.Sum(fill => fill.SignedQuantity * fill.Price * trade.CashMultiplier), fills.Sum(fill => fill.CommissionUsd));
    }

    public static void Validate(ResultTradeFact trade)
    {
        if (string.IsNullOrWhiteSpace(trade.PositionId) || string.IsNullOrWhiteSpace(trade.TradeId)
            || trade.OpeningExecutionAttemptId == Guid.Empty || trade.DecisionId == Guid.Empty
            || trade.OpeningWorkflowId == Guid.Empty || trade.CashMultiplier <= 0 || trade.OpeningFills.Length == 0)
            throw new InvalidDataException("BACKTEST.RESULTS.COMMITTED_TRADE_PROVENANCE_MISSING");
        var fills = trade.OpeningFills.Concat(trade.ClosingFills).ToArray();
        if (fills.Any(fill => fill.ExecutionFillId == Guid.Empty || fill.ExecutionAttemptId == Guid.Empty
            || fill.ComponentId == Guid.Empty || fill.TradeLegId == Guid.Empty
            || string.IsNullOrWhiteSpace(fill.ExternalExecutionId) || fill.ContractId != trade.ContractId
            || fill.SignedQuantity == 0 || fill.Price <= 0 || fill.CommissionUsd < 0
            || fill.FilledAtUtc.Offset != TimeSpan.Zero || fill.FilledAtUtc == default)
            || fills.Select(fill => fill.ExecutionFillId).Distinct().Count() != fills.Length
            || fills.Select(fill => fill.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count() != fills.Length
            || trade.OpeningFills.Any(fill => fill.ExecutionAttemptId != trade.OpeningExecutionAttemptId)
            || trade.OpeningFills.Select(fill => Math.Sign(fill.SignedQuantity)).Distinct().Count() != 1
            || trade.ClosingFills.Any(fill => Math.Sign(fill.SignedQuantity) == Math.Sign(trade.OpeningFills[0].SignedQuantity)
                || fill.FilledAtUtc < trade.OpeningFills.Max(value => value.FilledAtUtc))
            || Math.Abs(trade.ClosingFills.Sum(fill => fill.SignedQuantity)) > Math.Abs(trade.OpeningFills.Sum(fill => fill.SignedQuantity)))
            throw new InvalidDataException("BACKTEST.RESULTS.ACCEPTED_FILL_PROVENANCE_INVALID");
    }

    public static IReadOnlyDictionary<string, BacktestingResultMetric> Calculate(
        IReadOnlyList<ResultTradeFact> trades, IReadOnlyList<ResultJournalFact> journals,
        DateTimeOffset cutoff, DateOnly? firstDate, DateOnly? lastDate, bool completeLedgerHistory,
        Func<DateTimeOffset, DateOnly> operationalDate, IReadOnlyList<DateOnly>? expectedEligibleDates = null,
        IReadOnlyList<ResultDailyEquityFact>? dailyEquity = null)
    {
        if (cutoff.Offset != TimeSpan.Zero || firstDate > lastDate) throw new ArgumentException("Explicit valid UTC period required.");
        bool InPeriod(DateOnly date) => (firstDate is null || date >= firstDate) && (lastDate is null || date <= lastDate);
        foreach (var trade in trades) Validate(trade);
        var allFills = trades.SelectMany(trade => trade.OpeningFills.Concat(trade.ClosingFills)).ToArray();
        if (trades.Select(trade => trade.PositionId).Distinct(StringComparer.Ordinal).Count() != trades.Count
            || trades.Select(trade => trade.TradeId).Distinct(StringComparer.Ordinal).Count() != trades.Count
            || allFills.Select(fill => fill.ExecutionFillId).Distinct().Count() != allFills.Length
            || allFills.Select(fill => fill.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count() != allFills.Length)
            throw new InvalidDataException("BACKTEST.RESULTS.DUPLICATE_TRADE_OR_FILL");
        var closed = trades.Select(trade => ClosedAt(trade, cutoff)).OfType<ResultClosedCashflow>()
            .Where(trade => InPeriod(operationalDate(trade.ClosedAtUtc))).ToArray();
        var entryCohort = trades.Select(trade => (Trade: trade, Opening: trade.OpeningFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray()))
            .Where(value => value.Opening.Length != 0 && InPeriod(operationalDate(value.Opening.Min(fill => fill.FilledAtUtc)))).ToArray();
        var remainingQuantity = entryCohort.Sum(value => Math.Abs(value.Opening.Sum(fill => (decimal)fill.SignedQuantity)
            + value.Trade.ClosingFills.Where(fill => fill.FilledAtUtc <= cutoff).Sum(fill => (decimal)fill.SignedQuantity)));
        var ledger = journals.Where(journal => journal.CommittedAtUtc <= cutoff && InPeriod(journal.ValueDate)).ToArray();
        if (journals.Select(journal => journal.JournalId).Distinct().Count() != journals.Count
            || journals.Any(journal => journal.JournalId <= 0 || journal.FinancialRevision <= 0 || journal.ValueDate == default))
            throw new InvalidDataException("BACKTEST.RESULTS.JOURNAL_PROVENANCE_INVALID");
        var wins = closed.Count(trade => trade.NetUsd > 0);
        var losses = closed.Count(trade => trade.NetUsd < 0);
        decimal equity = 0, peak = 0, drawdown = 0;
        foreach (var bucket in closed.GroupBy(trade => trade.ClosedAtUtc).OrderBy(group => group.Key))
        {
            equity += bucket.Sum(trade => trade.NetUsd); peak = Math.Max(peak, equity); drawdown = Math.Max(drawdown, peak - equity);
        }
        var result = new Dictionary<string, BacktestingResultMetric>(StringComparer.Ordinal)
        {
            ["openedPositions"] = Metric(entryCohort.Length, "count", EntryCohortBasis),
            ["openQuantity"] = Metric(remainingQuantity, "contracts", RemainingQuantityBasis),
            ["closedTrades"] = Metric(closed.Length, "count", ClosedBasis),
            ["wins"] = Metric(wins, "count", ClosedBasis), ["losses"] = Metric(losses, "count", ClosedBasis),
            ["breakevens"] = Metric(closed.Length - wins - losses, "count", ClosedBasis),
            ["winRate"] = closed.Length == 0 ? Missing("fraction", ClosedBasis, "NoClosedTrades") : Metric((decimal)wins / closed.Length, "fraction", ClosedBasis),
            ["lossRate"] = closed.Length == 0 ? Missing("fraction", ClosedBasis, "NoClosedTrades") : Metric((decimal)losses / closed.Length, "fraction", ClosedBasis),
            ["closedRoundTripGrossUsd"] = Metric(closed.Sum(trade => trade.GrossUsd), "USD", ClosedBasis),
            ["closedRoundTripFeesUsd"] = Metric(closed.Sum(trade => trade.FeesUsd), "USD", ClosedBasis),
            ["closedRoundTripNetUsd"] = Metric(closed.Sum(trade => trade.NetUsd), "USD", ClosedBasis),
            ["maximumClosedEquityDrawdownUsd"] = Metric(drawdown, "USD", DrawdownBasis),
            ["dailyMtmSharpe"] = Missing("ratio", "DailyCashFlowAdjustedMtmReturns.SampleStd.Sqrt252.v1", "CompleteEligibleDailyEquityHistoryUnavailable")
        };
        var gross = ledger.Sum(journal => journal.GrossDeltaUsd); var fees = ledger.Sum(journal => journal.FeeDeltaUsd);
        foreach (var (key, amount) in new[] { ("grossPnlUsd", gross), ("feesUsd", fees), ("netPnlUsd", gross - fees) })
            result[key] = completeLedgerHistory ? Metric(amount, "USD", LedgerBasis) : Missing("USD", LedgerBasis, "IncompletePinnedLedgerHistory");
        result["dailyMtmSharpe"] = DailySharpe(expectedEligibleDates, dailyEquity, firstDate, lastDate);
        return result;
    }

    public static BacktestingResultMetric DailySharpe(IReadOnlyList<DateOnly>? expectedEligibleDates,
        IReadOnlyList<ResultDailyEquityFact>? dailyEquity, DateOnly? firstDate, DateOnly? lastDate)
    {
        const string basis = "DailyEodEquityReturns.NoExternalFlows.RiskFree0.SampleStd.Sqrt252.v1;flatCashOrQualifiedMarks;includesZeroTradeDays";
        if (expectedEligibleDates is null || dailyEquity is null)
            return Missing("ratio", basis, "CompleteEligibleDailyEquityHistoryUnavailable");
        var expected = expectedEligibleDates.Where(date => (firstDate is null || date >= firstDate)
            && (lastDate is null || date <= lastDate)).Order().ToArray();
        var facts = dailyEquity.Where(day => (firstDate is null || day.ValueDate >= firstDate)
            && (lastDate is null || day.ValueDate <= lastDate)).OrderBy(day => day.ValueDate).ToArray();
        if (expected.Distinct().Count() != expected.Length || facts.Select(day => day.ValueDate).Distinct().Count() != facts.Length
            || !facts.Select(day => day.ValueDate).SequenceEqual(expected) || facts.Any(day => !day.Complete
                || day.BeginningEquityUsd <= 0 || day.EndingEquityUsd < 0
                || day.EquityBasis is not ("VerifiedFlatEodCash.v1" or "QualifiedEodMarkedEquity.v1")
                || day.SourceProofSha256.Length != 64 || !day.SourceProofSha256.All(Uri.IsHexDigit)))
            return Missing("ratio", basis, "IncompleteOrUnqualifiedEligibleDailyEquity");
        if (facts.Any(day => day.NetExternalFlowsUsd != 0))
            return Missing("ratio", basis, "ExternalFlowTimingReturnMethodNotQualified");
        if (facts.Skip(1).Where((day,index) => day.BeginningEquityUsd != facts[index].EndingEquityUsd).Any())
            return Missing("ratio", basis, "DailyEquityContinuityMismatch");
        if (facts.Length < 2) return Missing("ratio", basis, "InsufficientCompleteDailyObservations");
        var returns = facts.Select(day => (double)((day.EndingEquityUsd - day.BeginningEquityUsd) / day.BeginningEquityUsd)).ToArray();
        var mean = returns.Average();
        var variance = returns.Sum(value => (value - mean) * (value - mean)) / (returns.Length - 1);
        if (!double.IsFinite(variance) || variance <= 0) return Missing("ratio", basis, "ZeroOrInvalidDailyReturnVariance");
        var sharpe = mean / Math.Sqrt(variance) * Math.Sqrt(252);
        return double.IsFinite(sharpe) ? new(sharpe.ToString("R", CultureInfo.InvariantCulture), "ratio", basis, null)
            : Missing("ratio", basis, "InvalidDailyReturnStatistic");
    }
}

