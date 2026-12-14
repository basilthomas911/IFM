using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class EventProjectorClaimFirstTests
{
    [Theory]
    [InlineData("ready")]
    [InlineData("missing")]
    [InlineData("terminal")]
    [InlineData("busy")]
    [InlineData("not-ready")]
    [InlineData("stream-order")]
    public async Task Claim_uses_fresh_authority_and_only_initializes_an_absent_row(string scenario)
    {
        var store = Substitute.For<IEventSourceActorDbContext>();
        var state = State();
        var claims = 0;
        store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>())
            .Returns(_ => scenario == "ready" || scenario == "missing" && ++claims > 1 ? state : null);
        var current = scenario switch
        {
            "missing" => null,
            "terminal" => state with { Outcome = EventProjectorOutcomeType.Completed, Stage = EventProjectorStageType.Completed },
            "busy" => state with { ExecutionToken = Guid.NewGuid(), LeaseExpiresAtUtc = DateTime.UtcNow.AddMinutes(1) },
            _ => state with { ExecutionToken = null, LeaseExpiresAtUtc = null }
        };
        store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>()).Returns(current);
        store.TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>()).Returns(state);
        store.HasEarlierUnresolvedEventProjectorExecutionAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>()).Returns(scenario == "stream-order");
        store.TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(state with { Outcome = EventProjectorOutcomeType.Completed, Stage = EventProjectorStageType.Completed });
        var result = await Engine(store).ExecuteAsync(new DomainEvent { EventId = 11 }, Descriptor());
        Assert.Equal(scenario is "not-ready" or "stream-order", result.IsDeferred);
        if (result.IsDeferred) Assert.Equal(scenario == "stream-order" ? "stream-order" : "claim-not-ready", result.Reason);
        await store.Received(scenario == "missing" ? 2 : 1).TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>());
        await store.Received(scenario == "ready" ? 0 : scenario == "missing" ? 2 : 1).GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>());
        await store.Received(scenario == "missing" ? 1 : 0).TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>());
        await store.Received(scenario is "ready" or "missing" ? 1 : 0).TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Claim_fault_or_cancellation_cannot_fall_through_to_initialization(bool cancel)
    {
        var store = Substitute.For<IEventSourceActorDbContext>();
        Exception original = cancel ? new OperationCanceledException() : new IOException("Claim persistence fault");
        store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<EventProjectorExecutionStateReadModel?>(original));
        var actual = await Record.ExceptionAsync(() => Engine(store).ExecuteAsync(new DomainEvent { EventId = 11 }, Descriptor()));
        Assert.Same(original, actual);
        await store.DidNotReceive().GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>());
        await store.DidNotReceive().TryCreateEventProjectorExecutionStateAsync(Arg.Any<EventProjectorExecutionStateReadModel>(), Arg.Any<CancellationToken>());
    }

    static EventProjectorExecutionEngine Engine(IEventSourceActorDbContext store) => new(store, new() { FencedExecutionEnabled = true }, "Actor", "ClaimProbe", (_, _) => ValueTask.CompletedTask, () => { }, NullLogger.Instance);
    static EventProjectionDescriptor Descriptor() => new(typeof(DomainEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
        (_, _) => throw new InvalidOperationException("PersistCompletion must not reapply"), _ => null, (_, _) => null, publishTerminalEvent: false);
    static EventProjectorExecutionStateReadModel State()
    {
        var now = DateTime.UtcNow;
        return new(11, "Actor", "ClaimProbe", false, 0, EventProjectorOutcomeType.Processing, EventProjectorStageType.PersistCompletion, "", now, now,
            1, nameof(DomainEvent), 1, Guid.NewGuid(), now.AddMinutes(1), 0, null, null, "", EventProjectorStageType.ApplyProjection, now);
    }
}
