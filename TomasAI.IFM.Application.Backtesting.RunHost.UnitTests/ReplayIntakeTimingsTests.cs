using System.Diagnostics;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayIntakeTimingsTests
{
    [Fact]
    public void Captures_only_bounded_phase_names_without_tags_and_ignores_late_work()
    {
        using var source=new ActivitySource("TomasAI.IFM.EsDaily.Intake");
        using var observed=new ReplayIntakeTimings();
        using(source.StartActivity("esdaily.native.forward")) { }
        using(source.StartActivity("unselected-identity")) { }
        var first=JsonSerializer.Serialize(observed.StopAndSnapshot());
        using(source.StartActivity("esdaily.native.forward")) { }
        Assert.Equal(first,JsonSerializer.Serialize(observed.StopAndSnapshot()));
        using var parsed=JsonDocument.Parse(first);
        Assert.True(parsed.RootElement.GetProperty("PhysicalDiagnosticsOnly").GetBoolean());
        var row=Assert.Single(parsed.RootElement.GetProperty("Measurements").EnumerateArray());
        Assert.Equal("esdaily.native.forward",row.GetProperty("Name").GetString());
        Assert.Equal(1,row.GetProperty("Count").GetInt64());
        Assert.DoesNotContain("unselected-identity",first);
    }
}
