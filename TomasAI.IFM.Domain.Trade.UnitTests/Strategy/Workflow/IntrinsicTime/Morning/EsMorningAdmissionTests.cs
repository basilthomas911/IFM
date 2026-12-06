using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

public sealed class EsMorningAdmissionTests
{
    static readonly DateOnly Date = new(2026, 10, 1);
    static readonly DateTime Open = new(2026, 10, 1, 13, 30, 0, DateTimeKind.Utc);
    static readonly long OpenNs = (Open.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    static EsMorningRiskModel Model()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "EsMorning", "2026-10-risk-model.json"));
        return EsMorningRiskModel.Read(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    static EsMorningAdmissionFrame F(long sequence, int seconds, decimal price, EsMorningNativeEvent e = EsMorningNativeEvent.None,
        int sign = 1, decimal threshold = 10, decimal target = 110.25m)
    {
        var at = Open.AddSeconds(seconds);var end = EsMorningPolicy.AvailableBarEnd(at);
        var i = sign > 0 ? new EsMorningIndicators(end, end.AddSeconds(1), 101, 100, 99, 8)
            : new EsMorningIndicators(end, end.AddSeconds(1), 99, 100, 101, null);
        return new(new(new Guid((int)sequence, 0, 0, new byte[8]), sequence, OpenNs + seconds * 1_000_000_000L, price, 2), e, sign, threshold, target, i);
    }

    static EsMorningAdmission Bull()
    {
        var a = new EsMorningAdmission(EsMorningCandidate.Bullish, "ES20261218", Date);
        var first = F(1, 0, 110, EsMorningNativeEvent.Bootstrap);
        Assert.Null(a.Observe(first with { Trade = first.Trade with { Size = 200 } }, Model(), false));
        Assert.Null(a.Observe(F(2, 1, 100, EsMorningNativeEvent.DirectionChange), Model(), false));
        return a;
    }

    [Fact]
    public void Bullish_first_crossing_uses_real_frozen_model_and_DC_regime_not_later_EMAs()
    {
        var a = Bull();var crossing = F(3, 2, 102.5m) with { Indicators = F(3, 2, 102.5m, sign: -1).Indicators };
        var decision = a.Observe(crossing, Model(), false);
        Assert.NotNull(decision);Assert.Equal(EsMorningPolicy.Bullish, decision.PolicyId);
        Assert.NotNull(decision.Score);Assert.Equal(6, decision.Features.Length);Assert.True(decision.Accepted);
        Assert.Equal(101, decision.Arm.Indicators.Ema20);Assert.Equal(100, decision.Arm.DcPrice);
        Assert.Same(decision, a.Observe(crossing, null, true));
        Assert.Null(a.Observe(F(4, 3, 103), Model(), false));
    }

    [Fact]
    public void Bearish_half_threshold_crossing_needs_neither_bullish_model_nor_ATR_or_VWAP_prefix()
    {
        var a = new EsMorningAdmission(EsMorningCandidate.Bearish, "ES20261218", Date);
        a.Observe(F(1, 20, 100, EsMorningNativeEvent.Bootstrap, threshold: 15), null, false);
        a.Observe(F(2, 21, 85, EsMorningNativeEvent.DirectionChange, -1, 15, 69.75m), null, false);
        Assert.Null(a.Observe(F(3, 22, 77.75m, sign: -1, threshold: 15, target: 69.75m), null, false));
        var decision = a.Observe(F(4, 23, 77.5m, sign: -1, threshold: 15, target: 69.75m), null, false);
        Assert.True(decision!.Accepted);Assert.Null(decision.Score);Assert.Empty(decision.Features);
        Assert.Equal(15, decision.Arm.Threshold);Assert.Equal(EsMorningPolicy.Bearish, decision.PolicyId);
    }

    [Theory]
    [InlineData(EsMorningNativeEvent.DirectionChange, -1)]
    [InlineData(EsMorningNativeEvent.Extension, 1)]
    public void New_opposite_DC_or_matching_extension_expires_unfilled_arm_before_crossing(EsMorningNativeEvent e, int sign)
    {
        var a = Bull();Assert.Null(a.Observe(F(3, 2, 102.5m, e, sign), Model(), false));
        Assert.Null(a.Snapshot().Arm);Assert.Null(a.Observe(F(4, 3, 105), Model(), false));
    }

    [Fact]
    public void Overnight_and_bootstrap_DCs_never_carry_into_morning_entries()
    {
        var a = new EsMorningAdmission(EsMorningCandidate.Bullish, "ES20261218", Date);
        a.Observe(F(1, -1, 100, EsMorningNativeEvent.DirectionChange), Model(), false);
        Assert.Null(a.Observe(F(2, 0, 103), Model(), false));
        Assert.Null(a.Observe(F(3, 1, 103, EsMorningNativeEvent.Bootstrap), Model(), false));
        Assert.Null(a.Snapshot().Arm);
    }

    [Theory]
    [InlineData(true, false, "ENTRY.PORTFOLIO_BUSY")]
    [InlineData(false, true, "ENTRY.MODEL_UNAVAILABLE")]
    public void First_crossing_rejection_is_terminal_for_that_wave(bool busy, bool missing, string reason)
    {
        var a = Bull();var result = a.Observe(F(3, 2, 102.5m), missing ? null : Model(), busy);
        Assert.False(result!.Accepted);Assert.Equal(reason, result.Reason);
        Assert.Null(a.Observe(F(4, 3, 103), Model(), false));Assert.True(a.Snapshot().Arm!.Consumed);
    }

    [Fact]
    public void Crossing_on_extension_or_at_target_does_not_enter_and_11am_expires_arm()
    {
        var a = Bull();Assert.Null(a.Observe(F(3, 2, 111, EsMorningNativeEvent.Extension), Model(), false));
        a = Bull();var target = a.Observe(F(3, 2, 111), Model(), false);
        Assert.Equal("ENTRY.TARGET_INVALID", target!.Reason);Assert.False(target.Accepted);
        a = Bull();Assert.Null(a.Observe(F(3, 5400, 103), Model(), false));Assert.Null(a.Snapshot().Arm);
    }

    [Fact]
    public void Delayed_indicator_publication_and_wrong_bar_boundary_cannot_arm()
    {
        var a = new EsMorningAdmission(EsMorningCandidate.Bearish, "ES20261218", Date);
        var dc = F(1, 301, 85, EsMorningNativeEvent.DirectionChange, -1, 15, 69.75m);
        dc = dc with { Indicators = dc.Indicators! with { PublishedAtUtc = Open.AddSeconds(302) } };
        Assert.Null(a.Observe(dc, null, false));Assert.Null(a.Snapshot().Arm);
        var next = F(2, 302, 84, EsMorningNativeEvent.DirectionChange, -1, 15, 68.75m);
        next = next with { Indicators = next.Indicators! with { BarEndUtc = next.Indicators.BarEndUtc.AddMinutes(-5) } };
        Assert.Null(a.Observe(next, null, false));Assert.Null(a.Snapshot().Arm);
    }

    [Fact]
    public void Restore_preserves_first_crossing_and_rejects_changed_source_payload()
    {
        var a = Bull();var json = JsonSerializer.Serialize(a.Snapshot());
        var restored = new EsMorningAdmission(JsonSerializer.Deserialize<EsMorningAdmissionSnapshot>(json)!);
        var crossing = F(3, 2, 102.5m);
        var expected = a.Observe(crossing, Model(), false)!;var actual = restored.Observe(crossing, Model(), false)!;
        Assert.Equal(expected.Accepted, actual.Accepted);Assert.Equal(expected.Arm, actual.Arm);
        Assert.Equal(expected.Score, actual.Score);Assert.Equal(expected.Features.ToArray(), actual.Features.ToArray());
        Assert.Throws<InvalidDataException>(() => restored.Observe(crossing with { ProjectedTarget = 111 }, Model(), false));
    }
}
