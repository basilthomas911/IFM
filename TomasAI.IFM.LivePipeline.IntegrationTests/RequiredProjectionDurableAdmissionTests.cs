using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Messaging.JetStream;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Command.EventProjector;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Query.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.DownloadLog.Command.Actor;
using TomasAI.IFM.Domain.MarketData.DownloadLog.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

/// <summary>Actual owner contracts/descriptors and production admission; persistence/transport are explicit mocks.
/// This does not claim actual target application, PostgreSQL recovery, native delivery or actor lifecycle proof.</summary>
public sealed class RequiredProjectionDurableAdmissionTests
{
    public static TheoryData<string> Owners => new()
    {
        "BrokerAccountEventProjector", "DownloadLogEventProjector",
        "FuturesContractEventProjector", "FuturesItiSignalEventProjector", "StrategyExecutionHandoffEventProjector"
    };

    [Theory]
    [MemberData(nameof(Owners))]
    public async Task Required_contract_enters_real_durable_admission_before_transport(string owner)
    {
        var f = Create(owner);
        var required = Assert.IsAssignableFrom<IRequireDurableProjection>(f.Source);
        Assert.True(required.RequiresDurableProjection);
        Assert.Contains(owner, FinancialJetStreamPolicy.DurableProjectors);
        Assert.Contains(f.Projector.ProjectionDescriptors,
            descriptor => descriptor.SourceEventType == f.Source.GetType() && descriptor.UseDurableReplay);
        var registered = new SupervisorRuntimeContext();
        registered.RegisterProjector(Assert.IsAssignableFrom<ISupervisorProjectorMetricsSource>(f.Projector));
        var plan = registered.CaptureProjectionContractPlan();
        Assert.Empty(plan.UnavailableProjectors);
        Assert.True(Assert.Single(plan.Contracts, contract => contract.SourceEventType == f.Source.GetType()).UseDurableReplay);
        var initialized = false;
        f.Store.TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>())
            .Returns(call => { initialized = true; return Task.FromResult<EventProjectorExecutionStateReadModel?>(call.ArgAt<EventProjectorExecutionStateReadModel>(0)); });
        f.Queue.EnqueueAsync(owner, f.Source, Arg.Any<CancellationToken>())
            .Returns(_ => { Assert.True(initialized); return ValueTask.CompletedTask; });
        // A forced-transient descriptor throws "must be started" here instead of durable admission.
        await f.Projector.DomainEventsProjectionAsync(new DomainEventCollection([f.Source]));
        await f.Queue.Received(1).EnqueueAsync(owner, f.Source, Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Owners))]
    public async Task Terminal_state_is_not_republished_or_reset(string owner)
    {
        var f = Create(owner);
        var completed = State(f.Source, owner, EventProjectorOutcomeType.Completed);
        f.Store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<EventProjectorExecutionStateReadModel?>(completed));
        await f.Projector.DomainEventsProjectionAsync(new DomainEventCollection([f.Source]));
        await f.Queue.DidNotReceive().EnqueueAsync(Arg.Any<string>(), Arg.Any<IEvent>(), Arg.Any<CancellationToken>());
        await f.Store.DidNotReceive().TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Owners))]
    public async Task Transport_failure_propagates_and_existing_retry_marker_is_not_recreated(string owner)
    {
        var f = Create(owner);
        var retrying = State(f.Source, owner, EventProjectorOutcomeType.Retrying);
        f.Store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<EventProjectorExecutionStateReadModel?>(retrying));
        var attempts = 0;
        f.Queue.EnqueueAsync(owner, f.Source, Arg.Any<CancellationToken>()).Returns(_ =>
            ++attempts == 1 ? ValueTask.FromException(new IOException("Injected transport failure")) : ValueTask.CompletedTask);
        await Assert.ThrowsAsync<IOException>(() => f.Projector.DomainEventsProjectionAsync(new DomainEventCollection([f.Source])).AsTask());
        await f.Projector.DomainEventsProjectionAsync(new DomainEventCollection([f.Source]));
        Assert.Equal(2, attempts);
        await f.Store.DidNotReceive().TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Unrelated_transient_feed_projectors_remain_outside_the_durable_policy()
    {
        Assert.DoesNotContain("FuturesTickDataEventProjector", FinancialJetStreamPolicy.DurableProjectors);
        Assert.DoesNotContain("FuturesBarDataEventProjector", FinancialJetStreamPolicy.DurableProjectors);
        Assert.Equal(FinancialJetStreamPolicy.DurableProjectors.Length,
            FinancialJetStreamPolicy.DurableProjectors.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Owners))]
    public void Observer_plan_reports_effective_routing_instead_of_raw_durable_declaration(string owner)
    {
        var f = Create(owner, includeOwner: false);
        var raw = Assert.Single(f.Projector.ProjectionDescriptors, value => value.SourceEventType == f.Source.GetType());
        Assert.True(raw.UseDurableReplay);
        var actual = Assert.IsAssignableFrom<ISupervisorProjectionContractSource>(f.Projector).CaptureProjectionContracts();
        Assert.False(Assert.Single(actual, value => value.SourceEventType == f.Source.GetType()).UseDurableReplay);
        Assert.True(raw.UseDurableReplay); // Observer collection cannot mutate the declaration.
    }

    sealed record Fixture(IEventProjector Projector, IEvent Source, IEventSourceActorDbContext Store, IDurableReplayQueue Queue);
    static Fixture Create(string owner, bool includeOwner = true)
    {
        var db = Substitute.For<IDbContextFactory>();
        var store = Substitute.For<IEventSourceActorDbContext>();
        var queue = Substitute.For<IDurableReplayQueue>();
        var options = new EventProjectorReliabilityOptions
        { FencedExecutionEnabled = true, DurableProjectorAllowlist = includeOwner ? FinancialJetStreamPolicy.DurableProjectors : [] };
        var download = Substitute.For<IDownloadLogCommandContext>();
        download.DbFactory.Returns(db); download.DbEventSource.Returns(store); download.DurableReplayQueue.Returns(queue);
        download.Logger.Returns(Substitute.For<ILogger<DownloadLogCommandActor>>());
        var securities = Substitute.For<IFuturesContractCommandContext>();
        securities.DbFactory.Returns(db); securities.DbEventSource.Returns(store); securities.DurableReplayQueue.Returns(queue);
        securities.Logger.Returns(Substitute.For<ILogger<FuturesContractCommandActor>>());
        var handoff = Substitute.For<IStrategyExecutionHandoffCommandContext>();
        handoff.DbEventSource.Returns(store); handoff.DurableReplayQueue.Returns(queue);
        handoff.Logger.Returns(Substitute.For<ILogger<StrategyExecutionHandoffCommandActor>>());
        (IEventProjector projector, Type eventType) = owner switch
        {
            "BrokerAccountEventProjector" => ((IEventProjector)new BrokerAccountEventProjector(Substitute.For<IBrokerAccountProjectionWriter>(), queue,
                store, Substitute.For<ILogger<BrokerAccountEventProjector>>(), Substitute.For<ITradeBroker>(), Substitute.For<IActorService>(), options), typeof(BrokerAccountOperationAppliedEvent)),
            "DownloadLogEventProjector" => ((IEventProjector)new DownloadLogEventProjector(download, options), typeof(MarketDataDownloadLogInsertedEvent)),
            "FuturesContractEventProjector" => ((IEventProjector)new FuturesContractEventProjector(securities, options), typeof(FuturesContractAddedEvent)),
            "FuturesItiSignalEventProjector" => ((IEventProjector)new FuturesItiSignalEventProjector(db, queue, store,
                Substitute.For<ILogger<FuturesItiSignalEventProjector>>(), options), typeof(FuturesItiSignalGeneratedEvent)),
            "StrategyExecutionHandoffEventProjector" => ((IEventProjector)new StrategyExecutionHandoffEventProjector(handoff, options), typeof(StrategyExecutionHandoffStateSnapshottedEvent)),
            _ => throw new ArgumentOutOfRangeException(nameof(owner))
        };
        // Only admission metadata is inspected; these are not claimed to be valid business payloads.
        var source = (IEvent)Activator.CreateInstance(eventType)!;
        eventType.GetProperty(nameof(IEvent.EventId))!.SetValue(source, 714L);
        return new(projector, source, store, queue);
    }

    static EventProjectorExecutionStateReadModel State(IEvent source, string owner, EventProjectorOutcomeType outcome)
    {
        var utc = new DateTime(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
        return new(source.EventId, "Owner", owner, false, 1, outcome,
            outcome == EventProjectorOutcomeType.Completed ? EventProjectorStageType.Completed : EventProjectorStageType.ApplyProjection,
            "", utc, utc, 0, source.GetType().Name, 1, null, null, 1, null, null, "", EventProjectorStageType.None, utc);
    }
}
