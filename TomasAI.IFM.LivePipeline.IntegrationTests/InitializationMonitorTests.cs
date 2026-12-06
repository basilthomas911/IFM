using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using Xunit;
namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class InitializationMonitorTests
{
    [Theory]
    [InlineData("Recovering")]
    [InlineData("ITI completed five-minute ATR(14) input is unavailable or stale.")]
    [InlineData("Source fenced after data loss")]
    public async Task Operational_monitor_never_downgrades_an_unready_dependency_to_information(string reason)
    {
        var now = DateTime.UtcNow;
        var probe = Substitute.For<ILivePipelineProbe>();
        probe.CheckAsync(Arg.Any<CancellationToken>()).Returns(new LivePipelineHealthSnapshot(now, new(2026,12,4), "Degraded",
            [new("ITI ordered intake", "ES", "Unhealthy", reason, now)]));
        var logger = Substitute.For<ILogger<LivePipelineMonitor>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        using var monitor = new LivePipelineMonitor(probe, TimeProvider.System, logger,
            statusConsole: Substitute.For<IStatusConsoleWriter>(), configuredOptions: new() { RecoveryOwnedByHost = true });
        await monitor.CheckOnceAsync(default);
        Assert.Equal("Degraded", monitor.Current.Status);
        Assert.Contains(logger.ReceivedCalls(), call => call.GetMethodInfo().Name == "Log" && call.GetArguments()[0] is LogLevel.Warning);
    }
}
