using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyMorningBearTests
{
    static readonly DateTime Open = new(2026, 12, 7, 14, 30, 0, DateTimeKind.Utc);
    static long Ns(DateTime at) => (at.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    static EsDailySourceFrame Frame(long ordinal, decimal price, double atr, bool bearish = true) => new(
        ordinal, Ns(Open.AddMinutes(ordinal - 1)), price, 10, new()
        {
            EmaEventId = Guid.NewGuid(), AtrEventId = Guid.NewGuid(),
            BarEndNs = Ns(Open.AddMinutes(-5)), PublishedNs = Ns(Open.AddMinutes(-4)),
            Ema20 = bearish ? 5990 : 6010, Ema50 = 6000, Ema200 = bearish ? 6010 : 5990, Atr14 = atr
        });

    static EsDailySessionDefinition Session(bool enabled = true) => new()
    {
        Id = new(Guid.NewGuid(), new(2026, 12, 7), "ES20261218", "RawWithInitialBarCalibration.v1"),
        Activation = new()
        {
            SourceEpoch = Guid.NewGuid(), RthOpenUtc = Open, FlattenUtc = Open.AddHours(6).AddMinutes(25),
            History = new(new(Guid.NewGuid(), "RawWithInitialBarCalibration.v1"), 0, [], []),
            Guard = new(), MorningBear = enabled ? new() : null
        }
    };

    [Theory]
    [InlineData(9.99, 20, false)]
    [InlineData(10, 5, true)]
    [InlineData(15, 5, true)]
    public void Signal_ATR_not_DC_ATR_controls_the_original_crossing(double signalAtr, double dcAtr, bool accepted)
    {
        var s = Session(); var detector = new EsDailyOriginalAsymmetricDetector();
        s = EsDailySessionCalculation.Observe(s, Frame(1, 6000, dcAtr), detector);
        s = EsDailySessionCalculation.Observe(s, Frame(2, 5985, dcAtr), detector);
        // EMA flips after DC: eligibility must still use the frozen bearish DC stack.
        s = EsDailySessionCalculation.Observe(s, Frame(3, 5977.5m, signalAtr, false), detector);
        var decision = Assert.Single(s.Decisions);
        Assert.Equal(EsDailyPolicyIds.MorningBear, decision.Policy);
        Assert.Equal(accepted, decision.Accepted);
        Assert.Equal(.5m, decision.EntryFraction); Assert.Equal(40m, decision.TrailDistance);
        Assert.Equal(signalAtr, decision.MorningBear!.SignalIndicators.Atr14);
        Assert.Equal(dcAtr, decision.DcIndicators.Atr14);
        Assert.True(decision.DcIndicators.Ema20 < decision.DcIndicators.Ema50);
        s = EsDailySessionCalculation.Observe(s, Frame(4, 5977, 30), detector);
        Assert.Single(s.Decisions); // Rejection cannot become a late entry on the same wave.
    }

    [Fact]
    public void Legacy_three_policy_activation_cannot_start_the_fourth_policy()
    {
        var s = Session(false); var detector = new EsDailyOriginalAsymmetricDetector();
        foreach (var f in new[] { Frame(1, 6000, 15), Frame(2, 5985, 15), Frame(3, 5977.5m, 15) })
            s = EsDailySessionCalculation.Observe(s, f, detector);
        Assert.Empty(s.Decisions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void New_short_cannot_bypass_shared_capacity_or_source_readiness(bool capacityBusy)
    {
        var detector = new EsDailyOriginalAsymmetricDetector(); var s = Session();
        var owner = Guid.NewGuid();
        s = EsDailySessionCalculation.Observe(s, Frame(1, 6000, 10), detector);
        s = EsDailySessionCalculation.Observe(s, Frame(2, 5985, 10), detector);
        if (capacityBusy) s = s with { CapacityDecisionId = owner };
        s = EsDailySessionCalculation.Observe(s, Frame(3, 5977.5m, 10), detector, entryAllowed: capacityBusy);
        var decision = Assert.Single(s.Decisions);
        Assert.False(decision.Accepted);
        Assert.Equal(capacityBusy ? "ES_DAILY.CAPACITY_BUSY" : "ES_DAILY.ENTRY_SOURCE_NOT_LIVE", decision.Reason);
        Assert.Equal(capacityBusy ? owner : (Guid?)null, s.CapacityDecisionId);
    }

    [Fact]
    public void Original_half_threshold_crossing_at_11am_cannot_open_a_morning_trade()
    {
        var detector = new EsDailyOriginalAsymmetricDetector(); var s = Session();
        s = EsDailySessionCalculation.Observe(s, Frame(1, 6000, 10), detector);
        s = EsDailySessionCalculation.Observe(s, Frame(2, 5985, 10), detector);
        s = EsDailySessionCalculation.Observe(s, Frame(3, 5977.5m, 10) with { EventNs = Ns(Open.AddMinutes(90)) }, detector);
        Assert.Empty(s.Decisions);
    }

    static EsDailyPositionMonitoring Monitor(decimal fill = 6000, decimal costs = 14.75m)
    {
        var evidence = new EsDailyEntryEvidence
        {
            SessionId = new(Guid.NewGuid(), new(2026, 12, 7), "ES20261218", "RawWithInitialBarCalibration.v1"),
            SourceEpoch = Guid.NewGuid(), EntryWindowEndUtc = Open.AddMinutes(90), FlattenAtUtc = Open.AddHours(6).AddMinutes(25),
            Decision = new()
            {
                Id = Guid.NewGuid(), Policy = EsDailyPolicyIds.MorningBear, Accepted = true, TradeDirection = -1,
                WaveDirection = -1, Threshold = 15, TrailDistance = 40, EntryFraction = .5m,
                SignalOrdinal = 10, SignalNs = Ns(Open), MorningBear = new(Frame(1, fill, 10).Indicators, new())
            }
        };
        return EsDailyMonitoring.Start(evidence, Guid.NewGuid(), fill, Ns(Open.AddSeconds(1)), 11, 40, true, Open.AddMinutes(90), costs);
    }

    static EsDailyMonitoringFrame Tick(EsDailyPositionMonitoring s, long ordinal, decimal price, bool extension = false)
        => new(s.SourceEpoch, s.Contract, s.Date, ordinal, s.FillNs + ordinal * 1_000_000, price, 1,
            BearExtension: extension, BearDirection: extension ? -1 : 0);

    // Independently recorded raw-tick research entries, favorable lows and drawdown exit prices.
    [Theory]
    [InlineData(5564.5, 5554.5, 5594.5)]
    [InlineData(4998, 4988.5, 5028.5)]
    [InlineData(5337.25, 5332, 5372)]
    [InlineData(5312.75, 5285, 5325)]
    [InlineData(5460, 5455.5, 5495.5)]
    [InlineData(6805.5, 6801.5, 6841.5)]
    [InlineData(6731.25, 6715.75, 6755.75)]
    [InlineData(7431.5, 7427.5, 7467.5)]
    [InlineData(7610.25, 7603, 7643)]
    [InlineData(7314.25, 7308, 7348)]
    [InlineData(7305.75, 7301.75, 7341.75)]
    [InlineData(7019.5, 7006, 7046)]
    public void Recorded_research_drawdown_exits_match_40_point_rebounds_after_restart(double entry, double low, double exit)
    {
        var s = Monitor((decimal)entry);
        s = EsDailyMonitoring.Observe(s, Tick(s, 11, (decimal)low));
        Assert.Null(s.ExitReason); Assert.Equal((decimal)exit, s.Stop);
        s = MessagePackSerializer.Deserialize<EsDailyPositionMonitoring>(MessagePackSerializer.Serialize(s));
        s = EsDailyMonitoring.Observe(s, Tick(s, 12, (decimal)exit - .25m)); Assert.Null(s.ExitReason);
        var frame = Tick(s, 13, (decimal)exit, true);
        s = EsDailyMonitoring.Observe(s, frame);
        Assert.Equal("PLAN.ES_DAILY.TRAILING_DRAWDOWN", s.ExitReason); // Stop wins a same-input extension.
        Assert.Equal(2000m, s.CashDrawdown!.PeakMarkedPnl - ((s.FillPrice - frame.Price) * 50m - s.CashDrawdown.OpeningCostsUsd));
        Assert.Equal(s, EsDailyMonitoring.Observe(s, frame));
        Assert.Throws<InvalidDataException>(() => EsDailyMonitoring.Observe(s, frame with { Price = frame.Price + .25m }));
    }

    [Fact]
    public void Initial_zero_peak_costs_gaps_native_extension_and_clock_keep_exact_cash_semantics()
    {
        var s = Monitor(); Assert.Equal(6039.705m, s.Stop); Assert.Equal(0m, s.CashDrawdown!.PeakMarkedPnl);
        Assert.Null(EsDailyMonitoring.Observe(s, Tick(s, 11, 6039.5m)).ExitReason);
        Assert.Equal("PLAN.ES_DAILY.TRAILING_DRAWDOWN", EsDailyMonitoring.Observe(s, Tick(s, 11, 6041)).ExitReason);
        Assert.Equal("PLAN.ES_DAILY.NATIVE_EXTENSION", EsDailyMonitoring.Observe(s, Tick(s, 11, 5999, true)).ExitReason);
        Assert.Equal("PLAN.ES_DAILY.SESSION_FLATTEN", EsDailyMonitoring.OnClock(s, s.FlattenUtc).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE", EsDailyMonitoring.Observe(s, Tick(s, 11, 6000) with { SourceUnqualified = true }).ExitReason);
        Assert.Equal("ENTRY.PROTECTION.HANDOFF_UNVERIFIED", EsDailyMonitoring.Observe(s, Tick(s, 12, 6000)).ExitReason);
        Assert.Throws<InvalidDataException>(() => EsDailyMonitoring.Validate(s with { CashDrawdown = s.CashDrawdown with { PeakMarkedPnl = 100 } }));
    }

    [Fact]
    public void Nullable_extensions_leave_legacy_parameter_decision_activation_and_monitor_wire_shapes_unchanged()
    {
        Shape(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBull), 16);
        Shape(new EsDailyEntryDecision(), 19);
        Shape(new EsDailySessionActivation(), 18);
        Shape(new EsDailyPositionMonitoring(), 21);
        Shape(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBear), 17);
        Shape(Monitor(), 22);
        static void Shape<T>(T value, int count)
        {
            var bytes = MessagePackSerializer.Serialize(value);
            var reader = new MessagePackReader(bytes); Assert.Equal(count, reader.ReadArrayHeader());
            Assert.Equal(bytes, MessagePackSerializer.Serialize(MessagePackSerializer.Deserialize<T>(bytes)));
        }
    }
}
