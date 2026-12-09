using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Recovery;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingTradeRecoveryPreparationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlledRestorationKeepsTheStartupFrameAndCannotCertifyAChangedSession(bool changeSession)
    {
        var date = new DateOnly(2026, 11, 4);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        var market = Substitute.For<IMarketDataApi>();
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = date });
        var status = new MarketDataBackendStatus(true, date, [], Guid.NewGuid());
        market.GetBackendStatusAsync(Arg.Any<CancellationToken>()).Returns(status);
        market.ReadTradeFeedRecoveryAsync(date, Arg.Any<CancellationToken>()).Returns(call =>
        {
            Assert.NotNull(clock.ReplayFrameId);
            if (changeSession) sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = date.AddDays(1) });
            return new[] { new TradeFeedRecoveryRegistration("101.701.1901.1501", date, ["retained-contract"], clock.GetUtcNow()) };
        });
        market.LoadTradeFeedRecoveryAsync(Arg.Any<string>(), date, Arg.Any<CancellationToken>()).Returns(async call =>
        { await Task.Yield(); Assert.NotNull(clock.ReplayFrameId); return true; });
        var producer = Substitute.For<IJSActorProducer>();
        using var recovery = new TradeFeedRecoveryStartupService(market, sessions, Substitute.For<IActorSupervisor>(), producer,
            NullLogger<TradeFeedRecoveryStartupService>.Instance);
        var preparation = new ReplayTradeRecoveryPreparation(recovery, clock, barrier);
        var context = new ApplicationStartupContext(date, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.PrepareAsync(context, default));
        Assert.Empty(market.ReceivedCalls());
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, root.FrameId))
        {
            if (changeSession)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.PrepareAsync(context, default));
                Assert.False(recovery.Current!.Restored);
            }
            else
            {
                await preparation.PrepareAsync(context, default);
                Assert.True(recovery.Current!.Restored);
                Assert.Equal("101.701.1901.1501", Assert.Single(recovery.Current.TradeIds));
            }
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Empty(producer.ReceivedCalls());
    }
}
