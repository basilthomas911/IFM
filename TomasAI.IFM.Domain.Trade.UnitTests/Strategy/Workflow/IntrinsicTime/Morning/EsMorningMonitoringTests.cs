using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;
using TomasAI.IFM.Domain.Trade.Futures.Position.Plan.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;
using TomasAI.IFM.Tests.Support;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

/// <summary>Calculation and contract tests; these do not substitute for emulator lifecycle qualification.</summary>
public sealed class EsMorningMonitoringTests
{
    static readonly DateTime At = new(2026, 10, 1, 14, 0, 0, DateTimeKind.Utc);
    static readonly DateOnly Day = new(2026, 10, 1);
    static long Ns(DateTime time) => checked((time.Ticks - DateTime.UnixEpoch.Ticks) * 100);
    static DailyFuturesEntryState Entry(int sign) => new()
    {
        Policy = sign > 0 ? EsMorningPolicy.Bullish : EsMorningPolicy.Bearish,
        ContractId = DailyAtrFuturesScenario.Contract, ValueDate = Day, DcTriggerId = Guid.NewGuid(),
        DcAtUtc = At.AddSeconds(-20), DcPrice = sign > 0 ? 100 : 110, Threshold = sign > 0 ? 10 : 15,
        Morning = new() { DetectorStreamId = $"ES.{sign}.v1", ProjectedExtension = sign > 0 ? 115 : 90,
            FlattenAtUtc = At.Date.AddHours(19).AddMinutes(55), CalendarVersion = "fixture-calendar-v1" }
    };
    static EsMorningPositionMonitoring Start(int sign) => EsMorningMonitoring.Start(Entry(sign), Guid.NewGuid(),
        sign > 0 ? 102.5m : 102.5m, Ns(At), 30, 20, true, At.AddMinutes(1));
    static EsMorningMonitoringFrame Frame(int sign, long ordinal, decimal price, bool extension = false) => new(
        new(Guid.NewGuid(), ordinal, Ns(At.AddSeconds(ordinal - 30)), price, 2), DailyAtrFuturesScenario.Contract,
        Day, extension, extension ? sign : 0, extension ? $"ES.{sign}.v1" : null);

