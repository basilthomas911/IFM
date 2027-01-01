using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Recovery;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayTradeRecoveryScheduleTests
{
    [Fact]
    public async Task Persisted_trade_recovery_is_joined_and_reconciles_each_session_once()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);
        var market=Substitute.For<IMarketDataApi>();var sessions=Substitute.For<IFuturesMarketSessionAuthority>();
        var date=new DateOnly(2026,11,4);sessions.Current.Returns(new MarketSessionReadModel{ActiveValueDate=date});
        var supervisor=Substitute.For<IActorSupervisor>();supervisor.IsReady.Returns(true);
        market.GetBackendStatusAsync(Arg.Any<CancellationToken>()).Returns(new MarketDataBackendStatus(true,date,[],Guid.NewGuid()));
        var frames=new List<Guid?>();
        market.ReadTradeFeedRecoveryAsync(date,Arg.Any<CancellationToken>()).Returns(_=>
        {frames.Add(clock.ReplayFrameId);return Task.FromResult(Array.Empty<TradeFeedRecoveryRegistration>());});
        using var service=new TradeFeedRecoveryStartupService(market,sessions,supervisor,Substitute.For<IJSActorProducer>(),
            NullLogger<TradeFeedRecoveryStartupService>.Instance,clock,scheduler);
        await service.StartAsync(default);
        try
        {
            await scheduler.WaitForOwnersAsync([nameof(TradeFeedRecoveryStartupService)],TimeSpan.FromSeconds(3),default);
            Assert.Empty(frames);
            for(var sequence=1;sequence<=2;sequence++)
            {
                var frame=barrier.BeginFrame(clock.Identity,sequence);
                using(registry.EnterRoot(frame))await scheduler.DispatchDueAsync(frame,default);
                frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
                Assert.True(service.Current!.Restored);Assert.Equal(DateTimeOffset.Parse("2026-11-04T14:30:00Z").UtcDateTime,service.Current.StartedUtc);
                clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(1));
            }
            Assert.Single(frames);Assert.NotNull(frames[0]);
        }
        finally{await service.StopAsync(default);}
        Assert.Empty(scheduler.RegisteredOwners);
    }
}
