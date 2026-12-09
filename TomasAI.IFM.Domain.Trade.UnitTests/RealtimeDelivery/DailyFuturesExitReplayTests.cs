using MessagePack;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Position.Workflow.Command;
using TomasAI.IFM.Domain.Trade.Futures.Position.Workflow.Command.State;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class DailyFuturesExitReplayTests
{
    static FuturesPositionExitClockEvent DailyClock(int sequence)
    {
        var position = FuturesPositionDeliveryFixture.Input(sequence).PositionSnapshot with
        {
            RouteGeneration = 7,
            DailyFuturesEntry = new() { DcTriggerId = new("db83633c-5bcb-4335-81dd-dd1a67662409"), ContractId = "ESU6",
                ValueDate = new(2026, 8, 25), DcAtUtc = FuturesPositionDeliveryFixture.At, DcPrice = 5500, Threshold = 10 }
        };
        return DailyFuturesFlattenService.Create(position, new(2026, 8, 25, 20, 0, 0, DateTimeKind.Utc))!;
    }
    [Fact]
    public async Task Actual_position_actor_api_opens_exit_then_accepts_closed_zero_leg_duplicates_without_replanning()
    {
        await using var fixture=new FuturesPositionDeliveryFixture(false);await fixture.Start();
        var opening=FuturesPositionDeliveryFixture.DailyInput("Position",1);
        Assert.True(await fixture.Deliver(opening));Assert.Single(fixture.Requests);Assert.Single(fixture.AcceptedExits);
        var closed=opening with { Id=Guid.NewGuid(),PositionSnapshot=opening.PositionSnapshot with {
            IsOpen=false,Phase=StrategyPositionPhase.Close,PositionSequence=2,Legs=[],RealizedPnl=375 } };
        Assert.True(await fixture.Deliver(closed));Assert.True(await fixture.Deliver(closed));
        Assert.True(await fixture.Deliver(opening)); // Earlier open observation cannot reopen/replan.
        Assert.Single(fixture.Requests);Assert.Single(fixture.AcceptedExits);
        Assert.True(fixture.PositionIntents.IsRetired(opening.PositionSnapshot));
        Assert.Empty(fixture.PositionIntents.Pending(TomasAI.IFM.Domain.Trade.Persistence.Realtime.PositionIntentKind.FuturesPlan));
        Assert.Empty(fixture.Intents.Pending());
    }

    [Fact]
    public async Task Closed_actor_delivery_retires_pending_exit_durably_and_old_open_retry_cannot_dispatch_after_restart()
    {
        var directory=Path.Combine(Path.GetTempPath(),"ifm-controlled-closed-route-"+Guid.NewGuid().ToString("N"));
        var exitPath=Path.Combine(directory,"exit");var planPath=Path.Combine(directory,"plan");
        var opening=FuturesPositionDeliveryFixture.DailyInput("Position",1);
        var closed=opening with{Id=Guid.NewGuid(),PositionSnapshot=opening.PositionSnapshot with{IsOpen=false,Phase=StrategyPositionPhase.Close,PositionSequence=2,Legs=[]}};
        try
        {
            await using(var first=new FuturesPositionDeliveryFixture(false,intentDirectory:exitPath,positionIntentDirectory:planPath){Failure="exit-send"})
            {
                await first.Start();Assert.False(await first.Deliver(opening));Assert.Single(first.Intents.Pending());
                Assert.True(await first.Deliver(closed));Assert.Empty(first.Intents.Pending());
                Assert.True(first.PositionIntents.IsRetired(opening.PositionSnapshot));
            }
            await using(var restarted=new FuturesPositionDeliveryFixture(false,intentDirectory:exitPath,positionIntentDirectory:planPath))
            {
                await restarted.Start();Assert.True(await restarted.Deliver(opening));Assert.True(await restarted.Deliver(closed));
                Assert.Empty(restarted.Requests);Assert.Empty(restarted.ExitAttempts);Assert.Empty(restarted.Intents.Pending());
            }
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Theory]
    [InlineData(StrategyPositionPhase.Close,false)]
    [InlineData(StrategyPositionPhase.Close,true)]
    [InlineData(StrategyPositionPhase.EndOfDay,true)]
    public async Task Terminal_no_leg_actor_notifications_ack_without_requesting_open_only_plan(StrategyPositionPhase phase,bool isOpen)
    {
        await using var fixture=new FuturesPositionDeliveryFixture(false);await fixture.Start();
        var source=FuturesPositionDeliveryFixture.Input(1);
        source=source with{PositionSnapshot=source.PositionSnapshot with{IsOpen=isOpen,Phase=phase,Legs=[]}};
        Assert.True(await fixture.Deliver(source));Assert.Empty(fixture.Requests);Assert.Empty(fixture.ExitAttempts);
    }

    [Fact]
    public async Task Real_daily_flatten_clock_retry_preserves_the_same_exit_command()
    {
        await using var fixture = new FuturesPositionDeliveryFixture(false) { Failure = "exit-ambiguous" };
        fixture.Time.Now = new(2026, 8, 25, 20, 0, 0, TimeSpan.Zero); await fixture.Start();
        var source = DailyClock(1); Assert.False(await fixture.Deliver(source));
        var original = fixture.ExitAttempts.Single(); fixture.Time.Now += TimeSpan.FromMinutes(1); fixture.Failure = "none";
        Assert.True(await fixture.Deliver(source));
        Assert.Equal(MessagePackSerializer.Serialize(original), MessagePackSerializer.Serialize(fixture.ExitAttempts[1]));
    }
    [Fact]
    public async Task Later_daily_exit_observations_keep_the_original_authorizing_intent()
    {
        await using var fixture = new FuturesPositionDeliveryFixture(false); await fixture.Start();
        Assert.True(await fixture.Deliver(DailyClock(1))); Assert.True(await fixture.Deliver(DailyClock(2)));
        var first = Assert.Single(fixture.ExitAttempts);
        Assert.Single(fixture.Requests); // Later observations resume the captured close, not a new plan.
        var intent = fixture.Intents.Find(DailyClock(2).PositionSnapshot)!;
        Assert.Equal(MessagePackSerializer.Serialize(first), MessagePackSerializer.Serialize(intent.Command));
        var owner = new FuturesExitPositionWorkflowCommandState();
        Assert.True(first.Compute(owner, out var initial));
        owner.ReplayEvents(new IEvent[] { first.CreateExitPositionWorkflowStartedEvent(initial) });
        Assert.True(intent.Command.Compute(owner, out var duplicate)); Assert.True(duplicate.AlreadyStarted);
    }
}
