using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class EsOnlyItiCompletionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(22.75)]
    public async Task Es_only_still_dispatches_daily_snapshot_without_vx_fallback_or_derived_legacy_requests(double priorVx)
    {
        var source = FuturesItiSignalGeneratedCompleteTests.CreateCompletion(TimeFrameType.Daily) with { VixFuturesPrice = priorVx };
        var context = Substitute.For<IFuturesItiSignalEventContext>();
        var container = Substitute.For<IContainerInstance>();
        var ingress = Substitute.For<IEsDailyLiveCompletionIngress>();
        ingress.ReceiveAsync(source, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(new EsDailySnapshotIngressReceipt("Evaluated", 1, 1)));
        container.Resolve<IEsDailyLiveCompletionIngress>().Returns(ingress);
        context.Container.Returns(container);
        context.Workload.Returns(TradingWorkloadPolicy.EsOnly);

        var success = await source.ExecuteAsync(context, Substitute.For<IStatusConsoleWriter>(), NullLogger<FuturesItiSignalEventActor>.Instance);

        Assert.True(success);
        await ingress.Received(1).ReceiveAsync(source, Arg.Any<CancellationToken>());
        Assert.DoesNotContain(context.ReceivedCalls(), call => call.GetMethodInfo().Name == "RequestAsync");
    }
}
