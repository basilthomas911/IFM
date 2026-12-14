using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.ResultMetrics;

public sealed class BacktestingResultsSelectedDayIntervalTests
{
    static readonly DateTimeOffset Through = new(2026, 11, 5, 22, 0, 0, TimeSpan.Zero);
    static BacktestingResultsData Data(params BacktestingResultSession[] sessions)
    {
        var scope = new BacktestingResultsScope(Guid.NewGuid(), 1, new('a', 64), new('b', 64),
            new('c', 64), new('d', 64), 101, 701, "", Through, Through, 1, "SyntheticIntervalFixture",
            Through.AddSeconds(-1), Through, true, new Dictionary<string, string>());
        var data = new BacktestingResultsData(1, scope, sessions, [], [], [], true);
        data = data with { Scope = scope with { Revision = BacktestingResultsDataReader.Revision(data) } };
        BacktestingResultsDataReader.Validate(data, scope.RunId, scope.Generation);
        return data;
    }
    static BacktestingResultSession November4()
        => new(new(2026, 11, 4), new DateTimeOffset(2026, 11, 3, 23, 5, 2, TimeSpan.Zero).AddTicks(5_246_056),
            new(2026, 11, 4, 22, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData("run")]
    [InlineData("2026")]
    [InlineData("2026-11")]
    [InlineData("2026-11-04")]
    public void Singleton_selection_publishes_the_exact_frozen_business_interval(string period)
    {
        var session = November4();
        var page = BacktestingResultsDataReader.Positions(Data(session), period);
        Assert.Equal(new(session.ValueDate, session.StartUtc, session.EndExclusiveUtc), page.SelectedDayInterval);
        Assert.Equal(0, page.SelectedDayInterval!.StartUtc.Offset.Ticks);
        Assert.Empty(page.Positions);
    }

    [Fact]
    public void Multi_day_selection_omits_interval_but_a_selected_day_preserves_its_own_bounds()
    {
        var first = November4();
        var second = new BacktestingResultSession(new(2026, 11, 5), first.StartUtc.AddDays(1), first.EndExclusiveUtc.AddDays(1));
        var data = Data(first, second);
        var all = BacktestingResultsDataReader.Positions(data, "run");
        Assert.Null(all.SelectedDayInterval);
        Assert.DoesNotContain("selectedDayInterval", JsonSerializer.Serialize(all, BacktestingResultsDataReader.Json), StringComparison.Ordinal);
        Assert.Equal(new(first.ValueDate, first.StartUtc, first.EndExclusiveUtc),
            BacktestingResultsDataReader.Positions(data, "2026-11-04").SelectedDayInterval);
    }

    [Theory]
    [InlineData("2026-11-03", "BACKTEST.RESULTS.PERIOD_FENCED")]
    [InlineData("2026-13-01", "BACKTEST.RESULTS.PERIOD_INVALID")]
    public void Missing_or_invalid_period_cannot_manufacture_a_day_interval(string period, string message)
    {
        var error = Assert.Throws<ArgumentException>(() => BacktestingResultsDataReader.Positions(Data(November4()), period));
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void A_future_session_cannot_publish_an_interval_before_the_observation_cutoff()
    {
        var future = new BacktestingResultSession(new(2026, 11, 6),
            new(2026, 11, 5, 23, 0, 0, TimeSpan.Zero), new(2026, 11, 6, 22, 0, 0, TimeSpan.Zero));
        var error = Assert.Throws<ArgumentException>(() => BacktestingResultsDataReader.Positions(Data(future), "2026-11-06"));
        Assert.Equal("BACKTEST.RESULTS.PERIOD_FENCED", error.Message);
    }

    [Fact]
    public void Legacy_page_without_interval_decodes_and_new_interval_has_web_canonical_fields()
    {
        var page = BacktestingResultsDataReader.Positions(Data(November4()), "run");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(page, BacktestingResultsDataReader.Json);
        using var document = JsonDocument.Parse(bytes);
        var interval = document.RootElement.GetProperty("selectedDayInterval");
        Assert.Equal("2026-11-04", interval.GetProperty("valueDate").GetString());
        Assert.Equal(November4().StartUtc, interval.GetProperty("startUtc").GetDateTimeOffset());
        Assert.Equal(November4().EndExclusiveUtc, interval.GetProperty("endExclusiveUtc").GetDateTimeOffset());
        var legacy = JsonSerializer.Serialize(page with { SelectedDayInterval = null }, BacktestingResultsDataReader.Json);
        Assert.DoesNotContain("selectedDayInterval", legacy, StringComparison.Ordinal);
        Assert.Null(JsonSerializer.Deserialize<BacktestingResultsPositionPage>(legacy, BacktestingResultsDataReader.Json)!.SelectedDayInterval);
    }

    [Fact]
    public void Dst_season_bounds_are_passed_through_without_deriving_utc_from_the_value_date()
    {
        var daylight = new BacktestingResultSession(new(2026, 10, 30),
            new(2026, 10, 29, 22, 0, 0, TimeSpan.Zero), new(2026, 10, 30, 21, 0, 0, TimeSpan.Zero));
        var standard = new BacktestingResultSession(new(2026, 11, 2),
            new(2026, 11, 1, 23, 0, 0, TimeSpan.Zero), new(2026, 11, 2, 22, 0, 0, TimeSpan.Zero));
        var data = Data(daylight, standard);
        foreach (var session in new[] { daylight, standard })
            Assert.Equal(new(session.ValueDate, session.StartUtc, session.EndExclusiveUtc),
                BacktestingResultsDataReader.Positions(data, session.ValueDate.ToString("yyyy-MM-dd")).SelectedDayInterval);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(129)]
    public void Existing_page_bounds_remain_enforced(int limit)
        => Assert.Throws<ArgumentOutOfRangeException>(() => BacktestingResultsDataReader.Positions(Data(November4()), "run", limit: limit));
}
