using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class BacktestingExecutionContextTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
    static ResultFillFact Fill(Guid attempt, int quantity, decimal price, DateTimeOffset at)
        => new(Guid.NewGuid(), attempt, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid().ToString("N"), "ES20261218", quantity, price, 1, at);
    static ResultTradeFact Trade(int direction = 1)
    {
        var attempt = Guid.NewGuid();
        return new("position", "trade", attempt, "ES.Daily.MorningBull.GuardedEntry.v1", "ES20261218", 50, Guid.NewGuid(), Guid.NewGuid(), "OriginalDetector.v1", new(2026, 11, 4),
            [Fill(attempt, direction, 100, Start), Fill(attempt, direction, 102, Start.AddSeconds(1))],
            [Fill(Guid.NewGuid(), -direction, 110, Start.AddSeconds(2)), Fill(Guid.NewGuid(), -direction, 90, Start.AddSeconds(3))]);
    }
    [Theory]
    [InlineData(1)] [InlineData(-1)]
    public void Accepted_partial_and_final_fills_keep_weighted_prices_all_commissions_once_and_outcome_only_final(int direction)
    {
        var trade = Trade(direction);
        var partial = BacktestingResultExecutionAccounting.Capture(trade, Start.AddSeconds(2));
        Assert.Equal("101", partial.EntryPrice); Assert.Equal("110", partial.ExitPrice); Assert.Equal(2, partial.OpeningQuantity); Assert.Equal(1, partial.ClosingQuantity);
        Assert.Equal(direction * 450m, decimal.Parse(partial.GrossUsd!, CultureInfo.InvariantCulture)); Assert.Equal("3", partial.FeesUsd);
        Assert.Null(partial.FinalExitAtUtc); Assert.Null(partial.Outcome); Assert.Equal(Start, partial.FirstEntryAtUtc); Assert.Equal(Start.AddSeconds(1), partial.LastEntryAtUtc);
        var closed = BacktestingResultExecutionAccounting.Capture(trade, Start.AddSeconds(3));
        Assert.Equal("100", closed.ExitPrice); Assert.Equal(direction * -100m - 4, decimal.Parse(closed.NetUsd!, CultureInfo.InvariantCulture));
        Assert.Equal(direction > 0 ? "Loss" : "Win", closed.Outcome); Assert.Equal(Start.AddSeconds(3), closed.FinalExitAtUtc);
        Assert.Equal("Unavailable", closed.AtEntry!.Availability);
    }

    [Fact]
    public void Old_retained_fact_omits_new_null_property_and_position_filters_keep_partial_exposure_open()
    {
        var trade = Trade(); var json = JsonSerializer.Serialize(trade, BacktestingResultsDataReader.Json);
        Assert.DoesNotContain("executionContext", json, StringComparison.Ordinal);
        var hash = new string('a', 64); var scope = new BacktestingResultsScope(Guid.NewGuid(), 1, hash, hash, hash, hash, 101, 701, "",
            Start.AddSeconds(2), Start.AddSeconds(2), 1, "SyntheticAcceptedFillContractFixture", Start, Start.AddSeconds(2), false, new Dictionary<string, string>());
        var data = new BacktestingResultsData(1, scope, [new(new(2026, 11, 4), Start.AddMinutes(-1), Start.AddMinutes(10))], [trade], [], [], false);
        data = data with { Scope = scope with { Revision = BacktestingResultsDataReader.Revision(data) } };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, BacktestingResultsDataReader.Json);
        var restored = JsonSerializer.Deserialize<BacktestingResultsData>(bytes, BacktestingResultsDataReader.Json)!;
        Assert.Equal(bytes, JsonSerializer.SerializeToUtf8Bytes(restored, BacktestingResultsDataReader.Json));
        Assert.Equal(data.Scope.Revision, BacktestingResultsDataReader.Revision(restored));
        var partial = Assert.Single(BacktestingResultsDataReader.Positions(restored, "run", "open").Positions);
        Assert.Equal("PartiallyClosed", partial.Status); Assert.Equal(1, partial.OpenQuantity); Assert.NotNull(partial.ExecutionContext);
        Assert.Empty(BacktestingResultsDataReader.Positions(restored, "run", "closed").Positions);
    }

    [Fact]
    public void Current_canonical_monitor_details_are_not_leaked_to_an_earlier_selected_cutoff()
    {
        var trade = Trade() with { ExecutionContext = new() { CurrentStopPrice = "105", PositionObservedAtUtc = Start.AddSeconds(3), ExitReason = "PLAN.TARGET", ExitReasonAtUtc = Start.AddSeconds(3) } };
        var earlier = BacktestingResultExecutionAccounting.Capture(trade, Start.AddSeconds(2));
        Assert.Null(earlier.ExitReason); Assert.Null(earlier.CurrentStopPrice); Assert.Null(earlier.PositionObservedAtUtc);
        var current = BacktestingResultExecutionAccounting.Capture(trade, Start.AddSeconds(3));
        Assert.Equal("PLAN.TARGET", current.ExitReason); Assert.Equal("105", current.CurrentStopPrice);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("position")]
    [InlineData("decision")]
    [InlineData("monitor-fill")]
    public void Actual_accepted_trade_adapter_uses_frozen_dc_receipts_and_exact_canonical_monitor_binding(string change)
    {
        var (trade, position, workflow) = Canonical();
        if (change == "position") position = position with { Id = StrategyPositionId.Create(trade.Id with { TradeId = 2 }, trade.StrategyKind) };
        if (change == "decision") position = position with { DailyFuturesEntry = position.DailyFuturesEntry! with { EsDaily = position.DailyFuturesEntry.EsDaily! with { Decision = position.DailyFuturesEntry.EsDaily.Decision with { Id = Guid.NewGuid() } } } };
        if (change == "monitor-fill") position = position with { EsDailyMonitoring = position.EsDailyMonitoring! with { ExecutionId = Guid.NewGuid() } };
        if (change != "valid")
        { Assert.Throws<InvalidDataException>(() => ReplayResultsExecutionContext.Capture(trade, position, workflow, Start.AddMinutes(1))); return; }
        var actual = ReplayResultsExecutionContext.Capture(trade, position, workflow, Start.AddMinutes(1));
        Assert.Equal("Available", actual.AtDc!.Availability); Assert.Equal("6000", actual.AtDc.Ema20); Assert.Equal(851, actual.AtDc.EmaEventLogId);
        Assert.Equal("Unavailable", actual.AtEntry!.Availability); Assert.Null(actual.AtEntry.Ema20);
        Assert.Equal("PLAN.ES_DAILY.BULL_EXTENSION", actual.ExitReason); Assert.Equal("5995", actual.CurrentStopPrice);
        Assert.Equal(workflow.ToString("N"), actual.Evidence["openingWorkflowId"]);
        var original = trade.DailyFuturesEntry!.EsDaily!;
        Assert.Equal(original.Decision.DcIndicators.Ema20.ToString("G17", CultureInfo.InvariantCulture), actual.AtDc.Ema20);
        Assert.Equal(original.Decision.DcIndicators.PublishedNs / 100, (actual.AtDc.AvailableAtUtc!.Value - DateTimeOffset.UnixEpoch).Ticks);
    }

    [Fact]
    public void Frozen_dc_ema_state_distinguishes_strict_bullish_and_bearish_ordering()
    {
        var bullish = CaptureDc(value => value with { Ema20 = 6000, Ema50 = 5999, Ema200 = 5998 });
        var bearish = CaptureDc(value => value with { Ema20 = 5998, Ema50 = 5999, Ema200 = 6000 });
        Assert.Equal("StronglyBullish", bullish.Evidence["emaStateAtDc"]);
        Assert.Equal("StronglyBearish", bearish.Evidence["emaStateAtDc"]);
        Assert.Equal("Available", bullish.AtDc!.Availability);
        Assert.Equal("Unavailable", bullish.AtEntry!.Availability);
        Assert.Contains("authenticated frozen DC", bullish.Coverage["emaStateAtDc"], StringComparison.Ordinal);
    }

    [Fact]
    public void Frozen_dc_ema_state_reports_equal_and_mixed_orderings_as_range_bound()
    {
        foreach (var (fast, medium, slow) in new[] { (6000d, 6000d, 5998d), (6000d, 5998d, 5998d), (5998d, 6000d, 5999d), (6000d, 5998d, 5999d) })
        {
            var context = CaptureDc(value => value with { Ema20 = fast, Ema50 = medium, Ema200 = slow });
            Assert.Equal("Available", context.AtDc!.Availability);
            Assert.Equal("RangeBound", context.Evidence["emaStateAtDc"]);
        }
    }

    [Fact]
    public void Unqualified_dc_receipts_never_manufacture_an_ema_state()
    {
        foreach (var change in new Func<EsDailyIndicatorEvidence, EsDailyIndicatorEvidence>[]
        {
            value => value with { Ema20 = double.NaN }, value => value with { Ema50 = double.PositiveInfinity },
            value => value with { Ema200 = 0 }, value => value with { EmaEventLogId = 0 },
            value => value with { AtrEventLogId = 0 }, value => value with { PublishedNs = long.MaxValue }
        })
        {
            var context = CaptureDc(change);
            Assert.Equal("Unavailable", context.AtDc!.Availability);
            Assert.Equal("Unavailable", context.Evidence["emaStateAtDc"]);
            Assert.Contains("Unavailable", context.Coverage["emaStateAtDc"], StringComparison.Ordinal);
        }
    }

    static BacktestingResultExecutionContext CaptureDc(Func<EsDailyIndicatorEvidence, EsDailyIndicatorEvidence> change)
    {
        var (trade, position, workflow) = Canonical();
        var original = trade.DailyFuturesEntry!.EsDaily!;
        var evidence = original with { Decision = original.Decision with { DcIndicators = change(original.Decision.DcIndicators) } };
        var daily = trade.DailyFuturesEntry with { EsDaily = evidence };
        return ReplayResultsExecutionContext.Capture(trade with { DailyFuturesEntry = daily }, position with { DailyFuturesEntry = daily }, workflow, Start.AddMinutes(1));
    }

    [Fact]
    public void Application_grid_full_web_fixture_keeps_actual_contract_and_explicit_missing_entry_evidence()
    {
        var (accepted, canonical, workflow) = Canonical(); var opening = accepted.OriginalFills[0];
        var closing = opening with { ExecutionFillId = Guid.NewGuid(), ExecutionAttemptId = Guid.NewGuid(), SignedQuantity = -1,
            Price = 6009.75m, FilledAtUtc = Start.AddSeconds(15).UtcDateTime, ExternalExecutionId = "TypedClosingFillFixture" };
        accepted = accepted with { ClosingFills = [closing] }; canonical = canonical with { IsOpen = false, AsOfUtc = closing.FilledAtUtc };
        ResultFillFact Map(ExecutionFillEvidence fill) => new(fill.ExecutionFillId, fill.ExecutionAttemptId, fill.ComponentId, fill.TradeLegId, fill.ExternalExecutionId,
            fill.ContractId, fill.SignedQuantity, fill.Price, fill.Commission, new(fill.FilledAtUtc));
        var fact = new ResultTradeFact(canonical.Id.Format(), accepted.Id.Format(), accepted.ExecutionAttemptId, accepted.DailyFuturesEntry!.EsDaily!.Decision.Policy,
            "ES20261218", 50, accepted.DailyFuturesEntry.EsDaily.Decision.Id, workflow, accepted.DailyFuturesEntry.EsDaily.DetectorPolicy, new(2026, 11, 4), [Map(opening)], [Map(closing)])
        { ExecutionContext = ReplayResultsExecutionContext.Capture(accepted, canonical, workflow, Start.AddSeconds(15)) };
        var run = Guid.Parse("9ab76f94-0ca5-4e6f-aac4-99edaf246f17"); var hash = new string('a', 64); var cutoff = Start.AddSeconds(15);
        var scope = new BacktestingResultsScope(run, 1, hash, hash, hash, hash, 101, 701, "", cutoff, cutoff, 7,
            "SyntheticSerializationFixture_NotHistorical_NotActualLedger", Start, cutoff, true, new Dictionary<string, string> { ["fixture"] = "Typed accepted-source contract fixture; no actual historical execution claim." });
        var data = new BacktestingResultsData(1, scope, [new(new(2026, 11, 4), Start.AddMinutes(-3), Start.AddMinutes(30))], [fact],
            [new(1, 7, new(2026, 11, 4), cutoff, 375, 2, 50373, 50000)], [], true);
        data = data with { Scope = scope with { Revision = BacktestingResultsDataReader.Revision(data) } };
        BacktestingResultsDataReader.Validate(data, run, 1);
        var page = BacktestingResultsDataReader.Positions(data, "run"); var row = Assert.Single(page.Positions);
        Assert.Equal("Closed", row.Status); Assert.Equal("6002.25", row.ExecutionContext!.EntryPrice); Assert.Equal("6009.75", row.ExecutionContext.ExitPrice);
        Assert.Equal("373", row.ExecutionContext.NetUsd); Assert.Equal("Available", row.ExecutionContext.AtDc!.Availability); Assert.Equal("Unavailable", row.ExecutionContext.AtEntry!.Availability);
        Assert.Equal("StronglyBullish", row.ExecutionContext.Evidence["emaStateAtDc"]);
        var detail = BacktestingResultsDataReader.Detail(data, row.PositionId, "run"); Assert.Equal(2, detail.Fills.Length);
        if (Environment.GetEnvironmentVariable("IFM_APPLICATION_GRID_WIRE_FIXTURE_DIRECTORY") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            void Export(string name, object value) { using var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew); JsonSerializer.Serialize(file, value, BacktestingResultsDataReader.Json); }
            Export("position-page.json", page); Export("position-detail.json", detail); Export("index.json", BacktestingResultsDataReader.Index(data)); Export("source-data.json", data);
        }
    }

    internal static (EstablishedTradeDefinition Trade, StrategyPositionSnapshot Position, Guid Workflow) Canonical()
    {
        var id = new TradeEntityId(101, 701, 1, 1); var ns = (Start.UtcTicks - DateTime.UnixEpoch.Ticks) * 100; var epoch = Guid.NewGuid(); var attempt = Guid.NewGuid();
        var fill = new ExecutionFillEvidence { ExecutionFillId = Guid.NewGuid(), ExecutionAttemptId = attempt, ComponentId = Guid.NewGuid(), TradeLegId = Guid.NewGuid(),
            ContractId = "ES20261218", SignedQuantity = 1, Price = 6002.25m, Commission = 1, FilledAtUtc = Start.UtcDateTime, ExternalExecutionId = "TypedAcceptedFillFixture" };
        var evidence = new EsDailyEntryEvidence { DecisionEventLogId = 91, DecisionStreamVersion = 3, DecisionSourceEventId = Guid.NewGuid(), SourceEpoch = epoch,
            FlattenAtUtc = new(2026, 11, 4, 20, 55, 0, DateTimeKind.Utc),
            SessionId = new(Guid.NewGuid(), new(2026, 11, 4), "ES20261218", "RawTrades.v1"),
            Decision = new() { Id = Guid.NewGuid(), Policy = EsDailyPolicyIds.Morning, Accepted = true, TradeDirection = 1, DcNs = ns - 60_000_000_000, SignalNs = ns - 1_000_000_000,
                DcPrice = 6000, SignalPrice = 6002.5m, Threshold = 10, TrailDistance = 10, EntryFraction = .25m,
                DcIndicators = new() { EmaEventLogId = 851, AtrEventLogId = 1758, Ema20 = 6000, Ema50 = 5999, Ema200 = 5998, Atr14 = 10,
                    BarEndNs = ns - 120_000_000_000, PublishedNs = ns - 90_000_000_000 } } };
        var daily = new DailyFuturesEntryState { ValueDate = new(2026, 11, 4), EsDaily = evidence, Consumed = true };
        var trade = new EstablishedTradeDefinition { Id = id, StrategyKind = TradeStrategyKind.FuturesOutright, ExecutionAttemptId = attempt, SourceComponentId = fill.ComponentId,
            OriginalFills = [fill], DailyFuturesEntry = daily, Legs = [new() { TradeLegId = fill.TradeLegId, ContractId = fill.ContractId, SignedQuantity = 1, CashMultiplier = 50 }] };
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(id, trade.StrategyKind), StrategyKind = trade.StrategyKind, IsOpen = true, PositionSequence = 4, RouteGeneration = 2,
            DailyFuturesEntry = daily, AsOfUtc = Start.AddSeconds(1).UtcDateTime,
            EsDailyMonitoring = new() { DecisionId = evidence.Decision.Id, Policy = evidence.Decision.Policy, Contract = fill.ContractId, Date = evidence.SessionId.Date,
                ExecutionId = fill.ExecutionFillId, FillNs = ns, FillPrice = fill.Price, Direction = 1, SourceEpoch = epoch, TrailDistance = 10, Extreme = 6005, Stop = 5995,
                LastNs = ns + 1_000_000_000, ExitReason = "PLAN.ES_DAILY.BULL_EXTENSION", ExitNs = ns + 1_000_000_000, FlattenUtc = new(2026, 11, 4, 20, 55, 0, DateTimeKind.Utc) } };
        return (trade, position, Guid.NewGuid());
    }
}
