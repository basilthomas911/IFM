using FluentAssertions;
using NSubstitute;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.Trade.Futures.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Futures.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Realtime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class FuturesRealtimeActorTests
{
    static readonly DateTime Now = new(2026, 9, 12, 14, 0, 0, DateTimeKind.Utc);
    sealed class FrameClock : TimeProvider, TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity
    {
        public string ClockDomainId=>"controlled-futures-routing";
        public Guid? RunId { get; }=Guid.NewGuid(); public Guid? Generation { get; }=Guid.NewGuid();
        public Guid? ReplayFrameId { get; }=Guid.NewGuid();
        public override DateTimeOffset GetUtcNow()=>new(Now);
        public IDisposable EnterReplayFrame(Guid runId,Guid generation,Guid frameId)=>throw new NotSupportedException();
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Routed_historical_position_update_uses_bound_clock_and_frame_or_fails_closed(bool bound)
    {
        var clock=new FrameClock();var actors=Substitute.For<IActorService>();ChangeTradeLegDataCommand? captured=null;
        actors.SendAsync<ChangeTradeLegDataCommand,StrategyPositionId>(Arg.Any<ChangeTradeLegDataCommand>(),Arg.Any<StrategyPositionId>())
            .Returns(call=> { captured=call.Arg<ChangeTradeLegDataCommand>(); return new ServiceResult<Guid>(captured.CommandId); });
        var context=new FuturesRealtimeContext(Substitute.For<IActorSupervisor>(),Substitute.For<TomasAI.IFM.Application.Storage.IDbContextFactory>(),actors,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FuturesRealtimeActor>.Instance,new(),bound?clock:TimeProvider.System);
        context.RouteIndex.Add(new PortfolioFundTradeLeg(1,2,3,4,Guid.NewGuid(),Guid.NewGuid(),TradeStrategyKind.FuturesOutright,1),"ESZ6");
        var tick=new FuturesTickTradeDataChangedEvent { Id=Guid.NewGuid(),InstrumentId=77,TickDataId=new("ESZ6",DateOnly.FromDateTime(Now),1,Now),
            ReceivedOn=Now,TradeData=new FuturesTickTradeData(101,0,0,0,0,5150.25m,1,0,0,0) };
        MessageOrigins.Capture(tick,clock);
        if(!bound)
        {
            var error=await Assert.ThrowsAsync<InvalidOperationException>(async()=>await tick.ExecuteAsync(context));
            Assert.Equal("REPLAY.FUTURES_ROUTING_CLOCK_NOT_BOUND",error.Message);Assert.Null(captured);return;
        }
        await tick.ExecuteAsync(context);Assert.NotNull(captured);
        var origin=MessageOrigins.Get(captured)!;
        Assert.Equal(clock.GetUtcNow(),origin.OriginatedAtUtc);Assert.Equal(clock.ClockDomainId,origin.ClockDomainId);
        Assert.Equal(clock.RunId,origin.RunId);Assert.Equal(clock.Generation,origin.Generation);Assert.Equal(clock.ReplayFrameId,origin.ReplayFrameId);
        Assert.Equal(tick.Id,origin.CausationId);Assert.NotEqual(MessageOrigins.Get(tick)!.ReplayMessageId,origin.ReplayMessageId);
        Assert.Equal(Now,captured.EffectiveAtUtc);
    }

    [Fact]
    public async Task Routed_tick_sends_one_futures_position_update()
    {
        var actorService = Substitute.For<IActorService>();
        actorService.SendAsync<ChangeTradeLegDataCommand, StrategyPositionId>(
                Arg.Any<ChangeTradeLegDataCommand>(), Arg.Any<StrategyPositionId>())
            .Returns(call => new ServiceResult<Guid>(call.Arg<ChangeTradeLegDataCommand>().CommandId));
        var context = Substitute.For<IFuturesRealtimeContext>();
        context.RoutingReceipts.Returns(new TomasAI.IFM.Domain.Trade.Futures.Realtime.FuturesRoutingReceipts());
        var routes = new ContractIdRouteIndex();
        context.ActorService.Returns(actorService);
        context.RouteIndex.Returns(routes);
        var positionId = Guid.NewGuid();
        var legId = Guid.NewGuid();
        routes.Add(new PortfolioFundTradeLeg(
            1, 2, 3, 4, positionId, legId, TradeStrategyKind.FuturesOutright,
            1), "ESZ6");
        var tick = new FuturesTickTradeDataChangedEvent
        {
            Id = Guid.NewGuid(),
            InstrumentId = 77,
            TickDataId = new("ESZ6", DateOnly.FromDateTime(Now), 1, Now),
            ReceivedOn = Now,
            TradeData = new FuturesTickTradeData(101, 0, 0, 0, 0, 5150.25m, 1, 0, 0, 0)
        };

        await tick.ExecuteAsync(context);

        await actorService.Received(1)
            .SendAsync<ChangeTradeLegDataCommand, StrategyPositionId>(
                Arg.Is<ChangeTradeLegDataCommand>(command =>
                    command.EntityId.PositionId == positionId &&
                    command.TradeLegId == legId &&
                    command.Price == 5150.25m &&
                    command.SourceSequence == 101 &&
                    command.RouteGeneration == 1),
                Arg.Is<StrategyPositionId>(id => id.PositionId == positionId));
    }

    [Fact]
    public async Task Tick_for_known_contract_without_open_position_is_ignored()
    {
        var context = Substitute.For<IFuturesRealtimeContext>();
        context.RoutingReceipts.Returns(new TomasAI.IFM.Domain.Trade.Futures.Realtime.FuturesRoutingReceipts());
        var routes = new ContractIdRouteIndex();
        var actorService = Substitute.For<IActorService>();
        routes.RegisterKnownContract("ESZ6");
        context.ActorService.Returns(actorService);
        context.RouteIndex.Returns(routes);
        var tick = new FuturesTickTradeDataChangedEvent
        {
            Id = Guid.NewGuid(),
            InstrumentId = 77,
            TickDataId = new("ESZ6", DateOnly.FromDateTime(Now), 1, Now),
            ReceivedOn = Now,
            TradeData = new FuturesTickTradeData(1, 0, 0, 0, 0, 5150.25m, 1, 0, 0, 0)
        };

        var act = async () => await tick.ExecuteAsync(context);

        await act.Should().NotThrowAsync();
        routes.UnroutedTicks.Should().Be(1);
        actorService.ReceivedCalls().Should().BeEmpty();
    }
}
