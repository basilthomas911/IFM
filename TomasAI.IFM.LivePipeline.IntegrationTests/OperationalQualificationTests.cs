using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class OperationalQualificationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Concurrent_optional_warmup_does_not_report_a_premature_snapshot_warning(bool processorReady)
    {
        var operations = Substitute.For<IMarketOutlookOperations>();
        operations.GetMetrics().Returns(new MarketOutlookProcessorMetricsSnapshot
        {
            Updates = new Dictionary<MarketOutlookUpdateKind, MarketOutlookUpdateMetricSnapshot>(),
            IsProcessorReady = processorReady,
            PendingCount = 1
        });
        var logger = Substitute.For<ILogger<ApiApplicationStartupActivities>>();
        var cache = Substitute.For<IMarketOutlookHotCache>();
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.MarketSessionReadModel());
        var activities = new ApiApplicationStartupActivities(
            sessions, null!, null!, null!, null!,
            null!, null!, null!, null!, operations, cache,
            new HistoricalAnalyticsWarmupOptions { Enabled = true }, new(), new(), TimeProvider.System, logger);
        var context = new ApplicationStartupContext(new(2026, 11, 27), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        if (processorReady)
            Assert.Equal(ApplicationStartupActivityOutcome.AlreadySatisfied,
                await activities.QualifyOperationalStateAsync(context, default));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => activities.QualifyOperationalStateAsync(context, default).AsTask());

        Assert.Empty(cache.ReceivedCalls());
        Assert.DoesNotContain(logger.ReceivedCalls(), call => call.GetArguments().Contains(LogLevel.Warning));
    }
}
