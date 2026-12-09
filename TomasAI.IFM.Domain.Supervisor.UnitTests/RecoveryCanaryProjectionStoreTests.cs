using TomasAI.IFM.Domain.Supervisor.Recovery;
using TomasAI.IFM.Domain.Supervisor.Recovery.Event.Projection;
using TomasAI.IFM.Domain.Supervisor.Shared.Recovery;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Supervisor.UnitTests;

public sealed class RecoveryCanaryProjectionStoreTests
{
    [Fact]
    public void Registered_canary_exposes_exact_process_local_contract_without_claiming_durable_completion()
    {
        var store = new RecoveryCanaryProjectionStore();
        var runtime = new SupervisorRuntimeContext();
        runtime.RegisterProjector(store);
        var plan = runtime.CaptureProjectionContractPlan();
        Assert.Empty(plan.UnavailableProjectors);
        var contract = Assert.Single(plan.Contracts);
        Assert.Equal(typeof(RecoveryCanaryAcceptedEvent), contract.SourceEventType);
        Assert.Equal(RecoveryCanaryAcceptedEvent.Actor, contract.ProjectorName);
        Assert.False(contract.UseDurableReplay);
        Assert.False(contract.PublishTerminalEvent);
        Assert.Equal(EventProjectionIdempotencyStrategy.NaturalKeyMutation, contract.IdempotencyStrategy);
        Assert.False(typeof(IRequireDurableProjection).IsAssignableFrom(typeof(RecoveryCanaryAcceptedEvent)));
        Assert.False(typeof(IRequireDurableProjection).IsAssignableFrom(typeof(RecoveryCanaryRecordedEvent)));
        Assert.False(store.CaptureSupervisorSnapshot().IsReady); // Reading the plan cannot start the target.
    }

    [Fact]
    public void Projection_requires_exact_generation_value_date_and_dataset()
    {
        var store = new RecoveryCanaryProjectionStore();
        store.SetRunning(true);
        var eventData = NewEvent();
        store.Project(eventData);

        Assert.True(store.TryGet(eventData.CorrelationId, eventData.GenerationId,
            eventData.ValueDate, eventData.Dataset, out _));
        Assert.False(store.TryGet(eventData.CorrelationId, Guid.NewGuid(),
            eventData.ValueDate, eventData.Dataset, out _));
        Assert.False(store.TryGet(eventData.CorrelationId, eventData.GenerationId,
            eventData.ValueDate.AddDays(1), eventData.Dataset, out _));
        Assert.False(store.TryGet(eventData.CorrelationId, eventData.GenerationId,
            eventData.ValueDate, "OTHER", out _));
        store.SetRunning(false);
        Assert.False(store.TryGet(eventData.CorrelationId, eventData.GenerationId,
            eventData.ValueDate, eventData.Dataset, out _));
    }

    [Fact]
    public void Projection_evicts_oldest_correlation_when_capacity_is_reached()
    {
        var store = new RecoveryCanaryProjectionStore();
        store.SetRunning(true);
        var first = NewEvent();
        store.Project(first);
        for (var index = 0; index < 256; index++) store.Project(NewEvent());

        Assert.False(store.TryGet(first.CorrelationId, first.GenerationId,
            first.ValueDate, first.Dataset, out _));
        Assert.Equal(257, store.CaptureSupervisorSnapshot().RecoveryEventsDiscovered);
    }

    private static RecoveryCanaryAcceptedEvent NewEvent() => new()
    {
        CorrelationId = Guid.NewGuid(),
        GenerationId = Guid.NewGuid(),
        ValueDate = new DateOnly(2026, 9, 30),
        Dataset = "GLBX.MDP3"
    };
}
