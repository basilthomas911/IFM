using System.Globalization;
using TomasAI.IFM.Application.Backtesting.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Prepared pure presentation tests; not an actor/emulator trading proof.
public sealed class BacktestingResultMetricsTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
    static readonly DateOnly Day = new(2026, 11, 4);
    static ResultTradeFact Trade(decimal net, DateTimeOffset close, decimal fees = 2, bool shortSide = false)
    {
        var attempt = Guid.NewGuid(); var component = Guid.NewGuid(); var leg = Guid.NewGuid();
        var sign = shortSide ? -1 : 1;
        var open = new ResultFillFact(Guid.NewGuid(), attempt, component, leg, Guid.NewGuid().ToString("N"),
            "ES20261218", sign, 6000, fees / 2, close.AddSeconds(-1));
        var exitPrice = 6000 + sign * (net + fees) / 50;
        var closing = new ResultFillFact(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), leg,
            Guid.NewGuid().ToString("N"), "ES20261218", -sign, exitPrice, fees / 2, close);
        return new(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), attempt,
            "ES.Daily.MorningBull.GuardedEntry.v1", "ES20261218", 50, Guid.NewGuid(), Guid.NewGuid(),
            "FrozenFixtureDetector.v1", Day, [open], [closing]);
    }
    static IReadOnlyDictionary<string, TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultMetric> Read(
        ResultTradeFact[] trades, ResultJournalFact[]? ledger = null, bool completeLedger = true,
        DateTimeOffset? cutoff = null, DateOnly? first = null, DateOnly? last = null)
        => BacktestingResultMetrics.Calculate(trades, ledger ?? [], cutoff ?? Start.AddDays(2), first, last,
            completeLedger, instant => DateOnly.FromDateTime(instant.UtcDateTime));
    static decimal Value(IReadOnlyDictionary<string, TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultMetric> metrics, string key)
        => decimal.Parse(metrics[key].Value!, CultureInfo.InvariantCulture);

    [Fact]
    public void AcceptedCashflowsProduceActualGrossFeesAndNetForBothSides()
    {
        foreach (var shortSide in new[] { false, true })
        {
            var metrics = Read([Trade(373, Start, shortSide: shortSide)]);
            Assert.Equal(375, Value(metrics, "closedRoundTripGrossUsd"));
            Assert.Equal(2, Value(metrics, "closedRoundTripFeesUsd"));
            Assert.Equal(373, Value(metrics, "closedRoundTripNetUsd"));
        }
    }
    [Fact]
    public void NetOfFeesDeterminesWinsLossesAndBreakevens()
    {
        var metrics = Read([Trade(-1, Start), Trade(0, Start.AddSeconds(2)), Trade(20, Start.AddSeconds(4))]);
        Assert.Equal(1, Value(metrics, "wins")); Assert.Equal(1, Value(metrics, "losses"));
        Assert.Equal(1, Value(metrics, "breakevens")); Assert.Equal(3, Value(metrics, "closedTrades"));
        Assert.Equal(1m / 3, Value(metrics, "winRate"));
    }
    [Fact]
    public void KnownClosedNetSequenceHasExplicitClosedEquityDrawdown()
    {
        var metrics = Read([Trade(358.02m, Start), Trade(-254.48m, Start.AddSeconds(2)), Trade(-304.48m, Start.AddSeconds(4))]);
        Assert.Equal(-200.94m, Value(metrics, "closedRoundTripNetUsd"));
        Assert.Equal(558.96m, Value(metrics, "maximumClosedEquityDrawdownUsd"));
        Assert.Contains("notMarkedOrTickDrawdown", metrics["maximumClosedEquityDrawdownUsd"].Basis, StringComparison.Ordinal);
    }
    [Fact]
    public void OpenAndPartialCloseDoNotCreateCompletedRoundtripStatistics()
    {
        var original = Trade(373, Start.AddHours(1));
        original = original with { OpeningFills = [original.OpeningFills[0] with { FilledAtUtc = Start.AddMinutes(-1) }] };
        var metrics = Read([original], cutoff: Start);
        Assert.Equal(0, Value(metrics, "closedTrades")); Assert.Null(metrics["winRate"].Value);
        var partial = original with { OpeningFills = [original.OpeningFills[0] with { SignedQuantity = 2 }] };
        Assert.Equal(0, Value(Read([partial]), "closedTrades"));
    }
    [Fact]
    public void CrossDayLedgerFeesAndWholeRoundtripAllocationRemainSeparate()
    {
        var next = Day.AddDays(1); var close = Start.AddDays(1);
        var trade = Trade(373, close);
        trade = trade with { OpeningFills = [trade.OpeningFills[0] with { FilledAtUtc = Start }] };
        var ledger = new[] { new ResultJournalFact(1, 1, Day, Start, 0, 1), new ResultJournalFact(2, 2, next, close, 375, 1) };
        var first = Read([trade], ledger, cutoff: Start.AddHours(2), first: Day, last: Day);
        Assert.Equal(-1, Value(first, "netPnlUsd")); Assert.Equal(0, Value(first, "closedTrades"));
        var second = Read([trade], ledger, first: next, last: next);
        Assert.Equal(374, Value(second, "netPnlUsd")); Assert.Equal(373, Value(second, "closedRoundTripNetUsd"));
    }
    [Fact]
    public void MissingLedgerEvidenceDoesNotMasqueradeAsClosedTradeTotals()
    {
        var metrics = Read([Trade(373, Start)], completeLedger: false);
        Assert.Null(metrics["netPnlUsd"].Value); Assert.Equal("IncompletePinnedLedgerHistory", metrics["netPnlUsd"].UnavailableReason);
        Assert.Equal(373, Value(metrics, "closedRoundTripNetUsd"));
    }
    [Fact]
    public void ReversalDeltasAreAppliedExactlyOnceAndDuplicateJournalsReject()
    {
        ResultJournalFact[] entries = [new(1, 1, Day, Start, 375, 2), new(2, 2, Day, Start.AddSeconds(1), -375, -2)];
        Assert.Equal(0, Value(Read([], entries), "netPnlUsd"));
        Assert.Throws<InvalidDataException>(() => Read([], [entries[0], entries[0]]));
    }
    [Fact]
    public void DuplicateFillOrAcceptedImmutableFieldTamperRejects()
    {
        var first = Trade(373, Start); var second = Trade(100, Start.AddSeconds(2));
        var duplicate = second with { OpeningFills = [second.OpeningFills[0] with { ExecutionFillId = first.OpeningFills[0].ExecutionFillId }] };
        Assert.Throws<InvalidDataException>(() => Read([first, duplicate]));
        Assert.Throws<InvalidDataException>(() => Read([first with { CashMultiplier = 0 }]));
        Assert.Throws<InvalidDataException>(() => Read([first with { OpeningWorkflowId = Guid.Empty }]));
    }
    [Fact]
    public void SimultaneousCloseCashflowsAreBucketedWithoutArbitraryTradeIdOrdering()
    {
        var metrics = Read([Trade(100, Start), Trade(-100, Start)]);
        Assert.Equal(0, Value(metrics, "maximumClosedEquityDrawdownUsd"));
    }
    static ResultDailyEquityFact Equity(DateOnly day, decimal begin, decimal end)
        => new(day, begin, end, 0, true, "VerifiedFlatEodCash.v1", new string('a', 64));
    [Fact]
    public void CompleteDailySeriesIncludesNoTradeDaysAndUsesSampleVariance()
    {
        var days = new[] { Day, Day.AddDays(1) };
        var result = BacktestingResultMetrics.DailySharpe(days, [Equity(days[0], 50000, 50500), Equity(days[1], 50500, 50500)], null, null);
        Assert.Null(result.UnavailableReason);
        Assert.Equal(Math.Sqrt(126), double.Parse(result.Value!, CultureInfo.InvariantCulture), 10);
        Assert.Contains("includesZeroTradeDays", result.Basis, StringComparison.Ordinal);
    }
    [Fact]
    public void OneDayZeroVarianceMissingDayOrUnqualifiedEquityIsNotAZeroSharpe()
    {
        Assert.Equal("InsufficientCompleteDailyObservations", BacktestingResultMetrics.DailySharpe([Day], [Equity(Day, 50000, 50000)], null, null).UnavailableReason);
        DateOnly[] dates = [Day, Day.AddDays(1)];
        Assert.Equal("ZeroOrInvalidDailyReturnVariance", BacktestingResultMetrics.DailySharpe(dates, [Equity(dates[0], 50000, 50000), Equity(dates[1], 50000, 50000)], null, null).UnavailableReason);
        Assert.Equal("IncompleteOrUnqualifiedEligibleDailyEquity", BacktestingResultMetrics.DailySharpe(dates, [Equity(Day, 50000, 50500)], null, null).UnavailableReason);
        Assert.Null(BacktestingResultMetrics.DailySharpe(dates, [Equity(dates[0], 50000, 50500) with { Complete = false }, Equity(dates[1], 50500, 50000)], null, null).Value);
    }
    [Fact]
    public void UnknownFlowTimingOrBrokenEquityContinuityCannotYieldSharpe()
    {
        DateOnly[] dates = [Day, Day.AddDays(1)];
        Assert.Equal("ExternalFlowTimingReturnMethodNotQualified", BacktestingResultMetrics.DailySharpe(dates,
            [Equity(dates[0], 50000, 50500) with { NetExternalFlowsUsd = 100 }, Equity(dates[1], 50500, 50000)], null, null).UnavailableReason);
        Assert.Equal("DailyEquityContinuityMismatch", BacktestingResultMetrics.DailySharpe(dates,
            [Equity(dates[0], 50000, 50500), Equity(dates[1], 50000, 50001)], null, null).UnavailableReason);
    }
}
