using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research;

namespace TomasAI.IFM.Application.Backtesting.Research.UnitTests;

public sealed class ResearchMetricsTests
{
    static readonly DateOnly Day = new(2026, 11, 4);
    static ResearchExecutionSnapshot Model(string treatment = ResearchExecutionSnapshot.SeparateCost, decimal fee = 2.24m, decimal slip = 1)
        => new("Research.Execution.v1", 50, .25m, fee, slip, treatment, "NextEligibleObservation", "OneContract") { MarginRequirementPerContractUsd = 25000 };
    static ResearchMetricsAccumulator New(ResearchExecutionSnapshot? model = null, DateOnly[]? dates = null)
        => new(50000, Day, Day.AddDays(5), model ?? Model(), dates ?? [Day]);
    static ResearchFill Fill(string id, string position, string kind, decimal price, long ns, int direction = 1, decimal quantity = 1, decimal fee = 2.24m, decimal slip = 12.5m, DateOnly? date = null)
        => new(id, position, "ES.Daily.Test.v1", "ES20261218", direction, kind, quantity, ns, date ?? Day, price, fee, slip);
    static decimal Number(ResearchMetricsAccumulator metrics, string key) => decimal.Parse(metrics.CaptureMetrics()[key].Value!, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(1)] [InlineData(-1)]
    public void Long_and_short_separate_cost_hand_calculation_charges_each_fee_and_slippage_once(int direction)
    {
        var m = New(); m.ObserveMark(1, Day, "ES20261218", 6000);
        m.RecordFill(Fill("open", "one", "Open", 6000, 1, direction));
        m.ObserveMark(2, Day, "ES20261218", 6000 + direction * 7.75m);
        m.RecordFill(Fill("close", "one", "Close", 6000 + direction * 7.75m, 2, direction));
        var trade = Assert.Single(m.CaptureTrades());
        Assert.Equal(387.5m, trade.GrossUsd); Assert.Equal(4.48m, trade.FeesUsd); Assert.Equal(25, trade.ModeledSlippageUsd); Assert.Equal(358.02m, trade.NetUsd);
        Assert.Equal("Closed", trade.Status); Assert.Equal("Win", trade.Outcome); Assert.Equal(50358.02m, m.MarkedEquityUsd);
    }

    [Fact]
    public void In_price_slippage_and_separate_cost_reconcile_but_are_never_both_charged()
    {
        var included = New(Model(ResearchExecutionSnapshot.InFillPrice)); var separate = New();
        foreach (var m in new[] { included, separate }) m.ObserveMark(1, Day, "ES20261218", 6000);
        included.RecordFill(Fill("open", "one", "Open", 6000.25m, 1)); separate.RecordFill(Fill("open", "one", "Open", 6000, 1));
        foreach (var m in new[] { included, separate }) m.ObserveMark(2, Day, "ES20261218", 6010);
        included.RecordFill(Fill("close", "one", "Close", 6009.75m, 2)); separate.RecordFill(Fill("close", "one", "Close", 6010, 2));
        Assert.Equal(475, included.GrossUsd); Assert.Equal(500, separate.GrossUsd); Assert.Equal(470.52m, included.NetUsd); Assert.Equal(separate.NetUsd, included.NetUsd);
        Assert.Equal("IncludedInFillPrice_ReportedOnly", included.CaptureMetrics()["modeledSlippageUsd"].Basis);
    }

    [Fact]
    public void Partial_close_retains_individual_fills_and_defers_final_outcome()
    {
        var m = New(Model(fee: 0, slip: 0)); m.ObserveMark(1, Day, "ES20261218", 100);
        m.RecordFill(Fill("open", "one", "Open", 100, 1, quantity: 2, fee: 0, slip: 0));
        m.ObserveMark(2, Day, "ES20261218", 110); m.RecordFill(Fill("half", "one", "Close", 110, 2, fee: 0, slip: 0));
        var partial = Assert.Single(m.CaptureTrades()); Assert.Equal("PartiallyClosed", partial.Status); Assert.Null(partial.Outcome); Assert.Equal(1, partial.OpenQuantity);
        Assert.Equal(500, partial.GrossUsd); Assert.Equal(500, partial.UnrealizedUsd); Assert.Equal(0, Number(m, "closedTrades"));
        m.ObserveMark(3, Day, "ES20261218", 90); m.RecordFill(Fill("last", "one", "Close", 90, 3, fee: 0, slip: 0));
        var closed = Assert.Single(m.CaptureTrades()); Assert.Equal(3, closed.Fills.Length); Assert.Equal(100, closed.ExitPrice); Assert.Equal("Breakeven", closed.Outcome);
        Assert.Equal(1, Number(m, "breakevens")); Assert.Equal(0, m.OpenQuantity);
    }

