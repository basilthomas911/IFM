using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class DailyFuturesFlattenOwnershipTests
{
    sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clock_queries_the_domain_owned_position_port_only_after_actor_readiness(bool ready)
    {
        var positions = Substitute.For<IOpenPositionEndOfDayStore>();
        positions.ReadOpenAsync(null, 64, Arg.Any<CancellationToken>()).Returns([]);
        var supervisor = Substitute.For<IActorSupervisor>();
        supervisor.IsReady.Returns(ready);
        using var service = new DailyFuturesFlattenService(positions, supervisor, TimeProvider.System,
            NullLogger<DailyFuturesFlattenService>.Instance);

        Assert.Equal(ready, await service.RunOnceAsync(default));
        await positions.Received(ready ? 1 : 0).ReadOpenAsync(null, 64, default);
    }

    [Fact]
    public async Task Clock_delivers_the_cutoff_event_from_the_domain_owned_position_port_without_a_market_tick()
    {
        var now = new DateTimeOffset(2026, 8, 25, 20, 0, 0, TimeSpan.Zero);
        var position = FuturesPositionDeliveryFixture.Input(1).PositionSnapshot with
        {
            IsOpen = true,
            DailyFuturesEntry = new() { DcTriggerId = Guid.NewGuid(), ContractId = "ESU6",
                ValueDate = new(2026, 8, 25), DcAtUtc = now.UtcDateTime.AddHours(-5), DcPrice = 5500, Threshold = 10 }
        };
        var positions = Substitute.For<IOpenPositionEndOfDayStore>();
        positions.ReadOpenAsync(null, 64, Arg.Any<CancellationToken>()).Returns([position]);
        var supervisor = Substitute.For<IActorSupervisor>();
        supervisor.IsReady.Returns(true);
        var producer = Substitute.For<IActorProducer>();
        supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        using var service = new DailyFuturesFlattenService(positions, supervisor, new Clock(now),
            NullLogger<DailyFuturesFlattenService>.Instance);

        Assert.False(await service.RunOnceAsync(default));
        await producer.Received(1).SendAsync<FuturesPositionExitClockEvent, StrategyPositionId>(
            Arg.Any<ActorSubject>(), Arg.Is<FuturesPositionExitClockEvent>(value =>
                value.EntityId == position.Id && value.ReceivedOn == now.UtcDateTime), default);
    }
}
