using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;
using Xunit;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class EsMorningNativeDetectorTests
{
    const string Contract = "ES20261218";
    static readonly DateOnly Date = new(2026, 10, 1);
    static readonly DateTime At = new(2026, 10, 1, 13, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Missing_ATR_is_a_persisted_continuity_failure_and_does_not_affect_fixed_fifteen_stream()
    {
        var bull = new EsMorningDetectorStream(EsMorningDetectorKind.AtrFloor10, Contract, Date);
        var bear = new EsMorningDetectorStream(EsMorningDetectorKind.Fixed15, Contract, Date);
        var ns = (At.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var id = Guid.NewGuid();
        Assert.Equal("ITI.CANDIDATE.ATR_UNAVAILABLE", bull.Advance(1, id, ns, 100, null).UnavailableReason);
        Assert.Null(bear.Advance(1, id, ns, 100, null).UnavailableReason);
        bull = new EsMorningDetectorStream(bull.Snapshot());
        var atr = new DailyItiAtrThreshold(Contract, 8, At.AddSeconds(-1), At, 1);
        Assert.Equal("ITI.CANDIDATE.ATR_HISTORY_UNVERIFIED", bull.Advance(2, Guid.NewGuid(), ns + 100, 90, atr).UnavailableReason);
        Assert.Null(bear.Advance(2, Guid.NewGuid(), ns + 100, 85, null).UnavailableReason);
        Assert.Null(bull.Snapshot().Native);Assert.NotNull(bear.Snapshot().Native);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(17.41)]
    public void Explicit_candidate_threshold_preserves_native_events_without_fabricating_ATR(double threshold)
    {
        FuturesItiSignalV2ReadModel? legacy = null, candidate = null;
        var random = new Random(1931);double price = 5000;
        var published = 0;
        for (var i = 0; i < 2000; i++)
        {
            price += random.Next(-12, 13) * .25;
            var time = At.AddMilliseconds(i * 100);
            var reference = new GenerateFuturesItiSignalCommand(Contract, Date, TimeFrameType.Daily, time, price, 0)
            { RequireDailyAtr = true, DailyAtr = new(Contract, threshold, At.AddMinutes(-1), At.AddSeconds(-1), 1) };
            var a = FuturesItiSignalCompute.TryCompute(reference, legacy, out var x);
            var b = FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, time, price, threshold, candidate, out var y);
            Assert.Equal(a, b);
            if (!a) continue;
            Assert.Equal(x.IntrinsicTimeMode, y.IntrinsicTimeMode);
            Assert.Equal(x.IntrinsicTimeTrend, y.IntrinsicTimeTrend);
            Assert.Equal(x.Threshold, y.Threshold);Assert.Equal(x.TrendExtreme, y.TrendExtreme);
            Assert.Equal(x.UpTrendTrigger, y.UpTrendTrigger);Assert.Equal(x.DownTrendTrigger, y.DownTrendTrigger);
            Assert.Equal(x.BandLevel, y.BandLevel);Assert.Null(y.DailyAtr);
            legacy = x; candidate = y;published++;
        }
        Assert.True(published > 100);
    }

    [Fact]
    public void Two_independent_threshold_streams_have_distinct_DCs_and_extension_targets()
    {
        FuturesItiSignalV2ReadModel? ten = null, fifteen = null;
        foreach (var price in new[] { 100d, 90d })
        {
            if (FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, price, 10, ten, out var a)) ten = a;
            if (FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, price, 15, fifteen, out var b)) fifteen = b;
        }
        Assert.Equal(IntrinsicTimeTrendType.DownTrend, ten!.IntrinsicTimeTrend);
        Assert.Equal(IntrinsicTimeTrendType.UpTrend, fifteen!.IntrinsicTimeTrend);
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, 85, 15, fifteen, out var down));
        Assert.Equal(IntrinsicTimeTrendType.DownTrend, down.IntrinsicTimeTrend);
        Assert.Equal(15, down.Threshold);
        var target = FuturesItiSignalCompute.ProjectCandidateExtension(down, At, 77.5m);
        Assert.NotNull(target);
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, (double)target.Value, 15, down, out var extension));
        Assert.Equal(IntrinsicTimeModeType.TrendOvershootExtended, extension.IntrinsicTimeMode);
        Assert.Null(down.DailyAtr);Assert.Equal(85, down.IntrinsicPrice);
    }

    [Fact]
    public void Threshold_is_locked_between_DCs_and_new_ATR_only_applies_at_the_next_DC()
    {
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, 100, 10, null, out var initial));
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, 102.5, 20, initial, out var trending));
        Assert.Equal(10, trending.Threshold);
        Assert.True(FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, 90, 20, trending, out var dc));
        Assert.Equal(IntrinsicTimeModeType.TrendDirectionChanged, dc.IntrinsicTimeMode);Assert.Equal(20, dc.Threshold);
    }

    [Fact]
    public void Independent_stream_identity_and_checkpoint_survive_restart_without_ATR_fabrication()
    {
        var a = new EsMorningDetectorStream(EsMorningDetectorKind.AtrFloor10, Contract, Date);
        var b = new EsMorningDetectorStream(EsMorningDetectorKind.Fixed15, Contract, Date);
        Assert.NotEqual(a.StreamId, b.StreamId);
        var ns = (At.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var id = Guid.NewGuid();var raw = new DailyItiAtrThreshold(Contract, 8, At.AddMinutes(-1), At.AddSeconds(-1), 1);
        Assert.True(a.Advance(1, id, ns, 100, raw).Bootstrap);
        Assert.True(b.Advance(1, id, ns, 100, null).Bootstrap);
        var json = System.Text.Json.JsonSerializer.Serialize(b.Snapshot());
        var restored = new EsMorningDetectorStream(System.Text.Json.JsonSerializer.Deserialize<EsMorningDetectorCheckpoint>(json)!);
        Assert.False(restored.Advance(1, id, ns, 100, null).Published);
        var dc = restored.Advance(2, Guid.NewGuid(), ns + 100, 85, null);
        Assert.True(dc.Published);Assert.False(dc.Bootstrap);Assert.Equal(15, dc.Native!.Threshold);
        Assert.Null(dc.Native.DailyAtr);Assert.Equal(b.StreamId, restored.StreamId);
        Assert.Throws<InvalidDataException>(() => restored.Advance(4, Guid.NewGuid(), ns + 200, 84, null));
        Assert.Equal(2, restored.Snapshot().Sequence);
    }
}
