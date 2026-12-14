using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

// The existing fixture creates and destroys its own uniquely identified PG/NATS
// resources. It never connects to the public Backtesting target.
public sealed class EventProjectorClaimFirstPostgresTests(EventSourceActorSnapshotRangeFixture fixture)
    : IClassFixture<EventSourceActorSnapshotRangeFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_admitted_state_completes_once_and_reopen_duplicate_does_not_reapply(bool admitted)
    {
        var source = await Source();
        var name = Name();
        var applies = 0;
        var descriptor = Descriptor(() => { applies++; return Task.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied)); });
        var engine = Engine(name);
        if (admitted) await engine.InitializeAsync(source, descriptor, false);
        Assert.False((await engine.ExecuteAsync(source, descriptor)).IsDeferred);
        var completed = await State(source, name);
        Assert.Equal(EventProjectorOutcomeType.Completed, completed.Outcome);
        Assert.Null(completed.ExecutionToken);
        Assert.False((await Engine(name).ExecuteAsync(source, descriptor)).IsDeferred);
        Assert.Equal(1, applies);
        Assert.Equal(completed, await State(source, name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Live_lease_is_respected_and_expired_lease_is_recovered(bool expired)
    {
        var source = await Source();
        var name = Name();
        var applies = 0;
        var descriptor = Descriptor(() => { applies++; return Task.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied)); });
        await Engine(name).InitializeAsync(source, descriptor, false);
        var previous = await fixture.ActorEventDb.TryClaimEventProjectorExecutionAsync(new(source.EventId, name, Guid.NewGuid(),
            DateTime.UtcNow.AddMinutes(expired ? -3 : 0), TimeSpan.FromMinutes(2)));
        Assert.NotNull(previous);
        Assert.False((await Engine(name).ExecuteAsync(source, descriptor)).IsDeferred);
        Assert.Equal(expired ? 1 : 0, applies);
        var after = await State(source, name);
        if (expired) Assert.Equal(EventProjectorOutcomeType.Completed, after.Outcome);
        else Assert.Equal(previous, after);
    }

    [Fact]
    public async Task Projection_fault_keeps_retry_state_and_new_engine_replays_under_a_new_fence()
    {
        var source = await Source();
        var name = Name();
        var original = new IOException("Injected actual engine target failure");
        var descriptor = Descriptor(() => Task.FromException<EventProjectionApplyResult>(original));
        await Engine(name).InitializeAsync(source, descriptor, false);
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => Engine(name).ExecuteAsync(source, descriptor)));
        var failed = await State(source, name);
        Assert.Equal(EventProjectorOutcomeType.Retrying, failed.Outcome);
        Assert.Null(failed.ExecutionToken);
        Assert.Equal(1, failed.RetryCount);
        await Task.Delay(30); // The private fixture uses a 1ms retry delay.
        var calls = 0;
        var recovery = Descriptor(() => { calls++; return Task.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied)); });
        Assert.False((await Engine(name).ExecuteAsync(source, recovery)).IsDeferred);
        Assert.Equal(1, calls);
        var completed = await State(source, name);
        Assert.Equal(EventProjectorOutcomeType.Completed, completed.Outcome);
        Assert.True(completed.Revision > failed.Revision);
    }

    [Fact]
    public async Task Earlier_stream_work_still_defers_later_delivery_until_prior_terminal_checkpoint()
    {
        var stream = $"ClaimFirst.{Guid.NewGuid():N}";
        var saved = await fixture.ActorEventDb.SaveEventsAsync(stream, Guid.NewGuid(), new DomainEventCollection([NewEvent(), NewEvent()]));
        var sources = saved.OrderBy(e => e.EventId).ToArray();
        var name = Name();
        var applied = new List<long>();
        var descriptor = new EventProjectionDescriptor(typeof(FuturesRsiSignalGeneratedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            (e, _) => { applied.Add(e.EventId); return ValueTask.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied)); },
            _ => null, (_, _) => null, publishTerminalEvent: false);
        var engine = Engine(name);
        foreach (var source in sources) await engine.InitializeAsync(source, descriptor, false);
        var deferred = await engine.ExecuteAsync(sources[1], descriptor);
        Assert.True(deferred.IsDeferred);
        Assert.Equal("stream-order", deferred.Reason);
        Assert.Empty(applied);
        await engine.ExecuteAsync(sources[0], descriptor);
        await Engine(name).ExecuteAsync(sources[1], descriptor);
        Assert.Equal(sources.Select(e => e.EventId), applied);
    }

    EventProjectorExecutionEngine Engine(string name) => new(fixture.ActorEventDb,
        new() { FencedExecutionEnabled = true, InitialReplayDelay = TimeSpan.FromMilliseconds(1) },
        "ClaimFirstActor", name, (_, _) => ValueTask.CompletedTask, () => { }, NullLogger.Instance);
    static EventProjectionDescriptor Descriptor(Func<Task<EventProjectionApplyResult>> apply) => new(typeof(FuturesRsiSignalGeneratedEvent),
        EventProjectionIdempotencyStrategy.NaturalKeyMutation, (_, _) => new ValueTask<EventProjectionApplyResult>(apply()), _ => null, (_, _) => null, publishTerminalEvent: false);
    async Task<EventProjectorExecutionStateReadModel> State(IEvent source, string name) =>
        (await fixture.ActorEventDb.GetEventProjectorExecutionStateAsync(new(source.EventId, name)))!;
    async Task<IEvent> Source() => (await fixture.ActorEventDb.SaveEventsAsync($"ClaimFirst.{Guid.NewGuid():N}", Guid.NewGuid(), new DomainEventCollection([NewEvent()]))).Single();
    static string Name() => $"ClaimFirst.{Guid.NewGuid():N}";
    static FuturesRsiSignalGeneratedEvent NewEvent() => new()
    {
        EntityId = new("ESU6", new DateOnly(2026, 8, 5), TimeFrameType.Daily, 14),
        CreatedOn = DateTime.UtcNow, CreatedBy = "claim-first-private-fixture"
    };
}
