using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesMacdSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesRsiSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesVwapSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests;

public sealed class EventProjectorDescriptorTests
{
    [Fact]
    public void All_analytics_events_have_one_descriptor_and_only_transient_events_are_non_durable()
    {
        var dbFactory = Substitute.For<IDbContextFactory>();
        var queue = Substitute.For<IDurableReplayQueue>();
        var eventSource = Substitute.For<IEventSourceActorDbContext>();

        IEventProjector[] projectors =
        [
            new FuturesAdxSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesAdxSignalEventProjector>>()),
            new FuturesAtrSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesAtrSignalEventProjector>>()),
            new FuturesMacdSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesMacdSignalEventProjector>>()),
            new FuturesRsiSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesRsiSignalEventProjector>>()),
            new FuturesItiSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesItiSignalEventProjector>>()),
            new FuturesTdiSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesTdiSignalEventProjector>>()),
            new FuturesTradeSignalEventProjector(dbFactory, queue, eventSource, Substitute.For<ILogger<FuturesTradeSignalEventProjector>>()),
            new MarketOutlookSnapshotEventProjector(dbFactory, queue, eventSource,
                Substitute.For<ILogger<MarketOutlookSnapshotEventProjector>>())
        ];

        projectors.SelectMany(projector => projector.ProjectionDescriptors).Should().HaveCount(25);
        foreach (var projector in projectors)
        {
            projector.ProjectionDescriptors.Select(descriptor => descriptor.SourceEventType)
                .Should().OnlyHaveUniqueItems();
            foreach (var descriptor in projector.ProjectionDescriptors)
            {
                var isLifecycle = descriptor.SourceEventType.Name.Contains("Started", StringComparison.Ordinal)
                    || descriptor.SourceEventType.Name.Contains("Stopped", StringComparison.Ordinal);
                var isLatestValueProjection =
                    descriptor.SourceEventType == typeof(MarketOutlookSnapshotInsertedEvent);
                descriptor.UseDurableReplay.Should().Be(!isLifecycle && !isLatestValueProjection);
            }
        }
    }

    [Fact]
    public async Task Live_iti_intent_never_enters_durable_transport()
    {
        var database = Substitute.For<IMarketDataDbContext>();
        var factory = Substitute.For<IDbContextFactory>();
        factory.MarketDataDb.Returns(database);
        var queue = Substitute.For<IDurableReplayQueue>();
        var events = Substitute.For<IEventSourceActorDbContext>();
        events.GetEventStreamIdAsync(Arg.Any<string>(),Arg.Any<CancellationToken>()).Returns(42L);
        var logger = Substitute.For<ILogger<FuturesItiSignalEventProjector>>();
        var projector = new FuturesItiSignalEventProjector(factory,queue,events,logger);
        var context = Substitute.For<ICommandActorContext<TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor.FuturesItiSignalCommandActor>>();
        context.ActorId.Returns(new TomasAI.IFM.Shared.EventModelActor.ActorMailboxId(ActorType.Command,"FuturesItiSignalCommand"));
        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        database.InsertFuturesItiSignalAsync(Arg.Any<FuturesItiSignalV2ReadModel>()).Returns(_ => { applied.TrySetResult(); return Task.CompletedTask; });
        var source = new FuturesItiSignalGeneratedEvent
        {
            EventId=101, AggregateId="iti-intent-test", EntityId=new("ESZ26",new(2026,12,15),TimeFrameType.Daily),
            FuturesItiSignal=new() { ContractId="ESZ26",ValueDate=new(2026,12,15),TimePeriod=TimeFrameType.Daily }
        };
        Assert.False(source.RequiresDurableProjection);
        await projector.StartAsync(context);
        try
        {
            await projector.DomainEventsProjectionAsync(new TomasAI.IFM.Shared.EventSourcing.DomainEventCollection([source]));
            await applied.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await queue.DidNotReceive().EnqueueAsync(Arg.Any<string>(),Arg.Any<TomasAI.IFM.Shared.EventSourcing.IEvent>(),Arg.Any<CancellationToken>());
        }
        finally { await projector.StopAsync(); }
    }

    [Fact]
    public void Futures_iti_projector_owns_generate_set_and_clear_events()
    {
        var projector = new FuturesItiSignalEventProjector(
            Substitute.For<IDbContextFactory>(),
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<FuturesItiSignalEventProjector>>());

        projector.ProjectedEventTypes.Should().BeEquivalentTo(
        [
            typeof(FuturesItiSignalGeneratedEvent),
            typeof(FuturesItiSignalHoldTradeSetEvent),
            typeof(FuturesItiSignalHoldTradeClearedEvent)
        ]);
    }

    [Fact]
    public void Market_outlook_compatibility_projection_does_not_replay_obsolete_snapshots()
    {
        var dbFactory = Substitute.For<IDbContextFactory>();
        var projector = new MarketOutlookSnapshotEventProjector(
            dbFactory,
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<MarketOutlookSnapshotEventProjector>>());
        var descriptor = projector.ProjectionDescriptors.Should().ContainSingle().Subject;
        var source = new MarketOutlookSnapshotInsertedEvent();

        descriptor.SourceEventType.Should().Be(typeof(MarketOutlookSnapshotInsertedEvent));
        descriptor.UseDurableReplay.Should().BeFalse();
        descriptor.PublishProcessingEvent.Should().BeFalse();
        descriptor.PublishTerminalEvent.Should().BeFalse();
        descriptor.CompletedEventFactory(source).Should().BeNull();
        descriptor.FailedEventFactory(source, new IOException("test")).Should().BeNull();
    }

    [Fact]
    public void Futures_vwap_projection_does_not_durably_replay_rebuildable_values()
    {
        var projector = new FuturesVwapSignalEventProjector(
            Substitute.For<IDbContextFactory>(),
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<FuturesVwapSignalEventProjector>>());

        var descriptor = projector.ProjectionDescriptors.Should().ContainSingle().Subject;

        descriptor.SourceEventType.Should().Be(typeof(FuturesVwapSignalUpdatedEvent));
        descriptor.UseDurableReplay.Should().BeFalse();
        descriptor.PublishProcessingEvent.Should().BeTrue();
        descriptor.PublishTerminalEvent.Should().BeTrue();
    }
    [Fact]
    public async Task Futures_trade_signal_replay_uses_the_persisted_event_id_as_its_stable_sequence_key()
    {
        const long persistedEventId = 918273;
        var marketDataDb = Substitute.For<IMarketDataDbContext>();
        var dbFactory = Substitute.For<IDbContextFactory>();
        dbFactory.MarketDataDb.Returns(marketDataDb);
        var projector = new FuturesTradeSignalEventProjector(
            dbFactory,
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<FuturesTradeSignalEventProjector>>());
        var descriptor = projector.ProjectionDescriptors.Single(item =>
            item.SourceEventType == typeof(FuturesTradeSignalUpdatedEvent));
        var source = new FuturesTradeSignalUpdatedEvent
        {
            FuturesTradeSignal = new FuturesTradeSignalV2ReadModel
            {
                ContractId = "ESU6",
                ValueDate = new DateOnly(2026, 8, 13),
                TimePeriod = TimeFrameType.Daily,
                SequenceId = 0
            }
        };
        var context = new ProjectionExecutionContext(
            projector.ProjectorName,
            persistedEventId,
            eventStreamId: 42,
            new EventProjectorEffectIdentity(
                projector.ProjectorName,
                persistedEventId,
                EventProjectorEffectKind.TargetProjection),
            Guid.NewGuid(),
            EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            CancellationToken.None,
            streamVersion: 7);

        await descriptor.ApplyAsync(source, context);
        await descriptor.ApplyAsync(source, context);

        await marketDataDb.Received(2).InsertFuturesTradeSignalAsync(
            Arg.Is<FuturesTradeSignalV2ReadModel>(signal => signal.SequenceId == persistedEventId));
    }

    [Fact]
    public async Task Futures_iti_signal_replay_uses_the_persisted_event_id_as_its_stable_sequence_key()
    {
        const long persistedEventId = 918274;
        var marketDataDb = Substitute.For<IMarketDataDbContext>();
        var dbFactory = Substitute.For<IDbContextFactory>();
        dbFactory.MarketDataDb.Returns(marketDataDb);
        var projector = new FuturesItiSignalEventProjector(
            dbFactory,
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<FuturesItiSignalEventProjector>>());
        var descriptor = projector.ProjectionDescriptors.Single(item =>
            item.SourceEventType == typeof(FuturesItiSignalGeneratedEvent));
        var source = new FuturesItiSignalGeneratedEvent
        {
            FuturesItiSignal = new FuturesItiSignalV2ReadModel
            {
                ContractId = "ESU6",
                ValueDate = new DateOnly(2026, 8, 13),
                TimePeriod = TimeFrameType.Daily,
                SequenceId = 0,
                IntrinsicTimeMode = IntrinsicTimeModeType.Trending
            }
        };
        var context = new ProjectionExecutionContext(
            projector.ProjectorName,
            persistedEventId,
            eventStreamId: 42,
            new EventProjectorEffectIdentity(
                projector.ProjectorName,
                persistedEventId,
                EventProjectorEffectKind.TargetProjection),
            Guid.NewGuid(),
            EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            CancellationToken.None,
            streamVersion: 7);

        await descriptor.ApplyAsync(source, context);
        await descriptor.ApplyAsync(source, context);

        await marketDataDb.Received(2).InsertFuturesItiSignalAsync(
            Arg.Is<FuturesItiSignalV2ReadModel>(signal => signal.SequenceId == persistedEventId));
        await marketDataDb.DidNotReceiveWithAnyArgs().GetLastFuturesItiSignalAsync(default!, default, CancellationToken.None);
        source.FuturesItiSignal!.SequenceId.Should().Be(0,
            "a projector must not mutate the event-log source payload after persistence");
    }

    [Fact]
    public async Task Futures_tdi_projector_writes_only_the_version_2_traders_dynamic_index_contract()
    {
        var marketDataDb = Substitute.For<IMarketDataDbContext>();
        var dbFactory = Substitute.For<IDbContextFactory>();
        dbFactory.MarketDataDb.Returns(marketDataDb);
        var projector = new FuturesTdiSignalEventProjector(
            dbFactory,
            Substitute.For<IDurableReplayQueue>(),
            Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ILogger<FuturesTdiSignalEventProjector>>());
        var descriptor = projector.ProjectionDescriptors.Single(item =>
            item.SourceEventType == typeof(FuturesTdiSignalGeneratedEvent));
        var version2 = SampleData.CreateTdiSignalGeneratedEvent();
        var legacy = version2 with
        {
            FuturesTdiSignal = new FuturesTdiSignalReadModel(
                version2.EntityId.ContractId,
                version2.EntityId.ValueDate,
                version2.EntityId.TimePeriod,
                new TimeOnly(10, 0),
                2,
                0,
                FuturesTrendDirectionType.UpTrending,
                FuturesTrendDirectionStrengthType.Medium)
        };
        var context = new ProjectionExecutionContext(
            projector.ProjectorName,
            101,
            42,
            new EventProjectorEffectIdentity(
                projector.ProjectorName,
                101,
                EventProjectorEffectKind.TargetProjection),
            Guid.NewGuid(),
            EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            CancellationToken.None,
            streamVersion: 8);

        await descriptor.ApplyAsync(version2, context);
        await descriptor.ApplyAsync(legacy, context);

        await marketDataDb.Received(1).InsertFuturesTdiSignalAsync(
            Arg.Is<FuturesTdiSignalReadModel>(signal =>
                signal.SchemaVersion == FuturesTdiConfiguration.CurrentSchemaVersion
                && signal.ConfigurationId == FuturesTdiConfiguration.StandardConfigurationId));
    }
}
