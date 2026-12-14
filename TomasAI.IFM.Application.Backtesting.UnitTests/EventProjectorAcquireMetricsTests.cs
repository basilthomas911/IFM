using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

[CollectionDefinition("Projector acquisition metrics", DisableParallelization = true)]
public sealed class ProjectorAcquisitionMetricsCollection;

[Collection("Projector acquisition metrics")]
public sealed class EventProjectorAcquireMetricsTests
{
    [Fact]
    public void Disabled_listener_performs_no_timestamp_sampling()
    {
        Assert.Equal(0, EventProjectorMetrics.GetAcquireTimestamp());
        EventProjectorMetrics.RecordAcquire("AcquireProbe", "initialize", "completed", 0);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("initialize-failure")]
    [InlineData("claim-failure")]
    [InlineData("not-acquired")]
    public async Task Actual_engine_reports_bounded_operation_outcomes_without_altering_store_calls(string outcome)
    {
        var records = new ConcurrentQueue<Dictionary<string,string>>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Meter.Name == EventProjectorMetrics.MeterName && instrument.Name == "ifm.event_projector.acquire.duration") owner.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            Assert.True(double.IsFinite(value) && value >= 0);
            var record = new Dictionary<string,string>(); foreach (var tag in tags) record.Add(tag.Key, tag.Value!.ToString()!);
            if (record.GetValueOrDefault("projector") == "AcquireProbe") records.Enqueue(record);
        });
        listener.Start();
        var store = Substitute.For<IEventSourceActorDbContext>(); var now = new DateTime(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
        var state = new EventProjectorExecutionStateReadModel(11, "Actor", "AcquireProbe", false, 0,
            EventProjectorOutcomeType.Processing, EventProjectorStageType.PersistCompletion, "", now, now,
            1, nameof(DomainEvent), 0, Guid.NewGuid(), now.AddMinutes(1), 0, null, null, "", EventProjectorStageType.ApplyProjection, now);
        var original = new IOException("Exact acquisition failure");
        store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>())
            .Returns(_ => outcome == "initialize-failure" ? Task.FromException<EventProjectorExecutionStateReadModel?>(original) : Task.FromResult<EventProjectorExecutionStateReadModel?>(state));
        store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>())
            .Returns(_ => outcome == "claim-failure" ? Task.FromException<EventProjectorExecutionStateReadModel?>(original)
                : Task.FromResult<EventProjectorExecutionStateReadModel?>(outcome == "not-acquired" ? null : state));
        store.TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(state with { Outcome = EventProjectorOutcomeType.Completed, Stage = EventProjectorStageType.Completed });
        var descriptor = new EventProjectionDescriptor(typeof(DomainEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            (_, _) => throw new InvalidOperationException("Already applied"), _ => null, (_, _) => null, publishTerminalEvent:false);
        var engine = new EventProjectorExecutionEngine(store, new() { FencedExecutionEnabled = true }, "Actor", "AcquireProbe", (_, _) => ValueTask.CompletedTask, () => { }, NullLogger.Instance);
        if (outcome == "initialize-failure") Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => engine.InitializeAsync(new DomainEvent { EventId = 11 }, descriptor, false)));
        else if (outcome.EndsWith("failure")) Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => engine.ExecuteAsync(new DomainEvent { EventId = 11 }, descriptor)));
        else await engine.ExecuteAsync(new DomainEvent { EventId = 11 }, descriptor);
        var observed = records.ToArray(); Assert.Single(observed);
        Assert.All(observed, record => Assert.Equal(new[] { "operation", "outcome", "projector" }, record.Keys.Order().ToArray()));
        if (outcome == "initialize-failure") Assert.Contains(observed, record => record["operation"] == "initialize" && record["outcome"] == "failed");
        if (outcome != "initialize-failure") Assert.Contains(observed, record => record["operation"] == "claim" && record["outcome"] == (outcome == "claim-failure" ? "failed" : outcome == "not-acquired" ? "not-acquired" : "acquired"));
        await store.Received(outcome is "not-acquired" or "initialize-failure" ? 1 : 0).GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>());
        await store.Received(outcome == "initialize-failure" ? 0 : 1).TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>());
        await store.Received(outcome == "success" ? 1 : 0).TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task Throwing_acquire_listener_cannot_change_claim_success_or_replace_original_SQL_failure()
    {
        var before = EventProjectorMetrics.AcquireEmissionFailures; using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Name == "ifm.event_projector.acquire.duration") owner.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((_, _, _, _) => throw new IOException("Untrusted acquire listener")); listener.Start();
        foreach (var fail in new[] { false, true })
        {
            var store = Substitute.For<IEventSourceActorDbContext>(); var now = new DateTime(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
            var state = new EventProjectorExecutionStateReadModel(12, "Actor", "AcquireShield", false, 0,
                EventProjectorOutcomeType.Processing, EventProjectorStageType.PersistCompletion, "", now, now,
                1, nameof(DomainEvent), 0, Guid.NewGuid(), now.AddMinutes(1), 0, null, null, "", EventProjectorStageType.ApplyProjection, now);
            var original = new IOException("Original SQL failure");
            store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>()).Returns(state);
            store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>())
                .Returns(_ => fail ? Task.FromException<EventProjectorExecutionStateReadModel?>(original) : Task.FromResult<EventProjectorExecutionStateReadModel?>(state));
            store.TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
                .Returns(state with { Outcome = EventProjectorOutcomeType.Completed, Stage = EventProjectorStageType.Completed });
            var descriptor = new EventProjectionDescriptor(typeof(DomainEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
                (_, _) => throw new InvalidOperationException("Already applied"), _ => null, (_, _) => null, publishTerminalEvent:false);
            var engine = new EventProjectorExecutionEngine(store, new() { FencedExecutionEnabled = true }, "Actor", "AcquireShield", (_, _) => ValueTask.CompletedTask, () => { }, NullLogger.Instance);
            if (fail) Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => engine.ExecuteAsync(new DomainEvent { EventId = 12 }, descriptor)));
            else await engine.ExecuteAsync(new DomainEvent { EventId = 12 }, descriptor);
            await store.Received(1).TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>());
            await store.Received(fail ? 0 : 1).TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        }
        Assert.True(EventProjectorMetrics.AcquireEmissionFailures >= before + 2);
    }
}
