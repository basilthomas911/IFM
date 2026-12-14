using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.MarketData.Shared;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.ResultMetrics;

public sealed class BacktestingResultEntryCohortMetricTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
    static ResultFillFact Fill(Guid attempt, int quantity, DateTimeOffset time)
        => new(Guid.NewGuid(), attempt, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid().ToString("N"), "ES20261218", quantity, 6000, 1, time);
    static ResultTradeFact Trade(ResultFillFact[] opening, ResultFillFact[]? closing = null)
        => new(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), opening[0].ExecutionAttemptId,
            "FixturePolicy", "ES20261218", 50, Guid.NewGuid(), Guid.NewGuid(), "FixtureDetector",
            FuturesTradingValueDate.GetOperational(opening.Min(fill => fill.FilledAtUtc)), opening, closing ?? []);
    static IReadOnlyDictionary<string, BacktestingResultMetric> Calculate(ResultTradeFact[] trades, DateTimeOffset cutoff,
        DateOnly? first = null, DateOnly? last = null)
        => BacktestingResultMetrics.Calculate(trades, [], cutoff, first, last, false, FuturesTradingValueDate.GetOperational);

    [Fact]
    public void Multiple_accepted_opening_fills_count_one_position_and_sum_remaining_contracts()
    {
        var attempt = Guid.NewGuid();
        var trade = Trade([Fill(attempt, 1, Start), Fill(attempt, 2, Start.AddSeconds(1))]);
        var metrics = Calculate([trade], Start.AddSeconds(2));
        Assert.Equal("1", metrics["openedPositions"].Value);
        Assert.Equal("3", metrics["openQuantity"].Value);
        Assert.Equal("count", metrics["openedPositions"].Unit);
        Assert.Equal("contracts", metrics["openQuantity"].Unit);
        Assert.Contains("firstFillCmeValueDateInPeriod", metrics["openedPositions"].Basis, StringComparison.Ordinal);
        Assert.Null(metrics["openedPositions"].UnavailableReason);
    }

    [Fact]
    public void Partial_long_and_short_positions_sum_absolute_remaining_quantity_without_netting()
    {
        var longAttempt = Guid.NewGuid(); var shortAttempt = Guid.NewGuid();
        var longTrade = Trade([Fill(longAttempt, 3, Start)], [Fill(Guid.NewGuid(), -2, Start.AddSeconds(1))]);
        var shortTrade = Trade([Fill(shortAttempt, -2, Start)], [Fill(Guid.NewGuid(), 1, Start.AddSeconds(1))]);
        var metrics = Calculate([longTrade, shortTrade], Start.AddSeconds(2));
        Assert.Equal("2", metrics["openedPositions"].Value);
        Assert.Equal("2", metrics["openQuantity"].Value);
        Assert.Equal("0", metrics["closedTrades"].Value);
    }

    [Fact]
    public void Future_first_fills_additions_and_closes_do_not_leak_through_the_selected_cutoff()
    {
        var attempt = Guid.NewGuid();
        var trade = Trade([Fill(attempt, 1, Start), Fill(attempt, 2, Start.AddSeconds(2))],
            [Fill(Guid.NewGuid(), -3, Start.AddSeconds(3))]);
        var future = Trade([Fill(Guid.NewGuid(), 1, Start.AddSeconds(10))]);
        var before = Calculate([trade, future], Start.AddTicks(-1));
        Assert.Equal("0", before["openedPositions"].Value); Assert.Equal("0", before["openQuantity"].Value);
        var first = Calculate([trade, future], Start);
        Assert.Equal("1", first["openedPositions"].Value); Assert.Equal("1", first["openQuantity"].Value);
        var added = Calculate([trade, future], Start.AddSeconds(2));
        Assert.Equal("1", added["openedPositions"].Value); Assert.Equal("3", added["openQuantity"].Value);
        var closed = Calculate([trade, future], Start.AddSeconds(3));
        Assert.Equal("1", closed["openedPositions"].Value); Assert.Equal("0", closed["openQuantity"].Value);
        Assert.Equal("1", closed["closedTrades"].Value);
    }

    [Fact]
    public void Entry_cohort_uses_first_fill_cme_date_and_is_distinct_from_close_date_allocation()
    {
        var prior = Trade([Fill(Guid.NewGuid(), 1, new(2026, 10, 30, 14, 0, 0, TimeSpan.Zero))],
            [Fill(Guid.NewGuid(), -1, Start)]);
        var evening = new DateTimeOffset(2026, 11, 4, 23, 0, 0, TimeSpan.Zero);
        var current = Trade([Fill(Guid.NewGuid(), -2, evening)]);
        var november = Calculate([prior, current], evening, new(2026, 11, 1), new(2026, 11, 30));
        Assert.Equal("1", november["openedPositions"].Value); Assert.Equal("2", november["openQuantity"].Value);
        Assert.Equal("1", november["closedTrades"].Value);
        var november4 = Calculate([prior, current], evening, new(2026, 11, 4), new(2026, 11, 4));
        Assert.Equal("0", november4["openedPositions"].Value); Assert.Equal("0", november4["openQuantity"].Value);
        Assert.Equal("1", november4["closedTrades"].Value);
        var november5 = Calculate([prior, current], evening, new(2026, 11, 5), new(2026, 11, 5));
        Assert.Equal("1", november5["openedPositions"].Value); Assert.Equal("2", november5["openQuantity"].Value);
        Assert.Equal("0", november5["closedTrades"].Value);
    }
}
