using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.Worker.MarketData;

/// <summary>Starts the normal joined publisher during Application-owned
/// initialization. It does not run the live market-data receiver or replay inputs.</summary>
public sealed class ReplayMarketDataStartupService(ITickAggregationEventPublisher publisher, IActorSupervisor supervisor,
    TimeProvider clock) : IHostedService
{
    public async Task StartAsync(CancellationToken token)
    {
        if (!supervisor.IsReady || !ActorSystemBootstrap.For(supervisor).IsComplete
            || publisher is not IReplayTickAggregationEventPublisher { JoinsSourceFrame: true } joined
            || !ReferenceEquals(joined.BusinessClock, clock))
            throw new InvalidOperationException("BACKTEST.PUBLISHER.BOOTSTRAP_AND_CLOCK_REQUIRED");
        await publisher.StartAsync(token).ConfigureAwait(false);
    }
    public Task StopAsync(CancellationToken token) => publisher.StopAsync(token).AsTask();
}
