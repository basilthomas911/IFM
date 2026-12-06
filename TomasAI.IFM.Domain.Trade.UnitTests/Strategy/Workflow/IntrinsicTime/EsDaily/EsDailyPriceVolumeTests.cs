using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyPriceVolumeTests
{
    const long Ns = 1_000_000_000;
    static EsDailyPriceVolumeState Dense(int count, Func<int, double>? price = null, Func<int, double>? volume = null)
    {
        EsDailyPriceVolumeState? state = null;
        for (var second = 1; second <= count; second++)
            state = EsDailyPriceVolume.Append(state, second * Ns, price?.Invoke(second) ?? 6000 + second * .25, volume?.Invoke(second) ?? 10);
        return state!;
    }

    [Fact]
    public void Linear_path_has_unit_activity_and_signed_efficiency_with_open_left_windows()
    {
        var state = Dense(1831);
        var up = EsDailyPriceVolume.Evaluate(state, 1831 * Ns, 1);
        Assert.True(up.Qualified); Assert.Equal(1, up.Activity); Assert.Equal(1, up.Efficiency);
        Assert.Equal(0, up.GapVolumeShare); Assert.Equal(1800, up.BaselineCoverageSeconds);
        Assert.Equal(-1, EsDailyPriceVolume.Evaluate(state, 1831 * Ns, -1).Efficiency);
        var changed = Dense(1831, volume: second => second == 1801 ? 100 : 10);
        var result = EsDailyPriceVolume.Evaluate(changed, 1831 * Ns, 1);
        Assert.Equal(1d / 1.005, result.Activity!.Value, 12); // The boundary bar belongs only to the baseline.
    }

    [Fact]
    public void Coverage_at_900_seconds_is_qualified_and_zero_price_variation_is_zero_efficiency()
    {
        var state = Dense(930, _ => 6000);
        Assert.False(EsDailyPriceVolume.Evaluate(Dense(929), 929 * Ns, 1).Qualified);
        var result = EsDailyPriceVolume.Evaluate(state, 930 * Ns, 1);
        Assert.True(result.Qualified); Assert.Equal(900, result.BaselineCoverageSeconds); Assert.Equal(0, result.Efficiency);
    }

    [Fact]
    public void Gap_volume_at_five_percent_passes_and_above_it_falls_back()
    {
        var state = Dense(1800);
        // An interval of exactly sixty seconds is not gap-associated.
        var exact = EsDailyPriceVolume.Append(state, 1860 * Ns, 6500, 10);
        Assert.True(EsDailyPriceVolume.Evaluate(exact, 1860 * Ns, 1).Qualified);
        var gap = EsDailyPriceVolume.Append(state, 1861 * Ns, 6500, 1);
        var pass = EsDailyPriceVolume.Append(gap, 1862 * Ns, 6500.25, 19);
        var fail = EsDailyPriceVolume.Append(gap, 1862 * Ns, 6500.25, 18);
        Assert.True(EsDailyPriceVolume.Evaluate(pass, 1862 * Ns, 1).Qualified);
        Assert.Equal(.05, EsDailyPriceVolume.Evaluate(pass, 1862 * Ns, 1).GapVolumeShare);
        Assert.False(EsDailyPriceVolume.Evaluate(fail, 1862 * Ns, 1).Qualified);
    }

    [Fact]
    public void Checkpoint_round_trip_retains_bounded_history_and_identical_calculations()
    {
        var state = Dense(5000);
        Assert.InRange(state.Bars.Length, 1830, 1831); Assert.Equal(Ns, state.FirstSourceEndNs);
        var restored = MessagePackSerializer.Deserialize<EsDailyPriceVolumeState>(MessagePackSerializer.Serialize(state));
        Assert.Equal(EsDailyPriceVolume.Evaluate(state, 5000 * Ns, 1), EsDailyPriceVolume.Evaluate(restored, 5000 * Ns, 1));
        Assert.Throws<ArgumentException>(() => EsDailyPriceVolume.Evaluate(state, 5000 * Ns - 1, 1));
        Assert.Throws<InvalidOperationException>(() => EsDailyPriceVolume.Append(state, 5000 * Ns, 6000, 1));
    }
}
