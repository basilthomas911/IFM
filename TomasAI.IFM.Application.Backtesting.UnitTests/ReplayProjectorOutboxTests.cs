using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Actual dispatcher and causal registry with a controlled storage
/// boundary. These tests do not qualify a historical trading scenario.</summary>
public sealed class ReplayProjectorOutboxTests
{
    public sealed record Completion : DomainEvent, ICompleteEvent;

    [Theory]
    [InlineData("Committed")]
    [InlineData("FenceLost")]
    [InlineData("Ambiguous")]
    public async Task Execution_registers_effect_before_transaction_and_only_verified_rejection_releases_it(string outcome)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), generation);
        var barrier = new ReplayCausalBarrier(generation); var work = new ReplayCausalWorkRegistry(clock, barrier);
        work.RequireFrames(); var root = barrier.BeginFrame(generation, 1);
        var store = Substitute.For<IEventSourceActorDbContext>(); var now = DateTime.UtcNow;
        var state = new EventProjectorExecutionStateReadModel(1, "ReplayActor", "ReplayOutboxTest", false, 1,
            EventProjectorOutcomeType.Processing, EventProjectorStageType.PublishCompletedEvent, "", now, now,
            1, nameof(DomainEvent), 0, Guid.NewGuid(), now.AddMinutes(1), 0, null, null, "",
            EventProjectorStageType.ApplyProjection, now);
        store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<EventProjectorExecutionStateReadModel?>(state));
        store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<EventProjectorExecutionStateReadModel?>(state));
        var transactionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactionResult = new TaskCompletionSource<EventProjectorExecutionStateReadModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TryTerminalizeEventProjectorExecutionWithOutboxAsync(Arg.Any<EventProjectorStateTransition>(),
            Arg.Any<EventProjectorOutboxMessage>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Assert.Equal(2, barrier.OutstandingCount);
            transactionEntered.SetResult(); return transactionResult.Task;
        });
        var engine = new EventProjectorExecutionEngine(store, new EventProjectorReliabilityOptions
            { FencedExecutionEnabled = true, TransactionalOutboxEnabled = true }, "ReplayActor", "ReplayOutboxTest",
            (_, _) => throw new InvalidOperationException("Outbox must own publication."), () => { }, NullLogger.Instance, clock, work);
        var descriptor = new EventProjectionDescriptor(typeof(DomainEvent), EventProjectionIdempotencyStrategy.TargetReceipt,
            (_, _) => throw new InvalidOperationException("Projection already completed."),
            _ => new Completion { Subject = new(ActorType.Notify, "OutboxTest", "Completed", "ES") }, (_, _) => null);
        using (work.EnterRoot(root))
        {
            var running = engine.ExecuteAsync(new DomainEvent { EventId = 1 }, descriptor);
            await transactionEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (outcome == "Ambiguous") transactionResult.SetException(new IOException("Commit outcome unavailable."));
            else transactionResult.SetResult(outcome == "Committed" ? state with
                { Stage = EventProjectorStageType.Completed, Outcome = EventProjectorOutcomeType.Completed } : null);
            if (outcome == "Committed") await running.WaitAsync(TimeSpan.FromSeconds(3));
            else if (outcome == "Ambiguous") await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(TimeSpan.FromSeconds(3)));
            else await Assert.ThrowsAsync<InvalidOperationException>(() => running.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(outcome == "FenceLost" ? 0 : 1, barrier.OutstandingCount);
        Assert.Null(clock.ReplayFrameId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Outbox_work_is_released_only_after_publication_and_durable_published_marker(bool markerSucceeds, bool publishFails)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, generation); var barrier = new ReplayCausalBarrier(generation);
        var work = new ReplayCausalWorkRegistry(clock, barrier); work.RequireFrames();
        var root = barrier.BeginFrame(generation, 1);
        EventTypeRegistry.Default.Register<DomainEvent>("backtesting.projector-test/v1", typeof(DomainEvent).AssemblyQualifiedName!);
        EventProjectorOutboxMessage payload;
        using (work.EnterRoot(root))
        {
            var value = new DomainEvent { Subject = new(ActorType.Notify, "OutboxTest", "Completed", "ES"), Id = Guid.NewGuid() };
            MessageOrigins.ForPublication(value, clock);
            payload = EventProjectorOutboxSerializer.Serialize(value,
                new EventProjectorEffectIdentity("ReplayOutboxTest", 1, EventProjectorEffectKind.CompletedPublication));
            work.PrepareEffect(payload.Origin, "projector-outbox/" + payload.MessageId,
                EventProjectorOutboxSerializer.ReplayPayloadHash(payload.EventTypeName, payload.EventPayload))!.ConfirmCommitted();
        }
        root.CompleteAfterDurableEffectsRegistered();
        var row = new EventProjectorOutboxReadModel("ReplayOutboxTest", 1, EventProjectorEffectKind.CompletedPublication,
            payload.MessageId, payload.EventTypeName, payload.EventPayload, EventProjectorOutboxStatus.Pending, 1,
            null, DateTime.UtcNow, null, "", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(1), payload.Origin);
        var store = Substitute.For<IEventSourceActorDbContext>();
        store.ClaimEventProjectorOutboxAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<EventProjectorOutboxReadModel>>([row]));
        var markerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var markerRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.MarkEventProjectorOutboxPublishedAsync(row, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { markerEntered.TrySetResult(); return markerRelease.Task; });
        var publications = 0;
        await using var dispatcher = new EventProjectorOutboxDispatcher(store, new EventProjectorReliabilityOptions(), "ReplayOutboxTest",
            (value, _) =>
            {
                Assert.Equal(root.FrameId, clock.ReplayFrameId); Assert.Equal(at, clock.GetUtcNow());
                Assert.Equal(payload.Origin, MessageOrigins.Get(value));
                Interlocked.Increment(ref publications);
                return publishFails ? ValueTask.FromException(new IOException("Injected publication failure")) : ValueTask.CompletedTask;
            }, NullLogger.Instance, replayEffects: work);
        var running = dispatcher.DispatchBatchAsync();
        if (!publishFails)
        {
            await markerEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, barrier.OutstandingCount);
            markerRelease.SetResult(markerSucceeds);
        }
        await running.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, publications);
        Assert.Equal(!publishFails && markerSucceeds ? 0 : 1, barrier.OutstandingCount);
        Assert.Null(clock.ReplayFrameId);
    }
}
