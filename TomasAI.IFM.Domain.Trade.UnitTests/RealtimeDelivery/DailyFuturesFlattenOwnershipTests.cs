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
    sealed class ReplayClock : TimeProvider, TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity
    {
        public string ClockDomainId => "controlled-flatten-test";
        public Guid? RunId { get; } = Guid.NewGuid(); public Guid? Generation { get; } = Guid.NewGuid();
        public Guid? ReplayFrameId { get; set; }
        public override DateTimeOffset GetUtcNow() => new(2026, 8, 25, 20, 0, 0, TimeSpan.Zero);
        public IDisposable EnterReplayFrame(Guid runId, Guid generation, Guid frameId) => throw new NotSupportedException();
    }
    sealed class Registration(Action dispose) : IDisposable { public void Dispose() => dispose(); }

    [Fact]
    public async Task BacktestingClockOnlyReadsPositionsWhenItsAdmittedLogicalActivityRuns()
    {
        var clock = new ReplayClock(); var positions = Substitute.For<IOpenPositionEndOfDayStore>();
        positions.ReadOpenAsync(null, 64, Arg.Any<CancellationToken>()).Returns([]);
        var supervisor = Substitute.For<IActorSupervisor>(); supervisor.IsReady.Returns(true);
        var scheduler = Substitute.For<IReplayBusinessScheduler>(); scheduler.BusinessClock.Returns(clock);
        var registered = new TaskCompletionSource<Func<CancellationToken, ValueTask>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retired = false;
        scheduler.Schedule(Arg.Any<string>(), TimeSpan.Zero, TimeSpan.FromSeconds(1), Arg.Any<Func<CancellationToken, ValueTask>>())
            .Returns(c => { registered.SetResult(c.Arg<Func<CancellationToken, ValueTask>>()); return new Registration(() => retired = true); });
        using var service = new DailyFuturesFlattenService(positions, supervisor, clock, NullLogger<DailyFuturesFlattenService>.Instance, replayScheduler: scheduler);
        await service.StartAsync(default);
        var due = await registered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await positions.DidNotReceive().ReadOpenAsync(null, 64, Arg.Any<CancellationToken>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunOnceAsync(default));
        clock.ReplayFrameId = Guid.NewGuid(); await due(default);
        await positions.Received(1).ReadOpenAsync(null, 64, Arg.Any<CancellationToken>());
        await service.StopAsync(default); Assert.True(retired);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task BacktestingFlattenRefusesMissingOrForeignSchedulerWithoutStartingPhysicalBusinessPolling(bool foreign)
    {
        var clock = new ReplayClock(); var positions = Substitute.For<IOpenPositionEndOfDayStore>();
        var scheduler = foreign ? Substitute.For<IReplayBusinessScheduler>() : null;
        scheduler?.BusinessClock.Returns(TimeProvider.System);
        using var service = new DailyFuturesFlattenService(positions, Substitute.For<IActorSupervisor>(), clock,
            NullLogger<DailyFuturesFlattenService>.Instance, replayScheduler: scheduler);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        { await service.StartAsync(default); await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(2)); });
        Assert.Equal("REPLAY.FLATTEN_SCHEDULER_NOT_BOUND", error.Message);
        await positions.DidNotReceive().ReadOpenAsync(null, 64, Arg.Any<CancellationToken>());
    }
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