    [Theory]
    [InlineData(1, 10)]
    [InlineData(-1, 12.5)]
    public void Fill_anchors_fixed_distance_and_survives_MessagePack(int sign, double expectedDistance)
    {
        var state = Start(sign);
        Assert.Equal((decimal)expectedDistance, state.TrailDistance);
        var restored = MessagePackSerializer.Deserialize<EsMorningPositionMonitoring>(MessagePackSerializer.Serialize(state));
        Assert.Equal(state, restored);
        Assert.Equal(102.5m - sign * (decimal)expectedDistance, state.StopPrice);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Normal_extension_stop_and_clock_have_exact_reasons(int sign)
    {
        var state = Start(sign);
        var extension = EsMorningMonitoring.Observe(state, Frame(sign, 30, 102.5m, true));
        Assert.Equal("PLAN.MORNING.NATIVE_EXTENSION", extension.ExitReason); // Fill-frame extension is eligible.
        var advanced = EsMorningMonitoring.Observe(state, Frame(sign, 30, 102.5m + sign * 5));
        Assert.Null(advanced.ExitReason);
        Assert.Equal(102.5m + sign * 5, advanced.ExtremePrice);
        var stopped = EsMorningMonitoring.Observe(advanced, Frame(sign, 31, advanced.StopPrice, true));
        Assert.Equal("PLAN.FUTURES.TRAILING_STOP", stopped.ExitReason);
        var flatten = EsMorningMonitoring.OnClock(state, state.FlattenAtUtc);
        Assert.Equal("PLAN.MORNING.SESSION_FLATTEN", flatten.ExitReason);
        Assert.Equal(29, flatten.LastOrdinal); // A calendar event does not invent a trade observation.
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Handoff_replays_extreme_then_retracement_and_preserves_first_exit_after_restart(int sign)
    {
        var first = Frame(sign, 30, 102.5m + sign * 8);
        var extreme = EsMorningMonitoring.Observe(Start(sign), first);
        var restored = MessagePackSerializer.Deserialize<EsMorningPositionMonitoring>(MessagePackSerializer.Serialize(extreme));
        Assert.Equal(extreme, EsMorningMonitoring.Observe(restored, first));
        var stop = EsMorningMonitoring.Observe(restored, Frame(sign, 31, restored.StopPrice));
        var recovery = EsMorningMonitoring.Observe(stop, Frame(sign, 32, 102.5m + sign * 15, true));
        Assert.Equal(stop.ExitReason, recovery.ExitReason);
        Assert.Equal(stop.ExitOrdinal, recovery.ExitOrdinal);
        Assert.Equal(stop.StopPrice, recovery.StopPrice);
        Assert.Equal(stop.ExtremePrice, recovery.ExtremePrice);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Wrong_detector_direction_contract_or_source_gap_cannot_create_normal_extension(int sign)
    {
        var frame = Frame(sign, 30, 102.5m, true);
        Assert.Null(EsMorningMonitoring.Observe(Start(sign), frame with { ExtensionStreamId = "other" }).ExitReason);
        Assert.Null(EsMorningMonitoring.Observe(Start(sign), frame with { ExtensionDirection = -sign }).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", EsMorningMonitoring.Observe(Start(sign),
            frame with { ContractId = "NQ" }).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", EsMorningMonitoring.Observe(Start(sign),
            frame with { Trade = frame.Trade with { Sequence = 31 } }).ExitReason);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Changed_duplicate_source_payload_is_rejected(int sign)
    {
        var frame = Frame(sign, 30, 102.5m);
        var state = EsMorningMonitoring.Observe(Start(sign), frame);
        Assert.Throws<InvalidDataException>(() => EsMorningMonitoring.Observe(state, frame with { Trade = frame.Trade with { Size = 3 } }));
        Assert.Throws<InvalidDataException>(() => EsMorningMonitoring.Observe(state, frame with { IsExtension = true }));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Late_target_passed_risk_exceeded_or_unverified_fill_is_retained_for_protective_close(int sign)
    {
        var e = Entry(sign);
        EsMorningPositionMonitoring Fill(decimal price, long ns, decimal risk = 20, bool anchor = true,
            DateTime? authorization = null) => EsMorningMonitoring.Start(e, Guid.NewGuid(), price, ns, 30,
                risk, anchor, authorization ?? At.AddHours(2));
        Assert.Equal("ENTRY.PROTECTION.LATE_FILL", Fill(102.5m, Ns(At.Date.AddHours(15))).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.LATE_FILL", Fill(102.5m, Ns(At), authorization: At).ExitReason);
        var target = Fill(e.Morning!.ProjectedExtension, Ns(At));
        Assert.Equal("ENTRY.PROTECTION.TARGET_PASSED", target.ExitReason);
        Assert.Equal(0, target.TrailDistance);
        EsMorningMonitoring.Validate(target); // Invalid geometry must not discard actual exposure or throw during closing.
        Assert.Equal("ENTRY.PROTECTION.RISK_EXCEEDED", Fill(102.5m, Ns(At), 1).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", Fill(102.5m, Ns(At), anchor: false).ExitReason);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Trade_plan_uses_frozen_monitor_and_does_not_tighten_or_apply_legacy_profit_target(int sign)
    {
        var state = EsMorningMonitoring.Observe(Start(sign), Frame(sign, 30, 102.5m + sign * 8));
        var position = DailyAtrFuturesScenario.Position(sign) with
        {
            DailyFuturesEntry = Entry(sign), MorningMonitoring = state, ValueDate = Day,
            AsOfUtc = At, UnrealizedPnl = 10000,
            Legs = [DailyAtrFuturesScenario.Position(sign).Legs[0] with { OpeningPrice = 102.5m,
                CurrentPrice = state.ExtremePrice, LastPriceAtUtc = At }]
        };
        var plan = new FuturesTradePlanAlgorithm().Calculate(position, new() { ProfitTarget = 1 }, null, Day, At).Snapshot;
        Assert.False(plan.RequiresExit);Assert.False(plan.FuturesTrailTightened);
        Assert.Equal(state.StopPrice, plan.FuturesStopPrice);
        var protective = new FuturesTradePlanAlgorithm().Calculate(position with { MorningMonitoring = null }, new(), null, Day, At).Snapshot;
        Assert.True(protective.RequiresExit);Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", protective.ReasonCode);
        var invalidTarget = EsMorningMonitoring.Start(Entry(sign), Guid.NewGuid(), Entry(sign).Morning!.ProjectedExtension,
            Ns(At), 30, 20, true, At.AddMinutes(1));
        var close = new FuturesTradePlanAlgorithm().Calculate(position with { MorningMonitoring = invalidTarget }, new(), null, Day, At).Snapshot;
        Assert.True(close.RequiresExit);Assert.Equal("ENTRY.PROTECTION.TARGET_PASSED", close.ReasonCode);
        var corrupt = new FuturesTradePlanAlgorithm().Calculate(position with { MorningMonitoring = state with { PolicyId = "corrupt" } }, new(), null, Day, At).Snapshot;
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", corrupt.ReasonCode);
    }
}
