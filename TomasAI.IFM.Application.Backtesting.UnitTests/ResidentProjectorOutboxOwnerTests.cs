using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ResidentProjectorOutboxOwnerTests
{
    public sealed record Completion : DomainEvent, ICompleteEvent;

    [Fact]
    public async Task Shared_engine_publications_use_the_explicit_processing_runs_clock()
    {
        var db = Substitute.For<IEventSourceActorDbContext>(); var now = DateTime.UtcNow;
        var state = new EventProjectorExecutionStateReadModel(1, "ReplayActor", "ResidentOwners", false, 1,
            EventProjectorOutcomeType.Processing, EventProjectorStageType.PublishCompletedEvent, "", now, now,
            1, nameof(DomainEvent), 0, Guid.NewGuid(), now.AddMinutes(1), 0, null, null, "",
            EventProjectorStageType.ApplyProjection, now);
        db.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(), Arg.Any<CancellationToken>()).Returns(state);
        db.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(), Arg.Any<CancellationToken>()).Returns(state);
        var publications = new List<EventProjectorOutboxMessage>();
        db.TryTerminalizeEventProjectorExecutionWithOutboxAsync(Arg.Any<EventProjectorStateTransition>(), Arg.Any<EventProjectorOutboxMessage>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(call => { publications.Add(call.Arg<EventProjectorOutboxMessage>()!); return state with { Stage = EventProjectorStageType.Completed, Outcome = EventProjectorOutcomeType.Completed }; });
        ReplayTimeProvider? selected = null;
        var engine = new EventProjectorExecutionEngine(db, new() { FencedExecutionEnabled = true, TransactionalOutboxEnabled = true },
            "ReplayActor", "ResidentOwners", (_, _) => throw new InvalidOperationException("Outbox owns publication."), () => { }, NullLogger.Instance, TimeProvider.System)
            { BusinessClockAccessor = () => selected ?? throw new InvalidOperationException("No explicit processing Run.") };
        var descriptor = new EventProjectionDescriptor(typeof(DomainEvent), EventProjectionIdempotencyStrategy.TargetReceipt,
            (_, _) => throw new InvalidOperationException("Already projected."), _ => new Completion(), (_, _) => null);
        var runs = new[] { Guid.NewGuid(), Guid.NewGuid() };
        foreach (var run in runs)
        {
            selected = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(run, 1));
            var barrier = new ReplayCausalBarrier(selected.Identity); var work = new ReplayCausalWorkRegistry(selected, barrier);
            work.RequireFrames(); var root = barrier.BeginFrame(selected.Identity, 1);
            using (work.EnterRoot(root)) await engine.ExecuteAsync(new DomainEvent { EventId = 1 }, descriptor);
            root.CompleteAfterDurableEffectsRegistered(); selected = null;
        }
        Assert.Equal(runs, publications.Select(p => p.Origin!.RunId!.Value));
        Assert.All(publications, p => Assert.NotNull(p.Origin!.ReplayFrameId));
    }

    [Fact]
    public async Task Empty_registered_roster_does_not_query_ambient_or_latest_database()
    {
        var source = new Owners(); var db = Substitute.For<IEventSourceActorDbContext>();
        await using var dispatcher = Create(db, source);
        source.Current.Value = Guid.NewGuid();
        Assert.Equal(0, await dispatcher.DispatchBatchAsync());
        Assert.Empty(db.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Claim_publication_marker_and_retry_keep_each_original_owner(bool publicationFails)
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); var source = new Owners(first, second);
        var db = Substitute.For<IEventSourceActorDbContext>(); var claims = new List<Guid>(); var marks = new List<Guid>();
        var payload = EventProjectorOutboxSerializer.Serialize(new Completion(), new("ResidentOwners", 1, EventProjectorEffectKind.CompletedPublication));
        var row = new EventProjectorOutboxReadModel("ResidentOwners", 1, EventProjectorEffectKind.CompletedPublication,
            payload.MessageId, payload.EventTypeName, payload.EventPayload, EventProjectorOutboxStatus.Pending, 1,
            null, DateTime.UtcNow, null, "", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(1), payload.Origin);
        db.ClaimEventProjectorOutboxAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Task.Yield(); claims.Add(source.Current.Value!.Value); return (IReadOnlyList<EventProjectorOutboxReadModel>)[row]; });
        db.MarkEventProjectorOutboxPublishedAsync(row, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Task.Yield(); marks.Add(source.Current.Value!.Value); return true; });
        db.ReleaseEventProjectorOutboxAsync(row, Arg.Any<EventProjectorOutboxStatus>(), Arg.Any<DateTime?>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Task.Yield(); marks.Add(source.Current.Value!.Value); return true; });
        var published = new List<Guid>();
        await using var dispatcher = Create(db, source, async (_, _) =>
        {
            await Task.Yield(); published.Add(source.Current.Value!.Value);
            if (publicationFails) throw new IOException("controlled publication failure");
        });
        Assert.Equal(1, await dispatcher.DispatchBatchAsync());
        Assert.Equal(new[] { first, second }, claims); Assert.Equal(claims, published); Assert.Equal(claims, marks);
        Assert.Equal(2, source.Disposed); Assert.Null(source.Current.Value);
    }

    [Fact]
    public async Task Shared_worker_does_not_inherit_bootstrap_run_and_joins_captured_batch_on_stop()
    {
        var source = new Owners(Guid.NewGuid()) { RequireUnscopedCapture = true };
        var db = Substitute.For<IEventSourceActorDbContext>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        db.ClaimEventProjectorOutboxAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { Assert.Equal(source.Ids[0], source.Current.Value); entered.TrySetResult(); await release.Task; return (IReadOnlyList<EventProjectorOutboxReadModel>)Array.Empty<EventProjectorOutboxReadModel>(); });
        await using var dispatcher = Create(db, source);
        source.Current.Value = Guid.NewGuid();
        await dispatcher.StartAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var stopping = dispatcher.StopAsync(); Assert.False(stopping.IsCompleted); Assert.Equal(0, source.Disposed);
        release.SetResult(); await stopping.WaitAsync(TimeSpan.FromSeconds(3)); Assert.Equal(1, source.Disposed);
    }

    static EventProjectorOutboxDispatcher Create(IEventSourceActorDbContext db, Owners owners,
        Func<IEvent, CancellationToken, ValueTask>? publish = null)
        => new(db, new(), "ResidentOwners", publish ?? ((_, _) => ValueTask.CompletedTask), NullLogger.Instance, replayEffects: owners);

    sealed class Owners(params Guid[] ids) : IReplayIndependentRunSource, IReplayDurableEffectTracker
    {
        public Guid[] Ids { get; } = ids;
        public readonly AsyncLocal<Guid?> Current = new();
        public bool RequireUnscopedCapture; public int Disposed;
        public IReadOnlyList<IReplayIndependentRunLease> CaptureIndependentRuns(string owner)
        { if (RequireUnscopedCapture) Assert.Null(Current.Value); return Ids.Select(id => (IReplayIndependentRunLease)new Lease(this, id)).ToArray(); }
        public IReplayStagedEffect? PrepareEffect(MessageOrigin? origin, string id, string hash) => null;
        public IReplayStagedEffect? ClaimCommittedEffect(MessageOrigin? origin, string id, string hash) => null;
        sealed class Lease(Owners owner, Guid id) : IReplayIndependentRunLease
        {
            public Guid RunId => id;
            public IDisposable Enter() { var old = owner.Current.Value; owner.Current.Value = id; return new Scope(() => owner.Current.Value = old); }
            public void Dispose() => Interlocked.Increment(ref owner.Disposed);
        }
        sealed class Scope(Action restore) : IDisposable { public void Dispose() => restore(); }
    }
}