    [Fact]
    public void Opening_fees_are_accounted_while_open_but_not_misclassified_as_a_closed_loser()
    {
        var m = New(Model(slip: 0)); m.ObserveMark(1, Day, "ES20261218", 6000); m.RecordFill(Fill("open", "one", "Open", 6000, 1, slip: 0));
        Assert.Equal(-2.24m, m.NetUsd); Assert.Equal(49997.76m, m.MarkedEquityUsd); Assert.Equal(50000, m.ClosedEquityUsd);
        Assert.Null(Assert.Single(m.CaptureTrades()).Outcome); Assert.Equal("NoClosedTrades", m.CaptureMetrics()["winRate"].UnavailableReason);
    }

    [Fact]
    public void Closed_drawdown_matches_frozen_three_trade_net_sequence_and_marked_drawdown_keeps_unsampled_extreme()
    {
        var m = New(Model(fee: 0, slip: 0)); long ns = 0;
        foreach (var net in new[] { 358.02m, -254.48m, -304.48m })
        {
            var id = (++ns).ToString(CultureInfo.InvariantCulture); m.ObserveMark(ns, Day, "ES20261218", 6000); m.RecordFill(Fill(id + "o", id, "Open", 6000, ns, fee: 0, slip: 0));
            m.ObserveMark(++ns, Day, "ES20261218", 6000 + net / 50); m.RecordFill(Fill(id + "c", id, "Close", 6000 + net / 50, ns, fee: 0, slip: 0));
        }
        Assert.Equal(558.96m, Number(m, "closedDrawdownUsd")); Assert.Equal(-200.94m, m.NetUsd); Assert.Equal(1, Number(m, "wins")); Assert.Equal(2, Number(m, "losses"));
        var marked = New(Model(fee: 0, slip: 0)); marked.ObserveMark(1, Day, "ES20261218", 6000); marked.RecordFill(Fill("o", "p", "Open", 6000, 1, fee: 0, slip: 0));
        marked.ObserveMark(2, Day, "ES20261218", 5990); marked.ObserveMark(3, Day, "ES20261218", 6000);
        Assert.Equal(500, Number(marked, "markedDrawdownUsd")); Assert.Equal(0, Number(marked, "closedDrawdownUsd"));
    }

    [Fact]
    public void Duplicate_exact_fill_is_idempotent_changed_duplicate_or_overclose_or_regression_is_rejected()
    {
        var m = New(Model(fee: 0, slip: 0)); m.ObserveMark(10, Day, "ES20261218", 6000); var open = Fill("o", "p", "Open", 6000, 10, fee: 0, slip: 0);
        m.RecordFill(open); m.RecordFill(open); Assert.Equal(1, m.OpenQuantity);
        Assert.Throws<InvalidDataException>(() => m.RecordFill(open with { Price = 6001 }));
        Assert.Throws<InvalidOperationException>(() => m.RecordFill(Fill("bad", "p", "Close", 6000, 11, quantity: 2, fee: 0, slip: 0)));
        Assert.Throws<InvalidDataException>(() => m.ObserveMark(9, Day, "ES20261218", 6000));
        Assert.Equal(1, m.OpenQuantity); Assert.Equal(10, m.ThroughNs);
    }

    [Fact]
    public void Complete_no_trade_days_are_included_in_sample_daily_sharpe_and_sortino()
    {
        var dates = new[] { Day, Day.AddDays(1), Day.AddDays(2) }; var m = New(Model(fee: 0, slip: 0), dates);
        m.ObserveMark(1, dates[0], "ES20261218", 6000); m.RecordFill(Fill("a", "a", "Open", 6000, 1, fee: 0, slip: 0));
        m.ObserveMark(2, dates[0], "ES20261218", 6010); m.RecordFill(Fill("b", "a", "Close", 6010, 2, fee: 0, slip: 0)); m.CompleteDay(dates[0], true);
        m.CompleteDay(dates[1], true); // Zero return contributes to both denominators.
        m.ObserveMark(3, dates[2], "ES20261218", 6000); m.RecordFill(Fill("c", "b", "Open", 6000, 3, fee: 0, slip: 0, date: dates[2]));
        m.ObserveMark(4, dates[2], "ES20261218", 5989.9m); m.RecordFill(Fill("d", "b", "Close", 5989.9m, 4, fee: 0, slip: 0, date: dates[2])); m.CompleteDay(dates[2], true);
        // +1%,0%,-1% => mean0, sampleSD1%; both annualized ratios exactly0.
        Assert.Equal(0, Number(m, "dailySharpe")); Assert.Equal(0, Number(m, "dailySortino")); Assert.Equal(3, m.CaptureDailyEquity().Length);
    }

