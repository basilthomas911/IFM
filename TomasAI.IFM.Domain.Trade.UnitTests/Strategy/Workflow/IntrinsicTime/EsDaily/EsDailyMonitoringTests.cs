using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyMonitoringTests
{
    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public void Missing_original_indicator_inputs_protect_actual_exposure_instead_of_suspending_the_price_journal(string policy)
    {
        var monitor = Start(policy);
        var unqualified = Frame(monitor, 11, 6000) with { SourceUnqualified = true };
        var protectedState = EsDailyMonitoring.Observe(monitor, unqualified);
        Assert.Equal("ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE", protectedState.ExitReason);
        Assert.Equal(unqualified.EventNs, protectedState.ExitNs);
        Assert.Equal(monitor.Stop, protectedState.Stop);
        Assert.Equal(unqualified.Ordinal, protectedState.LastOrdinal);
        Assert.Equal(unqualified.EventNs, protectedState.LastNs);
        Assert.Equal(unqualified.Price, protectedState.LastPrice);
        Assert.Equal(unqualified.Ordinal, protectedState.ExitOrdinal);
        Assert.Equal(64, protectedState.LastFrameHash.Length);
        Assert.Equal(protectedState, EsDailyMonitoring.Observe(protectedState, unqualified));
        Assert.Throws<InvalidDataException>(() => EsDailyMonitoring.Observe(protectedState, unqualified with { SourceUnqualified = false }));
        var continued = EsDailyMonitoring.Observe(protectedState, Frame(protectedState, 12, 6001));
        Assert.Equal(12, continued.LastOrdinal); Assert.Equal(protectedState.ExitOrdinal, continued.ExitOrdinal);
        Assert.Equal(protectedState.ExitReason, continued.ExitReason); Assert.Equal(protectedState.ExitNs, continued.ExitNs);
    }
    static readonly DateOnly Date = new(2026, 11, 2);
    static readonly Guid Epoch = Guid.NewGuid();
    static DateTime At(int hour, int minute = 0) => new(2026, 11, 2, hour + 5, minute, 0, DateTimeKind.Utc);
    static long Ns(DateTime utc) => (utc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    static EsDailyEntryEvidence Evidence(string policy) => new()
    {
        SessionId = new(Guid.NewGuid(), Date, "ES20261218", "RawWithInitialBarCalibration.v1"), SourceEpoch = Epoch,
        EntryWindowEndUtc = At(policy == EsDailyPolicyIds.Morning ? 11 : 15), FlattenAtUtc = At(15, 55),
        Decision = new() { Id = Guid.NewGuid(), Policy = policy, Accepted = true, TradeDirection = policy == EsDailyPolicyIds.Morning ? 1 : -1,
            WaveDirection = policy == EsDailyPolicyIds.BearExtension ? -1 : 1, Threshold = policy == EsDailyPolicyIds.BearExtension ? 15 : 10,
            TrailDistance = policy == EsDailyPolicyIds.BearExtension ? 15 : 10, SignalOrdinal = 10, SignalNs = Ns(At(policy == EsDailyPolicyIds.Morning ? 10 : 14)),
            SignalTarget = policy == EsDailyPolicyIds.Morning ? 6020.25m : policy == EsDailyPolicyIds.BullFade ? 5990.125m : null }
    };
    static EsDailyPositionMonitoring Start(string policy, decimal? target = null)
    {
        var evidence = Evidence(policy);
        if (target is not null) evidence = evidence with { Decision = evidence.Decision with { SignalTarget = target } };
        return EsDailyMonitoring.Start(evidence, Guid.NewGuid(), 6000,
            Ns(At(policy == EsDailyPolicyIds.Morning ? 10 : 14).AddSeconds(1)), 11, 20, true, At(15, 45));
    }
    static EsDailyMonitoringFrame Frame(EsDailyPositionMonitoring state, long ordinal, decimal price, bool extension = false)
        => new(Epoch, "ES20261218", Date, ordinal, state.FillNs + ordinal * 1_000_000, price, 1, extension, extension ? 1 : 0);

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public void All_policies_keep_a_full_frozen_threshold_trail_after_favorable_movement(string policy)
    {
        var state = Start(policy); var favorable = 6000 + state.Direction * 6;
        var advanced = EsDailyMonitoring.Observe(state, Frame(state, 11, favorable));
        Assert.Null(advanced.ExitReason); Assert.Equal(state.TrailDistance, state.Direction * (advanced.Extreme - advanced.Stop));
        var stopped = EsDailyMonitoring.Observe(advanced, Frame(advanced, 12, advanced.Stop));
        Assert.Equal("PLAN.ES_DAILY.TRAILING_STOP", stopped.ExitReason);
        var after = EsDailyMonitoring.Observe(stopped, Frame(stopped, 13, favorable));
        Assert.Equal(stopped.ExitReason, after.ExitReason); Assert.Equal(stopped.ExitOrdinal, after.ExitOrdinal);
        Assert.Equal(stopped.ExitNs, after.ExitNs);
    }

    [Fact]
    public void Bullish_fade_preserves_the_half_tick_logical_target_and_short_direction()
    {
        var state = Start(EsDailyPolicyIds.BullFade, 5995.125m);
        Assert.Equal(-1, state.Direction); Assert.Equal(5995.125m, state.Target);
        var before = EsDailyMonitoring.Observe(state, Frame(state, 11, 5995.25m)); Assert.Null(before.ExitReason);
        var target = EsDailyMonitoring.Observe(before, Frame(before, 12, 5995));
        Assert.Equal("PLAN.ES_DAILY.PRICE_TARGET", target.ExitReason);
    }

    [Fact]
    public void Bearish_target_is_seven_and_a_half_points_below_actual_fill()
    {
        var state = Start(EsDailyPolicyIds.BearExtension); Assert.Equal(5992.5m, state.Target);
        var hit = EsDailyMonitoring.Observe(state, Frame(state, 11, 5992.5m));
        Assert.Equal("PLAN.ES_DAILY.PRICE_TARGET", hit.ExitReason);
    }

    [Fact]
    public void Morning_native_extension_can_exit_on_the_fill_frame_and_stop_has_priority()
    {
        var state = Start(EsDailyPolicyIds.Morning);
        Assert.Equal("PLAN.ES_DAILY.NATIVE_EXTENSION", EsDailyMonitoring.Observe(state, Frame(state, 11, 6000, true)).ExitReason);
        var advanced = EsDailyMonitoring.Observe(state, Frame(state, 11, 6006));
        Assert.Equal("PLAN.ES_DAILY.TRAILING_STOP", EsDailyMonitoring.Observe(advanced, Frame(advanced, 12, advanced.Stop, true)).ExitReason);
    }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public void Clock_cutoff_and_source_gaps_protect_actual_exposure_without_releasing_capacity(string policy)
    {
        var state = Start(policy);
        Assert.Equal("PLAN.ES_DAILY.SESSION_FLATTEN", EsDailyMonitoring.OnClock(state, state.FlattenUtc).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", EsDailyMonitoring.Observe(state, Frame(state, 12, 6000)).ExitReason);
        var late = Evidence(policy);
        var filled = EsDailyMonitoring.Start(late, Guid.NewGuid(), 6000, Ns(late.EntryWindowEndUtc), 11, 20, true, At(15, 45));
        Assert.Equal("ENTRY.PROTECTION.LATE_FILL", filled.ExitReason);
    }

    [Fact]
    public void Checkpoint_round_trip_duplicates_and_conflicts_preserve_first_exit_authority()
    {
        var state = Start(EsDailyPolicyIds.Morning); var frame = Frame(state, 11, 6006);
        var observed = EsDailyMonitoring.Observe(state, frame);
        var restored = MessagePackSerializer.Deserialize<EsDailyPositionMonitoring>(MessagePackSerializer.Serialize(observed));
        Assert.Equal(observed, restored); Assert.Equal(restored, EsDailyMonitoring.Observe(restored, frame));
        Assert.Throws<InvalidDataException>(() => EsDailyMonitoring.Observe(restored, frame with { Size = 2 }));
        var entry = new DailyFuturesEntryState { EsDaily = Evidence(EsDailyPolicyIds.Morning) };
        var bytes = MessagePackSerializer.Serialize(entry); var copy = MessagePackSerializer.Deserialize<DailyFuturesEntryState>(bytes);
        Assert.NotNull(copy.EsDaily); Assert.Null(copy.Morning); Assert.Equal(bytes, MessagePackSerializer.Serialize(copy));
    }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning, 12, 45)]
    [InlineData(EsDailyPolicyIds.BullFade, 12, 45)]
    [InlineData(EsDailyPolicyIds.BearExtension, 12, 45)]
    [InlineData(EsDailyPolicyIds.Morning, 15, 55)]
    [InlineData(EsDailyPolicyIds.BullFade, 15, 55)]
    [InlineData(EsDailyPolicyIds.BearExtension, 15, 55)]
    public void No_tick_flatten_uses_the_frozen_policy_calendar_after_restart(string policy, int hour, int minute)
    {
        var evidence = Evidence(policy) with { FlattenAtUtc = At(hour, minute) };
        var position = new StrategyPositionSnapshot
        {
            Id = StrategyPositionId.Create(new(7, 101, 4, 1), TradeStrategyKind.FuturesOutright),
            IsOpen = true, StrategyKind = TradeStrategyKind.FuturesOutright, PositionSequence = 1,
            DailyFuturesEntry = EsDailyWorkflowEntry.Create(evidence, Guid.NewGuid())
        };
        Assert.Null(TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService.Create(position, evidence.FlattenAtUtc.AddTicks(-1)));
        var clock = TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService.Create(position, evidence.FlattenAtUtc);
        Assert.NotNull(clock);
        var restored = MessagePackSerializer.Deserialize<StrategyPositionSnapshot>(MessagePackSerializer.Serialize(position));
        Assert.Equal(clock.Id, TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService.Create(restored, evidence.FlattenAtUtc.AddMinutes(1))!.Id);
        Assert.Null(TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService.Create(restored with { IsOpen = false }, evidence.FlattenAtUtc));
    }
}
