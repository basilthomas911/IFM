using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingFinancialChartReaderTests
{
    static readonly DateTime At = new(2026, 11, 4, 18, 0, 0, DateTimeKind.Utc);
    [Fact]
    public async Task History_uses_actual_entry_deltas_including_reversal_and_original_commit_times()
    {
        var fixture = new Fixture();
        var result = await fixture.Reader.ReadAsync(new(At), default);
        Assert.True(result.JournalHistoryComplete);
        Assert.Equal(20, result.History.Length);
        Assert.Equal(49998, result.History.Last(value => value.Chart == "cash").Value);
        Assert.Equal(-2, result.History.Last(value => value.Series == "Net P&L").Value);
        Assert.All(result.History, point => Assert.True(point.SourceUtc <= new DateTimeOffset(At)));
        Assert.Equal(new DateTimeOffset(At.AddMinutes(-5)), result.History[0].SourceUtc);
        Assert.Equal(50008, result.CashUsd);
        Assert.Equal(8, result.NetPnlUsd);
        Assert.Equal(0, result.PositionReserve);
        Assert.Contains("NoCoverage", result.Coverage["reserveHistory"]);
        await fixture.Portfolio.Received(1).ReadFinancialChartHistoryAsync(Arg.Is<FinancialChartHistoryRequest>(r =>
            r.CutoffUtc == At && r.CashAccountId == 301 && r.RealizedPnlAccountId == 306 && r.CommissionAccountId == 303), default);
    }

    [Fact]
    public async Task Missing_consistent_snapshot_does_not_present_current_financial_values_as_coherent()
    {
        var fixture = new Fixture();
        fixture.Financial.ReadObserverSnapshotAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetFundPerformanceMetricsRequest>(), Arg.Any<CancellationToken>())
            .Returns(new FinancialRead<FinancialObserverSnapshot>(FinancialReadStatus.NotFound, null, 0, At));
        var result = await fixture.Reader.ReadAsync(new(At), default);
        Assert.Null(result.CashUsd); Assert.Null(result.GrossPnlUsd); Assert.NotNull(result.NoCoverage);
        Assert.NotEmpty(result.History);
    }

    [Fact]
    public async Task Snapshot_that_advances_during_read_keeps_actual_observed_end_and_history_cutoff()
    {
        var fixture = new Fixture();
        fixture.Financial.ReadObserverSnapshotAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetFundPerformanceMetricsRequest>(), Arg.Any<CancellationToken>())
            .Returns(new FinancialRead<FinancialObserverSnapshot>(FinancialReadStatus.Found, Fixture.Snapshot(), 9, At.AddMinutes(1)));
        var result = await fixture.Reader.ReadAsync(new(At), default);
        Assert.Equal(new DateTimeOffset(At), result.ReadStartedUtc);
        Assert.Equal(new DateTimeOffset(At.AddMinutes(1)), result.AsOfUtc);
        Assert.All(result.History, point => Assert.True(point.SourceUtc <= new DateTimeOffset(At)));
    }

    [Fact]
    public async Task Future_journal_or_changing_history_revision_is_rejected()
    {
        var fixture = new Fixture();
        fixture.Portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new[] { fixture.Rows[0] with { CommittedAtUtc = At.AddTicks(1) } });
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Reader.ReadAsync(new(At), default));
        fixture.Portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new[] { fixture.Rows[0], fixture.Rows[1] with { SnapshotRevision = 100 } });
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Reader.ReadAsync(new(At), default));
    }

    [Fact]
    public async Task History_is_paged_with_pinned_revision_and_reset_replays_the_same_actual_prefix()
    {
        var fixture = new Fixture();
        var rows = Enumerable.Range(1, 513).Select(id => fixture.Rows[0] with
        { JournalId = id, FinancialRevision = id, SnapshotRevision = 1000,
            CommittedAtUtc = At.AddSeconds(id - 600), CashDeltaUsd = 1 }).ToArray();
        fixture.Portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlyList<FinancialChartJournalRow>)rows
                .Where(row => row.FinancialRevision > call.Arg<FinancialChartHistoryRequest>().AfterRevision)
                .Take(call.Arg<FinancialChartHistoryRequest>().PageSize).ToArray());
        var first = await fixture.Reader.ReadAsync(new(At), default);
        Assert.Equal(2048, first.History.Length); Assert.False(first.JournalHistoryComplete);
        var second = await fixture.Reader.ReadAsync(new(At), default);
        Assert.Equal(4, second.History.Length); Assert.True(second.JournalHistoryComplete);
        Assert.Equal(513, second.History.Single(point => point.Chart == "cash").Value);
        await fixture.Portfolio.Received(1).ReadFinancialChartHistoryAsync(Arg.Is<FinancialChartHistoryRequest>(r =>
            r.AfterRevision == 512 && r.SnapshotRevision == 1000), default);
        fixture.Reader.ResetHistory();
        var again = await fixture.Reader.ReadAsync(new(At), default);
        Assert.Equal(first.History, again.History);
    }

    [Fact]
    public async Task Composed_observer_rebuilds_all_financial_pages_after_live_poll_and_keeps_dates_independent()
    {
        var fixture = new Fixture();
        var rows = Enumerable.Range(1, 1200).Select(id => fixture.Rows[0] with
        { JournalId = id, FinancialRevision = id, SnapshotRevision = 1200,
            CommittedAtUtc = (id <= 600 ? At : At.AddDays(1)).AddSeconds(id % 600 - 600),
            CashDeltaUsd = 1, RealizedPnlDeltaUsd = 2, CommissionDeltaUsd = 1 }).ToArray();
        fixture.Portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlyList<FinancialChartJournalRow>)rows.Where(row =>
                row.CommittedAtUtc <= call.Arg<FinancialChartHistoryRequest>().CutoffUtc &&
                row.FinancialRevision > call.Arg<FinancialChartHistoryRequest>().AfterRevision)
                .Take(call.Arg<FinancialChartHistoryRequest>().PageSize).ToArray());
        var market = Substitute.For<TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbReadContext>();
        market.ReadCommittedMarketChartPageAsync(Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateTimeOffset>(),
            Arg.Any<TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.CommittedMarketChartCursor?>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.CommittedMarketChartObservation>());
        market.GetEconomicCalendarsAsync(Arg.Any<DateTime>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.EconomicCalendarReadModel>());
        var reader = new BacktestingMarketChartProjectionReader(market,
            async (context, token) => await fixture.Reader.ReadAsync(context.LogicalUtc, token), fixture.Reader.ResetHistory);
        var run = Guid.NewGuid(); var worker = Guid.NewGuid();
        var contexts = new[] { At, At.AddDays(1) }.Select(at => new BacktestingChartReadContext(run, 1, worker,
            Guid.NewGuid(), "ES20261218", DateOnly.FromDateTime(at), new(at))).ToArray();
        var directory = Path.Combine(Path.GetTempPath(), "ifm-composed-financial-charts-" + Guid.NewGuid().ToString("N"));
        try
        {
            var publisher = new BacktestingChartPublisher(run, 1, worker, () => contexts, reader, directory);
            // Latest-date first page consists entirely of preceding-day journals.
            // That scan must advance independently without consuming their points.
            await publisher.PollOnceAsync(default);
            var active = await publisher.GetAsync(); Assert.NotNull(active);
            Assert.Contains("financialHistoryCompleteness", active.NoCoverage.Keys);
            for (var poll = 0; poll < 7; poll++) await publisher.PollOnceAsync(default);
            var archive = await publisher.CompleteAndArchiveAsync(default);
            Assert.Equal(4800, archive.PointCount);
            using var zip = System.IO.Compression.ZipFile.OpenRead(archive.Path);
            foreach (var date in new[] { "20261104", "20261105" })
            {
                var points = new List<BacktestingChartPoint>();
                foreach (var entry in zip.Entries.Where(entry => entry.FullName.StartsWith(date + "/", StringComparison.Ordinal)
                    && entry.Name is not ("index.json" or "snapshot.json")))
                {
                    await using var stream = entry.Open();
                    points.AddRange((await System.Text.Json.JsonSerializer.DeserializeAsync<BacktestingChartPoint[]>(stream,
                        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!);
                }
                Assert.Equal(2400, points.Count);
                Assert.Equal(points.Count, points.Select(point => point.Identity).Distinct().Count());
                Assert.All(points, point => Assert.Equal(date, point.SourceUtc.ToString("yyyyMMdd")));
                var expectedLast = date == "20261104" ? 600 : 1200;
                Assert.Equal(expectedLast, points.Last(point => point.Chart == "cash").Value);
                Assert.Equal(expectedLast, points.Last(point => point.Series == "Net P&L").Value);
                var page = await publisher.GetAsync(DateOnly.ParseExact(date, "yyyyMMdd"));
                Assert.NotNull(page); Assert.True(page.History.Complete);
                Assert.DoesNotContain("financialHistoryCompleteness", page.NoCoverage.Keys);
            }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("Current", true)]
    [InlineData("PastDate", false)]
    [InlineData("Rollover", false)]
    [InlineData("ForeignRun", false)]
    [InlineData("ForeignGeneration", false)]
    [InlineData("ForeignEpoch", false)]
    [InlineData("FutureCutoff", false)]
    public async Task Current_summary_survives_advancing_clock_only_for_exact_active_session(string mismatch, bool expected)
    {
        DateTimeOffset logical = new(At);
        var fixture = new Fixture(() => logical);
        fixture.Financial.ReadObserverSnapshotAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetFundPerformanceMetricsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => { logical = new DateTimeOffset(At.AddMinutes(1)); return new FinancialRead<FinancialObserverSnapshot>(
                FinancialReadStatus.Found, Fixture.Snapshot(), 9, logical.UtcDateTime); });
        var context = new BacktestingChartReadContext(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), "ES20261218", new(2026, 11, 4), new(At));
        var market = Substitute.For<TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbReadContext>();
        market.ReadCommittedMarketChartPageAsync(Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateTimeOffset>(),
            Arg.Any<TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.CommittedMarketChartCursor?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.CommittedMarketChartObservation>());
        market.GetEconomicCalendarsAsync(Arg.Any<DateTime>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.EconomicCalendarReadModel>());
        var reader = new BacktestingMarketChartProjectionReader(market, async (_, token) =>
        {
            var observation = await fixture.Reader.ReadAsync(context.LogicalUtc, token);
            var current = context with { LogicalUtc = logical };
            current = mismatch switch
            {
                "PastDate" => current with { ValueDate = context.ValueDate.AddDays(1) },
                "Rollover" => current with { LogicalUtc = new DateTimeOffset(2026, 11, 4, 23, 0, 0, TimeSpan.Zero) },
                "ForeignRun" => current with { RunId = Guid.NewGuid() },
                "ForeignGeneration" => current with { Generation = 2 },
                "ForeignEpoch" => current with { SessionEpoch = Guid.NewGuid() },
                "FutureCutoff" => current with { LogicalUtc = context.LogicalUtc.AddTicks(-1) },
                _ => current
            };
            return observation with { CurrentSession = current };
        });
        var result = await reader.ReadAsync(context, null, 2048, default);
        Assert.All(result.Points, point => Assert.True(point.SourceUtc <= context.LogicalUtc));
        if (expected)
        {
            var actual = Assert.IsType<BacktestingFinancialChartObservation>(result.Financial);
            Assert.Equal(50008, actual.CashUsd); Assert.Equal(8, actual.NetPnlUsd);
            Assert.Equal(context.LogicalUtc, actual.MarketHistoryThroughUtc);
            Assert.True(actual.AsOfUtc > context.LogicalUtc); Assert.Equal(logical, actual.AsOfUtc);
            Assert.Equal(9, actual.Revision); Assert.Equal(context.LogicalUtc, actual.ReadStartedUtc);
            Assert.DoesNotContain("currentFinancial", result.NoCoverage!.Keys);
        }
        else { Assert.Null(result.Financial); Assert.Contains("currentFinancial", result.NoCoverage!.Keys); }
        Assert.NotEmpty(result.Points); // journal history remains available under its original cutoff
    }

    sealed class Fixture
    {
        public IFinancialQueryStore Financial { get; } = Substitute.For<IFinancialQueryStore>();
        public IPortfolioDbReadContext Portfolio { get; } = Substitute.For<IPortfolioDbReadContext>();
        public BacktestingFinancialChartReader Reader { get; }
        public FinancialChartJournalRow[] Rows { get; }
        internal static FinancialObserverSnapshot Snapshot() => new(
            new(201, "Active", [new(301, 701, "USD", 50010, 2, 50008)], 0, 50008, true),
            new() { Currency = "USD", PnlAmount = 10, TradeCommission = 2 }, new([]));
        public Fixture(Func<DateTimeOffset>? actualClock = null)
        {
            Financial.ReadObserverSnapshotAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetFundPerformanceMetricsRequest>(), Arg.Any<CancellationToken>())
                .Returns(new FinancialRead<FinancialObserverSnapshot>(FinancialReadStatus.Found, Snapshot(), 9, At));
            FinancialChartJournalRow Row(int id, decimal cash, decimal gross, decimal fees) => new(id, id, 9,
                At.AddMinutes(id - 6), Guid.NewGuid(), new() { BookId = 201, FundId = 701, Currency = "USD" }, cash, gross, fees);
            Rows = [Row(1, 50000, 0, 0), Row(2, -1, 0, 1), Row(3, 10, 10, 0), Row(4, -1, 0, 1), Row(5, -10, -10, 0)];
            Portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>()).Returns(Rows);
            Reader = new(Financial, Portfolio, new() { PortfolioId = 101, FundId = 701 }, new(2026, 11, 4), 201, 301, 306, 303,
                () => new() { AccountAlias = "TEST-ONLY", Currency = "USD", Complete = true, AsOfUtc = At, SourceSequence = 3 }, actualClock);
        }
    }
}
