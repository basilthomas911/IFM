using MessagePack;
using NSubstitute;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesAdxSignal;

public sealed class FuturesAdxCommandConventionTests
{
    [Fact]
    public void Insufficient_seed_leaves_existing_history_and_pending_events_unchanged()
    {
        var state = new FuturesAdxSignalCommandState();
        var generated = SampleData.AdxGenerateCommand with { CommandId = Guid.NewGuid() };
        Assert.True(generated.Execute(state).Success);
        var previous = state.AdxSignal;
        var pending = state.Events.ToArray();
        var command = new StartFuturesAdxSignalCommand(SampleData.AdxEntityId)
        {
            CommandId = Guid.NewGuid(), HistoricalSeed = Bars(1)
        };
        Assert.False(command.Execute(state).Success);
        Assert.Same(previous, state.AdxSignal);
        Assert.Equal(pending, state.Events.ToArray());
    }

    [Fact]
    public void Accepted_seed_preserves_start_command_identity_and_rehydrates_warm_history()
    {
        var state = new FuturesAdxSignalCommandState();
        var command = new StartFuturesAdxSignalCommand(SampleData.AdxEntityId)
        {
            CommandId = Guid.NewGuid(), HistoricalSeed = Bars(SampleData.AdxEntityId.PeriodLength + 2)
        };
        Assert.True(command.Execute(state).Success);
        Assert.True(state.AdxSignal.IsWarm);
        Assert.All(state.Events, e => Assert.Equal(command.CommandId, e.CommandId));
        var restored = new FuturesAdxSignalCommandState();
        foreach (var e in state.Events)
        {
            if (e is FuturesAdxSignalStartedEvent started)
                restored.Apply(MessagePackSerializer.Deserialize<FuturesAdxSignalStartedEvent>(MessagePackSerializer.Serialize(started)), false);
            else if (e is FuturesAdxSignalGeneratedEvent generated)
                restored.Apply(MessagePackSerializer.Deserialize<FuturesAdxSignalGeneratedEvent>(MessagePackSerializer.Serialize(generated)), false);
        }
        Assert.Equal(state.AdxSignals.Count, restored.AdxSignals.Count);
        Assert.True(restored.AdxSignal.IsWarm);
        Assert.Equal(state.AdxSignal.AdxValue, restored.AdxSignal.AdxValue);
    }

    [Fact]
    public void Stop_event_keeps_originating_command_identity()
    {
        var state = new FuturesAdxSignalCommandState();
        var command = new StopFuturesAdxSignalCommand(SampleData.AdxEntityId) { CommandId = Guid.NewGuid() };
        Assert.True(command.Execute(state).Success);
        Assert.Equal(command.CommandId, Assert.Single(state.Events.OfType<FuturesAdxSignalStoppedEvent>()).CommandId);
    }

    sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow()=>now; }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Historical_start_uses_injected_business_clock_directly_and_through_normal_actor(bool throughActor)
    {
        var cut=new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero).AddMilliseconds(100);
        var clock=new FixedClock(cut);
        var bars=Bars(48); var original=MessagePackSerializer.Serialize(bars);
        var command=new StartFuturesAdxSignalCommand(SampleData.AdxEntityId){CommandId=Guid.NewGuid(),HistoricalSeed=bars};
        var state=new FuturesAdxSignalCommandState();
        if(throughActor)
        {
            var actor=new FuturesAdxSignalCommandActorTests.TestableFuturesAdxSignalCommandActor(
                Substitute.For<IEventSourceActorDbContext>(),Substitute.For<ILogger<FuturesAdxSignalCommandActor>>());
            var context=Substitute.For<ICommandActorContext<FuturesAdxSignalCommandActor>>();
            var container=Substitute.For<IContainerInstance>(); context.Container.Returns(container);
            container.Resolve<TimeProvider>().Returns(clock);
            Assert.True((await actor.InvokeReceiveAsync(context,state,command)).Success);
            container.Received(1).Resolve<TimeProvider>();
        }
        else Assert.True(command.Execute(state,clock).Success);
        var generated=state.Events.OfType<FuturesAdxSignalGeneratedEvent>().ToArray();
        Assert.Equal(48,generated.Length); Assert.True(generated[^1].FuturesAdxSignal.IsWarm);
        Assert.All(generated,e=>Assert.Equal(cut,e.FuturesAdxSignal.Metadata!.CalculatedAtUtc));
        Assert.Equal(bars[^1].LastMarketEventUtc,generated[^1].FuturesAdxSignal.Metadata!.MarketDataAsOfUtc);
        Assert.Equal(original,MessagePackSerializer.Serialize(bars));
    }
    [Fact]
    public void Historical_start_without_injected_clock_retains_system_default()
    {
        var before=DateTimeOffset.UtcNow; var state=new FuturesAdxSignalCommandState();
        Assert.True(new StartFuturesAdxSignalCommand(SampleData.AdxEntityId)
            {CommandId=Guid.NewGuid(),HistoricalSeed=Bars(48)}.Execute(state).Success);
        var after=DateTimeOffset.UtcNow;
        Assert.All(state.Events.OfType<FuturesAdxSignalGeneratedEvent>(),e=>
            Assert.InRange(e.FuturesAdxSignal.Metadata!.CalculatedAtUtc,before,after));
    }

    static FuturesTradeSessionBarReadModel[] Bars(int count) => Enumerable.Range(0, count)
        .Select(i => new FuturesTradeSessionBarReadModel
        {
            Close = 100 + i, LastMarketEventUtc = new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero).AddMinutes(i * 5),
            ContractId = SampleData.AdxEntityId.ContractId, ValueDate = SampleData.AdxEntityId.ValueDate
        }).ToArray();
}