    [Theory]
    [InlineData("calendar", "EligibleDayCalendarNotDeclared")]
    [InlineData("single", "InsufficientCompleteDays")]
    [InlineData("gap", "MissingEligibleDay")]
    [InlineData("incomplete", "IncompleteDailyEquity")]
    [InlineData("constant", "ZeroReturnVariance")]
    public void Missing_daily_denominators_are_explicit(string scenario, string reason)
    {
        var model = Model(fee: 0, slip: 0);
        var m = scenario == "calendar" ? new ResearchMetricsAccumulator(50000, Day, Day.AddDays(2), model) : New(model, [Day, Day.AddDays(1)]);
        m.CompleteDay(Day, scenario != "incomplete");
        if (scenario is "constant" or "incomplete") m.CompleteDay(Day.AddDays(1), true);
        if (scenario == "gap") m.CompleteDay(Day.AddDays(2), true);
        Assert.Null(m.CaptureMetrics()["dailySharpe"].Value); Assert.Equal(reason, m.CaptureMetrics()["dailySharpe"].UnavailableReason);
    }

    [Fact]
    public void Date_fee_schedule_preserves_archived_cost_change_and_rejects_unfrozen_costs()
    {
        var before = new DateOnly(2026, 6, 30); var after = new DateOnly(2026, 7, 1);
        var model = Model() with { CommissionSchedule = [new(DateOnly.MinValue, 2.25m), new(after, 2.24m)] };
        var m = new ResearchMetricsAccumulator(50000, before, after, model, [before, after]);
        Assert.Equal(2.25m, m.CommissionFor(before, 1)); Assert.Equal(2.24m, m.CommissionFor(after, 1));
        Assert.Throws<ArgumentException>(() => m.RecordFill(Fill("bad", "bad", "Open", 6000, 1, fee: 2.24m, date: before)));
        Assert.Equal(0, m.OpenQuantity);
    }

    [Fact]
    public void Unmarked_exposure_is_unavailable_and_simulated_snapshot_never_contains_application_fill_ids()
    {
        var m = New(Model(fee: 0, slip: 0)); m.RecordFill(Fill("sim/o", "sim/p", "Open", 6000, 1, fee: 0, slip: 0));
        m.ObserveMark(2, Day, "ES20261218", 6001); m.CompleteDay(Day, true);
        Assert.Equal("IncompleteMarkCoverage", m.CaptureMetrics()["markedDrawdownUsd"].UnavailableReason);
        Assert.False(Assert.Single(m.CaptureDailyEquity()).Complete);
        var snapshot = new ResearchSnapshot { RunId = Guid.NewGuid(), Positions = m.CaptureTrades(), Metrics = m.CaptureMetrics() };
        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"mode\":\"Research\"", json); Assert.DoesNotContain("acceptedFill", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(typeof(ResearchFill).GetProperties(), value => value.Name is "ExecutionAttemptId" or "LedgerJournalId");
    }

    [Fact]
    public void Offline_period_calculator_matches_incremental_accounting_and_rejects_unseeded_cross_period_close()
    {
        var open = Fill("o", "p", "Open", 6000, 1); var close = Fill("c", "p", "Close", 6007.75m, 2);
        ResearchMetricsObservation[] events = [new ResearchMarkObservation(new(1, 6000, "ES20261218"), Day), new ResearchFillObservation(open),
            new ResearchMarkObservation(new(2, 6007.75m, "ES20261218"), Day), new ResearchFillObservation(close), new ResearchDayObservation(Day, true)];
        var result = ResearchMetricsCalculator.Calculate(50000, Day, Day, Model(), events, [Day]);
        Assert.Equal("358.02", result.Metrics["netUsd"].Value); Assert.Single(result.Positions); Assert.Single(result.DailyEquity);
        Assert.Throws<InvalidOperationException>(() => ResearchMetricsCalculator.Calculate(50000, Day, Day, Model(), [new ResearchFillObservation(close)], [Day]));
    }

