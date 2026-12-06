using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class EsDailyOriginalAsymmetricComputeTests
{
    const string Contract = "ES20261218";
    static readonly DateOnly Date = new(2026, 11, 5);
    static readonly DateTime At = new(2026, 11, 5, 14, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Original_downward_anchors_advance_before_overshoot_without_changing_symmetric_policy()
    {
        FuturesItiSignalV2ReadModel? original = null, symmetric = null;
        double? originalExtension = null, symmetricExtension = null;
        foreach (var price in new[] { 100d, 85, 82, 79, 76, 73, 70, 69.75, 67 })
        {
            if (EsDailyOriginalAsymmetricCompute.TryComputeCandidate(Contract, Date, At, price, 15, original, out var a))
            {
                original = a;
                if (a.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended) originalExtension ??= price;
            }
            if (FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, price, 15, symmetric, out var b))
            {
                symmetric = b;
                if (b.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended) symmetricExtension ??= price;
            }
            if (price == 82)
            {
                Assert.Equal(82, original!.TrendExtreme);
                Assert.Equal(85, symmetric!.TrendExtreme);
                Assert.Equal(IntrinsicTimeModeType.TrendExtremeChanged, original.IntrinsicTimeMode);
                Assert.Equal(IntrinsicTimeModeType.Trending, symmetric.IntrinsicTimeMode);
            }
        }
        Assert.Equal(67d, originalExtension);
        Assert.Equal(69.75d, symmetricExtension);
        Assert.Equal("ES.ITI.OriginalAsymmetric.v1", EsDailyOriginalAsymmetricCompute.Policy);
    }

    [Fact]
    public void Upward_path_retains_overshoot_gating_in_both_policies()
    {
        FuturesItiSignalV2ReadModel? original = null, symmetric = null;
        double? extension = null;
        foreach (var price in new[] { 100d, 85, 100, 103, 106, 109, 112, 115, 115.25 })
        {
            var a = EsDailyOriginalAsymmetricCompute.TryComputeCandidate(Contract, Date, At, price, 15, original, out var x);
            var b = FuturesItiSignalCompute.TryComputeCandidate(Contract, Date, At, price, 15, symmetric, out var y);
            Assert.Equal(a, b);
            if (!a) continue;
            original = x; symmetric = y;
            Assert.Equal(x, y);
            if (x.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended) extension ??= price;
        }
        Assert.Equal(115.25d, extension);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(17.41)]
    public void Restarted_checkpoint_replays_identically_and_threshold_changes_only_on_DC(double threshold)
    {
        FuturesItiSignalV2ReadModel? state = null, restored = null;
        var random = new Random(1931);
        double price = 6000;
        for (var i = 0; i < 2000; i++)
        {
            price += random.Next(-12, 13) * .25;
            var at = At.AddMilliseconds(i);
            var previous = state;
            var a = EsDailyOriginalAsymmetricCompute.TryComputeCandidate(Contract, Date, at, price, threshold, state, out var x);
            var b = EsDailyOriginalAsymmetricCompute.TryComputeCandidate(Contract, Date, at, price, threshold, restored, out var y);
            Assert.Equal(a, b);
            if (!a) continue;
            Assert.Equal(x, y);
            if (previous is not null && x.IntrinsicTimeMode != IntrinsicTimeModeType.TrendDirectionChanged)
                Assert.Equal(previous.Threshold, x.Threshold);
            state = x;
            restored = y with { };
        }
        Assert.NotNull(state);
    }
}
