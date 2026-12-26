using System.Text.Json;
using Ifm.InMemoryCSharp;

public sealed class RunMeasurementTests
{
    [Fact]public async Task Actual_Windows_process_counter_and_timer_produce_bounded_process_only_evidence()
    {
        Assert.True(OperatingSystem.IsWindows(),"This qualification must execute the actual Windows psapi counter.");
        var root=Environment.GetEnvironmentVariable("IFM_IM_MEASUREMENT_EVIDENCE")??@"D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\measurement-checks\evidence";
        var directory=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);var path=Path.Combine(directory,"measurement.json");
        await using(var actual=new RunMeasurement(path))
        {
            actual.ExitCode=0;
            // Exercise the real timer as well as constructor/final samples; no financial owners or infrastructure start.
            await Task.Delay(TimeSpan.FromMilliseconds(225));
        }
        var file=new FileInfo(path);Assert.InRange(file.Length,1,8192);
        using var document=JsonDocument.Parse(await File.ReadAllBytesAsync(path));var result=document.RootElement;
        Assert.Equal("IFM.InMemoryCSharp.FinancialWorkerMeasurements.v1",result.GetProperty("Schema").GetString());
        var idle=result.GetProperty("IdlePrivateBytes").GetInt64();var peak=result.GetProperty("SampledPeakPrivateBytes").GetInt64();
        Assert.True(idle>0);Assert.True(peak>=idle);Assert.True(result.GetProperty("OsPeakProcessCommitBytes").GetInt64()>0);
        Assert.True(result.GetProperty("Samples").GetInt64()>=3,"Constructor, at least one timer callback, and final sample must be observed.");
        Assert.Equal(0,result.GetProperty("MeasurementFailures").GetInt64());Assert.True(result.GetProperty("PhysicalMilliseconds").GetDouble()>0);
        Assert.True(result.GetProperty("ConservativeWorkerIncrementBytes").GetInt64()>=0);
        Assert.Contains("This alone is not aggregate-memory qualification",result.GetProperty("Coverage").GetString());
        Assert.False(result.GetProperty("DevelopmentStarted").GetBoolean());Assert.False(result.GetProperty("LiveBrokerAllowed").GetBoolean());
    }
}