    [Fact]
    public void Full_web_snapshot_serialization_covers_partial_closed_scoped_metrics_and_frozen_indicator_context()
    {
        var ns = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000;
        var model = Model() with { SizingRule = "ExplicitSyntheticSerializationFixture_NotTradingAcceptance" };
        var m = new ResearchMetricsAccumulator(100000, Day, Day, model, [Day]);
        var context = new ResearchTradeContext { DcNs = ns, SignalNs = ns + 1_000_000_000, DcPrice = 6000, LockedThreshold = 10,
            AtDc = new(ns, ns - 60_000_000_000, ns - 1_000_000_000, 6000, 5999, 5998, 10, "SyntheticFrozenDcBar"),
            AtEntry = new(ns + 2_000_000_000, ns, ns + 1_000_000_000, 6001, 6000, 5999, 10, "SyntheticFrozenEntryBar"),
            ParameterReferences = ["SyntheticParameterSet.v1"], Coverage = ["SyntheticSerializationFixture_NotHistorical"] };
        m.ObserveMark(ns + 2_000_000_000, Day, "ES20261218", 6002);
        m.RecordFill(Fill("sim/partial/open", "sim/partial", "Open", 6002, ns + 2_000_000_000, quantity: 2, fee: 4.48m, slip: 25) with { Context = context });
        m.ObserveMark(ns + 3_000_000_000, Day, "ES20261218", 6004);
        m.RecordFill(Fill("sim/partial/close", "sim/partial", "Close", 6004, ns + 3_000_000_000));
        m.RecordFill(Fill("sim/closed/open", "sim/closed", "Open", 6004, ns + 3_000_000_000) with { Policy = "ES.Daily.SecondSynthetic.v1", Context = context });
        m.ObserveMark(ns + 4_000_000_000, Day, "ES20261218", 6008);
        m.RecordFill(Fill("sim/closed/close", "sim/closed", "Close", 6008, ns + 4_000_000_000) with { Policy = "ES.Daily.SecondSynthetic.v1", Context = context with { ExitReason = "SyntheticTarget" } });
        m.CompleteDay(Day, true);
        var run = Guid.Parse("9144aa37-91b1-493c-a16a-7f897a5b07b1");
        var snapshot = new ResearchSnapshot { RunId = run, Generation = 1, Sequence = 7, Status = "Running", RequestedStart = Day, RequestedEnd = Day, ThroughNs = m.ThroughNs,
            Identity = new(run, 1, new('a', 64), new('b', 64), new('c', 64)), Execution = model, Metrics = m.CaptureMetrics(),
            PeriodMetrics = new Dictionary<string, IReadOnlyDictionary<string, ResearchMetric>> { ["2026-11-04"] = m.CaptureMetrics() },
            StrategyMetrics = new Dictionary<string, IReadOnlyDictionary<string, ResearchMetric>> { ["SyntheticCombinedScope_NotPerPolicyPerformance"] = m.CaptureMetrics() },
            Positions = m.CaptureTrades(), DailyEquity = m.CaptureDailyEquity(), PricePoints = [new(m.ThroughNs, 6008, "ES20261218")],
            EquityPoints = [new(m.ThroughNs, m.ClosedEquityUsd, m.MarkedEquityUsd, m.CurrentDrawdownUsd)],
            Markers = [new(ns + 2_000_000_000, 6002, "Open", "sim/partial", "ES.Daily.Test.v1")], Coverage = ["SyntheticSerializationFixture_NotHistorical_NotTradingAcceptance"] };
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web); var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, options);
        var restored = JsonSerializer.Deserialize<ResearchSnapshot>(bytes, options)!;
        Assert.Equal(snapshot.Identity, restored.Identity); Assert.Equal(2, restored.Positions.Length);
        Assert.Equal("PartiallyClosed", restored.Positions[0].Status); Assert.Equal("Closed", restored.Positions[1].Status);
        Assert.NotNull(restored.Positions[0].Context!.AtDc); Assert.NotNull(restored.Positions[0].Context!.AtEntry);
        Assert.Single(restored.PeriodMetrics); Assert.Single(restored.StrategyMetrics);
        if (Environment.GetEnvironmentVariable("IFM_RESEARCH_WIRE_FIXTURE_OUTPUT") is { Length: > 0 } path)
        { using var output = new FileStream(path, FileMode.CreateNew); output.Write(bytes); }
    }
}
