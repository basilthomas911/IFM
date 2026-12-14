using TomasAI.IFM.Application.Backtesting.Research.Runner;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
public sealed class ResearchChartSamplerTests
{
    [Fact] public void Intrasecond_extremes_and_last_value_survive_equal_timestamp_trades()
    {
        var chart = new ResearchChartSampler(64);
        chart.Observe(1000000000, 1, 6000, "ES20261218", 50000, 50000, 0);
        chart.Observe(1000000000, 2, 5990, "ES20261218", 50000, 49500, 500);
        chart.Observe(1500000000, 3, 6010, "ES20261218", 50000, 50500, 0);
        chart.Observe(1900000000, 4, 6001, "ES20261218", 50000, 50050, 450);
        var result = chart.Capture();
        Assert.Equal(new decimal[] { 6000, 5990, 6010, 6001 }, result.Prices.Select(x => x.Price));
        Assert.Equal(new decimal[] { 50000, 49500, 50500, 50050 }, result.Equities.Select(x => x.MarkedEquityUsd));
        Assert.Equal(new decimal?[] { 0, -500, 500, 50 }, result.Equities.Select(x => x.MarkedPnlUsd));
    }
    [Fact] public void Long_range_display_is_bounded_preserves_global_extremes_and_capture_is_read_only()
    {
        var chart = new ResearchChartSampler(64);
        for (var i = 1; i <= 10000; i++) chart.Observe(i * 1000000000L, i, i == 999 ? 1 : i == 1234 ? 20000 : 6000, "ES20261218", 50000, 50000, 0);
        var a = chart.Capture(); var b = chart.Capture();
        Assert.InRange(a.Prices.Length, 1, 64); Assert.Equal(a.Prices, b.Prices);
        Assert.Equal(1, a.Prices.Min(x => x.Price)); Assert.Equal(20000, a.Prices.Max(x => x.Price));
        Assert.Equal(1000000000L, a.Prices[0].TimeNs); Assert.Equal(10000 * 1000000000L, a.Prices[^1].TimeNs);
    }
}
