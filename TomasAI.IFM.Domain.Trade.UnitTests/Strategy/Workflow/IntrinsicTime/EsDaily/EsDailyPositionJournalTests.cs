using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyPositionJournalTests
{
    [Theory]
    [InlineData("native", "PLAN.ES_DAILY.NATIVE_EXTENSION")]
    [InlineData("newer-quote", "PLAN.ES_DAILY.NATIVE_EXTENSION")]
    [InlineData("stop", "PLAN.ES_DAILY.TRAILING_STOP")]
    [InlineData("wrong-owner", null)]
    public async Task Position_command_consumes_exact_committed_journal_and_replay_cannot_duplicate_the_exit(string scenario, string? reason)
    {
        var at = new DateTime(2026, 11, 2, 15, 0, 0, DateTimeKind.Utc);
        static long Ns(DateTime value) => (value.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 2), "ES20261218", "RawWithInitialBarCalibration.v1");
        var epoch = Guid.NewGuid();
        var evidence = new EsDailyEntryEvidence
        {
            SessionId = id, SourceEpoch = epoch, EntryWindowEndUtc = at.AddHours(1), FlattenAtUtc = at.AddHours(5),
            Decision = new() { Id = Guid.NewGuid(), Accepted = true, Policy = "ES.Daily.MorningBull.GuardedEntry.v1", TradeDirection = 1,
                SignalOrdinal = 1, SignalNs = Ns(at), SignalPrice = 100, Threshold = 10, TrailDistance = 10, SignalTarget = 110.25m }
        };
        var positionId = StrategyPositionId.Create(new(7, 101, 4, 1), TradeStrategyKind.FuturesOutright);
        var monitor = EsDailyMonitoring.Start(evidence, Guid.NewGuid(), 100, Ns(at.AddSeconds(2)), 3, 10, true, at.AddMinutes(1));
        var position = new StrategyPositionSnapshot
        {
            Id = positionId, IsOpen = true, StrategyKind = TradeStrategyKind.FuturesOutright, PositionSequence = 5, RouteGeneration = 1,
            DailyFuturesEntry = EsDailyWorkflowEntry.Create(evidence, Guid.NewGuid()), EsDailyMonitoring = monitor,
            AsOfUtc = scenario == "newer-quote" ? at.AddSeconds(4) : at.AddSeconds(2),
            LastMarketObservationUtc = scenario == "newer-quote" ? at.AddSeconds(4) : at.AddSeconds(2),
            Legs = [new() { TradeLegId = Guid.NewGuid(), ContractId = id.Contract, OpeningPrice = 100,
                CurrentPrice = scenario == "newer-quote" ? 111.25m : 100, SignedQuantity = 1, CashMultiplier = 50, LastSourceSequence = 12345,
                LastPriceAtUtc = scenario == "newer-quote" ? at.AddSeconds(4) : at.AddSeconds(2) }]
        };
        var state = new FuturesPositionCommandState();
        var command = new AdvanceEsDailyPositionMonitoringCommand { CommandId = Guid.NewGuid(), EntityId = positionId,
            SourceEventLogId = 91, SourceStreamVersion = 3, SourceEventId = Guid.NewGuid(),
            Subject = new(ActorType.Command, FuturesPositionActorNames.Command, AdvanceEsDailyPositionMonitoringCommand.Verb, positionId.Format()) };
        Assert.True(state.Update(new FuturesPositionChangedEvent { PositionSnapshot = position, EntityId = positionId }, command));
        var journal = new EsDailyFramesObservedEvent
        {
            Id = command.SourceEventId, EntityId = id, SourceEpoch = epoch, SessionRevision = 2,
            Frames = [new(1, Ns(at), 100, 1, false, 1, false, 0), new(2, Ns(at.AddSeconds(1)), 100, 1, false, 1, false, 0),
                new(3, Ns(at.AddSeconds(2)), 100, 1, false, 1, false, 0),
                new(4, Ns(at.AddSeconds(3)), scenario == "stop" ? 90 : 110.25m, 1, true, 1, false, 0)]
        };
        var source = Substitute.For<IEventSourceActorDbContext>();
        source.GetEventStreamIdFromDbAsync(id.CommandStream).Returns(new EventStreamIdReadModel(scenario == "wrong-owner" ? 102 : 101, id.CommandStream));
        source.GetEventLogByEventIdAsync(91, Arg.Any<CancellationToken>()).Returns(new EventLogReadModel(101, journal.EventName,
            typeof(EsDailyFramesObservedEvent).AssemblyQualifiedName!, 91, EventLogMessagePackCodec.Shared.Serialize(journal), command.CommandId, at.ToString("O"), 3));
        source.MapReduceActorEventStreamFromCreationAsync<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailySessionCommandState>(
            101, Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<Action<IEnumerable<EventStreamReadModel>>>()([new EventStreamReadModel
            { EventVersion = 91, StreamVersion = 3, EventTypeName = typeof(EsDailyFramesObservedEvent).AssemblyQualifiedName!,
                EventData = EventLogMessagePackCodec.Shared.Serialize(journal) }]);
            return ValueTask.CompletedTask;
        });
        var store = new EsDailySourceReadStore(source);
        if (reason is null)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteAsync(state, source, store, default));
            Assert.Equal(5, state.PositionSnapshot!.PositionSequence); return;
        }
        Assert.True((await command.ExecuteAsync(state, source, store, default)).Success);
        Assert.Equal(reason, state.PositionSnapshot!.EsDailyMonitoring!.ExitReason);
        await source.DidNotReceiveWithAnyArgs().FindAggregateEventsAsync(default!, default, default);
        Assert.Equal(6, state.PositionSnapshot.PositionSequence); Assert.Equal(4, state.PositionSnapshot.EsDailyMonitoring.LastOrdinal);
        Assert.Equal(scenario == "newer-quote" ? 111.25m : scenario == "stop" ? 90m : 110.25m, Assert.Single(state.PositionSnapshot.Legs).CurrentPrice);
        Assert.Equal(12345, Assert.Single(state.PositionSnapshot.Legs).LastSourceSequence);
        Assert.Equal(at.AddSeconds(scenario == "newer-quote" ? 4 : 3), state.PositionSnapshot.LastMarketObservationUtc);
        var count = state.Events.Count;
        Assert.True((await command.ExecuteAsync(state, source, store, default)).Success);
        Assert.Equal(count, state.Events.Count);
    }
}
