using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class DetectorSymmetryTests
{
    static readonly DateTime At = new(2026, 11, 5, 14, 30, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Partial_progress_retains_dc_extreme_and_reversal_until_overshoot(int sign)
    {
        var state = Start(sign);
        state = Next(state, 100 + sign * 6);
        Assert.Equal(IntrinsicTimeModeType.Trending, state.IntrinsicTimeMode);
        Assert.Equal(100, state.TrendExtreme);
        Assert.Equal(100, state.TrendReversal);
        Assert.Equal(sign > 0 ? 85 : 100, state.DownTrendTrigger);
        Assert.Equal(sign > 0 ? 100 : 115, state.UpTrendTrigger);
        var restored = MessagePackSerializer.Deserialize<FuturesItiSignalV2ReadModel>(MessagePackSerializer.Serialize(state));
        state = Next(restored, 100 - sign * 10);
        Assert.Equal(sign > 0 ? IntrinsicTimeTrendType.UpTrend : IntrinsicTimeTrendType.DownTrend, state.IntrinsicTimeTrend);
        Assert.Equal(100, state.TrendPrice);
        state = Next(state, 100 - sign * 15);
        Assert.Equal(IntrinsicTimeModeType.TrendDirectionChanged, state.IntrinsicTimeMode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void First_extension_on_quarter_point_path_is_strictly_one_tick_beyond_threshold(int sign)
    {
        var state = Start(sign);
        for (var tick = 1; tick <= 61; tick++)
        {
            var price = 100 + sign * tick * .25;
            if (FuturesItiSignalCompute.TryComputeCandidate("ES20261218", new(2026, 11, 5), At.AddSeconds(tick + 10), price, 15, state, out var next)) state = next;
            if (tick < 61) Assert.NotEqual(IntrinsicTimeModeType.TrendOvershootExtended, state.IntrinsicTimeMode);
        }
        Assert.Equal(IntrinsicTimeModeType.TrendOvershootExtended, state.IntrinsicTimeMode);
        Assert.Equal(15.25, Math.Abs(state.IntrinsicPrice - 100));
    }

    [Fact]
    public void Mirrored_path_has_identical_publications_modes_groups_and_geometry()
    {
        var up = Start(1);var down = Start(-1);
        var groupOffset = up.IntrinsicTimeGroupId - down.IntrinsicTimeGroupId;
        double[] moves = [1, 3, 6, 2, -10, 0, 12, 15, 15.25, 18.25, 15.25, 12, 19, 16, 4, 1, -4];
        for (var i = 0; i < moves.Length; i++)
        {
            var a = FuturesItiSignalCompute.TryComputeCandidate("ES20261218", new(2026, 11, 5), At.AddSeconds(i + 10), 100 + moves[i], 15, up, out var nextUp);
            var b = FuturesItiSignalCompute.TryComputeCandidate("ES20261218", new(2026, 11, 5), At.AddSeconds(i + 10), 100 - moves[i], 15, down, out var nextDown);
            Assert.Equal(a, b);
            if (!a) continue;
            up = nextUp;down = nextDown;
            Assert.Equal(up.IntrinsicTimeMode, down.IntrinsicTimeMode);
            Assert.Equal(groupOffset, up.IntrinsicTimeGroupId - down.IntrinsicTimeGroupId);
            Assert.Equal(up.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend, down.IntrinsicTimeTrend == IntrinsicTimeTrendType.DownTrend);
            Assert.Equal(200, up.TrendPrice + down.TrendPrice, 9);
            Assert.Equal(200, up.TrendExtreme + down.TrendExtreme, 9);
            Assert.Equal(200, up.TrendReversal + down.TrendReversal, 9);
            Assert.Equal(200, up.DownTrendTrigger + down.UpTrendTrigger, 9);
            Assert.Equal(up.BandLevel, down.BandLevel, 9);
            Assert.Equal(up.ReversalLevel, down.ReversalLevel, 9);
        }
    }

    static FuturesItiSignalV2ReadModel Start(int sign)
    {
        FuturesItiSignalV2ReadModel? state = null;
        foreach (var price in sign > 0 ? new[] { 100d, 85, 100 } : new[] { 115d, 100 }) state = Next(state, price);
        return state!;
    }

    static FuturesItiSignalV2ReadModel Next(FuturesItiSignalV2ReadModel? state, double price)
    {
        var at = state is null ? At : state.IntrinsicTime.AddSeconds(1);
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate("ES20261218", new(2026, 11, 5), at, price, 15, state, out var next));
        return next;
    }
}
