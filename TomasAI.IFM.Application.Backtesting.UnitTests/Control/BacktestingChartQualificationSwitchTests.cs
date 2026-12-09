using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingChartQualificationSwitchTests
{
    [Theory]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("true", false)]
    [InlineData(null, false)]
    public void OnlyTheDeclaredNonsecretWorkerMeasurementSwitchCanBeForwarded(string? value, bool forwarded)
    {
        var start = new ProcessStartInfo("synthetic-worker");
        start.Environment["IFM_BACKTEST_CONTROL_TOKEN"] = "dummy-never-forward";
        start.Environment["POSTGRES_BACKTEST_KEY"] = "dummy-never-forward";
        start.Environment[BacktestingChildEnvironment.ChartQualificationSwitch] = "inherited-value";
        BacktestingChildEnvironment.Sanitize(start);
        BacktestingChildEnvironment.ApplyWorkerQualificationOptions(start, name =>
        { Assert.Equal(BacktestingChildEnvironment.ChartQualificationSwitch, name); return value; });
        Assert.Equal(forwarded, start.Environment.ContainsKey(BacktestingChildEnvironment.ChartQualificationSwitch));
        if (forwarded) Assert.Equal(value, start.Environment[BacktestingChildEnvironment.ChartQualificationSwitch]);
        Assert.False(start.Environment.ContainsKey("IFM_BACKTEST_CONTROL_TOKEN"));
        Assert.False(start.Environment.ContainsKey("POSTGRES_BACKTEST_KEY"));
    }
}
