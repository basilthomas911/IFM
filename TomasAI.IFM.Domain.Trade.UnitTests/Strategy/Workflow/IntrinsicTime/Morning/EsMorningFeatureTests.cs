using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

public sealed class EsMorningFeatureTests
{
    static readonly DateOnly Date = new(2026, 10, 1);
    static readonly long OpenNs = new DateTimeOffset(2026, 10, 1, 13, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
    static EsMorningSourceTrade T(long seq, decimal price, long size, long seconds) =>
        new(new Guid((int)seq, 0, 0, new byte[8]), seq, OpenNs + seconds * 1_000_000_000L, price, size);

    [Fact]
    public void Independent_path_and_size_weighted_vwap_example_matches_hand_calculation()
    {
        var f = new EsMorningFeatures("ES20261218", Date);
        f.Advance(T(1, 100, 2, 0));f.Arm();
        f.Advance(T(2, 102, 1, 20));f.Advance(T(3, 101, 1, 40));f.Advance(T(4, 103, 3, 60));
        var x = f.AtCrossing(10);
        Assert.Equal(Math.Log(61), x[0]!.Value, 12);Assert.Equal(.6, x[1]!.Value, 12);
        Assert.Equal(.1, x[2]!.Value, 12);Assert.Equal(0, x[3]);
        var vwap = (100d * 2 + 102 + 101 + 103 * 3) / 7;
        Assert.Equal((103 - vwap) / 10, x[4]!.Value, 12);
        Assert.Equal((vwap - 100) / 10, x[5]!.Value, 12);
        Assert.NotEqual((100d + 102 + 101 + 103) / 4, vwap);
    }

    [Fact]
    public void Restart_duplicate_and_future_append_preserve_causal_features()
    {
        var f = new EsMorningFeatures("ES20261218", Date);
        f.Advance(T(1, 100, 2, 0));f.Arm();f.Advance(T(2, 102, 1, 20));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(f.Snapshot());
        var restored = new EsMorningFeatures(JsonSerializer.Deserialize<EsMorningFeatureSnapshot>(bytes)!);
        Assert.False(restored.Advance(T(2, 102, 1, 20)));
        restored.Advance(T(3, 101, 3, 40));f.Advance(T(3, 101, 3, 40));
        Assert.Equal(f.AtCrossing(10), restored.AtCrossing(10));
        var before = f.AtCrossing(10);f.Advance(T(4, 110, 200, 50));
        Assert.Equal(before, restored.AtCrossing(10));
        restored.ExpireArm();Assert.Throws<InvalidOperationException>(() => restored.AtCrossing(10));
    }

    [Fact]
    public void Overnight_trades_do_not_enter_vwap_and_five_minute_lag_is_inclusive()
    {
        var f = new EsMorningFeatures("ES20261218", Date);
        f.Advance(T(1, 50, 100, -60));Assert.Throws<InvalidOperationException>(() => f.Arm());
        f.Advance(T(2, 100, 1, 0));f.Arm();f.Advance(T(3, 110, 1, 300));
        var x = f.AtCrossing(10);
        Assert.Equal(.5, x[4]!.Value, 12);Assert.Equal(.1, x[5]!.Value, 12);
        f.Advance(T(4, 110, 1, 301));
        Assert.Equal(3, f.Snapshot().Volume);
    }

    [Fact]
    public void Source_gaps_conflicting_duplicates_and_invalid_volume_do_not_advance_state()
    {
        var f = new EsMorningFeatures("ES20261218", Date);f.Advance(T(1, 100, 1, 0));f.Arm();
        foreach (var invalid in new[] { T(3, 101, 1, 1), T(1, 101, 1, 0), T(2, 101, 0, 1), T(2, 101.1m, 1, 1) })
            Assert.Throws<InvalidDataException>(() => f.Advance(invalid));
        Assert.Equal(1, f.Snapshot().Last!.Sequence);Assert.Equal(1, f.Snapshot().Volume);
    }

    [Fact]
    public void Starting_mid_RTH_cannot_silently_substitute_partial_VWAP_history()
    {
        var f = new EsMorningFeatures("ES20261218", Date);f.Advance(T(1, 100, 1, 300));
        Assert.Throws<InvalidOperationException>(() => f.Arm());
        Assert.False(f.Snapshot().RthPrefixVerified);
        var restored = new EsMorningFeatures(f.Snapshot());Assert.Throws<InvalidOperationException>(() => restored.Arm());
    }
}
