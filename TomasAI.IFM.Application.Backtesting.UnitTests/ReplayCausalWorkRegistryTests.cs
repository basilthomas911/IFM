using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Technical graph tests; no transport, durable store or strategy is simulated as qualified.</summary>
public sealed class ReplayCausalWorkRegistryTests
{
    [Fact]
    public async Task Explicit_startup_budget_retains_settled_receipts_fences_duplicates_and_resets_for_next_frame()
    {
        var f=new Fixture(maximumMessages:2);var notify=new ActorSubject(ActorType.Notify,"Source","Changed","42");
        using(f.Registry.EnterRoot(f.Root))
        {
            f.Registry.ConfigureFrameReceiptLimit(f.Root,3);
            var origin=f.Capture();var first=f.Registry.PreparePublication(origin,notify,Hash)!;first.ConfirmPublished();
            for(var index=0;index<2;index++)f.Registry.PreparePublication(f.Capture(),notify,Hash)!.ConfirmPublished();
            Assert.Same(first,f.Registry.PreparePublication(origin,notify,Hash));
            Assert.Throws<InvalidOperationException>(()=>f.Registry.PreparePublication(origin,notify,new string('2',64)));
            Assert.Throws<InvalidOperationException>(()=>f.Registry.PreparePublication(f.Capture(),notify,Hash));
            Assert.Throws<InvalidOperationException>(()=>f.Registry.ConfigureFrameReceiptLimit(f.Root,100_000));
            var usage=f.Registry.CaptureUsage();Assert.Equal(3,usage.PeakRetainedReceipts);Assert.Equal(3,usage.SettledReceipts);
            Assert.Equal(0,usage.PendingReceipts);Assert.Equal(3,usage.FrameReceiptLimit);Assert.Equal(2,usage.DefaultReceiptLimit);
        }
        f.Root.CompleteAfterDurableEffectsRegistered();await f.Barrier.WaitForQuiescenceAsync(default);
        var next=f.Barrier.BeginFrame(f.Generation,2);
        using(f.Registry.EnterRoot(next))
        {
            Assert.Equal(2,f.Registry.CaptureUsage().FrameReceiptLimit);
            for(var index=0;index<2;index++)f.Registry.PreparePublication(f.Capture(),notify,Hash)!.ConfirmPublished();
            Assert.Throws<InvalidOperationException>(()=>f.Registry.PreparePublication(f.Capture(),notify,Hash));
        }
        next.CompleteAfterDurableEffectsRegistered();await f.Barrier.WaitForQuiescenceAsync(default);
    }
    [Fact]
    public void Exact_receiving_side_proof_resolves_an_uncertain_publication_without_waiting_for_a_lost_sender_ack()
    {
        var f = new Fixture(); MessageOrigin origin;
        using (f.Registry.EnterRoot(f.Root))
        {
            origin = f.Capture();
            _ = f.Registry.PreparePublication(origin, Source, Hash); // Sender acknowledgement was lost.
        }
        f.Root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(2, f.Barrier.OutstandingCount);
        var arrival = f.Registry.AdmitPublication(origin, Source, Hash, [Target("A")])!;
        arrival.ConfirmAdmitted(); Assert.Equal(1, f.Barrier.OutstandingCount);
        f.Registry.CompleteProcessing(new Message(origin, Target("A")), true);
        Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    const string Hash = "1111111111111111111111111111111111111111111111111111111111111111";
    static ActorSubject Source => new(ActorType.Event, "Source", "Changed", "42");
    static ActorSubject Target(string name) => new(ActorType.Event, name, "Changed", "42");
    sealed class Fixture
    {
        internal readonly ReplayGeneration Generation = new(Guid.NewGuid(), 1);
        internal readonly ReplayTimeProvider Clock;
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayCausalBarrier.Work Root;
        internal Fixture(int maximumWork = 1000, int maximumMessages = 100)
        {
            Clock = new(At, Generation); Barrier = new(Generation, maximumWork);
            Registry = new(Clock, Barrier, maximumMessages); Registry.RequireFrames();
            Root = Barrier.BeginFrame(Generation, 1);
        }
        internal MessageOrigin Capture() => MessageOrigins.Capture(new object(), Clock);
    }

    [Fact]
    public async Task Fanout_and_publication_ack_remain_pending_until_every_actor_and_registered_effect_finishes()
    {
        var f = new Fixture(); MessageOrigin origin;
        using (f.Registry.EnterRoot(f.Root))
        {
            origin = f.Capture();
            f.Registry.PreparePublication(origin, Source, Hash)!.ConfirmPublished();
        }
        f.Root.CompleteAfterDurableEffectsRegistered();
        var arrival = f.Registry.AdmitPublication(origin, Source, Hash, [Target("A"), Target("B")])!;
        arrival.ConfirmAdmitted();
        f.Registry.CompleteProcessing(new Message(origin, Target("A")), true);
        Assert.Equal(1, f.Barrier.OutstandingCount);
        f.Registry.CompleteProcessing(new Message(origin, Target("B")), false);
        Assert.Equal(1, f.Barrier.OutstandingCount);
        f.Registry.CompleteProcessing(new Message(origin, Target("B")), true);
        await f.Barrier.WaitForQuiescenceAsync(CancellationToken.None);
        Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [Fact]
    public async Task Actor_descendants_hold_the_same_frame_after_the_parent_delivery_completes()
    {
        var f = new Fixture(); MessageOrigin parent; MessageOrigin child;
        using (f.Registry.EnterRoot(f.Root))
        { parent = f.Capture(); f.Registry.PreparePublication(parent, Source, Hash)!.ConfirmPublished(); }
        f.Registry.AdmitPublication(parent, Source, Hash, [Target("A")])!.ConfirmAdmitted();
        var received = new Message(parent, Target("A"));
        using (f.Registry.Enter(received))
        {
            await Task.Yield(); child = f.Capture();
            Assert.Equal(parent.ReplayFrameId, child.ReplayFrameId); Assert.NotEqual(parent.ReplayMessageId, child.ReplayMessageId);
            f.Registry.PreparePublication(child, Source, Hash)!.ConfirmPublished();
        }
        f.Registry.CompleteProcessing(received, true); f.Root.CompleteAfterDurableEffectsRegistered();
        Assert.True(f.Barrier.OutstandingCount > 0);
        f.Registry.AdmitPublication(child, Source, Hash, [Target("B")])!.ConfirmAdmitted();
        f.Registry.CompleteProcessing(new Message(child, Target("B")), true);
        await f.Barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Failed_send_and_repeated_delivery_keep_one_ticket_and_cannot_change_wire_or_destinations()
    {
        var f = new Fixture(); MessageOrigin origin;
        using (f.Registry.EnterRoot(f.Root))
        {
            origin = f.Capture(); var first = f.Registry.PreparePublication(origin, Source, Hash)!;
            var count = f.Barrier.OutstandingCount;
            Assert.Same(first, f.Registry.PreparePublication(origin, Source, Hash));
            Assert.Equal(count, f.Barrier.OutstandingCount);
            Assert.Throws<InvalidOperationException>(() => f.Registry.PreparePublication(origin, Source, new string('2', 64)));
            first.ConfirmPublished();
        }
        var admitted = f.Registry.AdmitPublication(origin, Source, Hash, [Target("A")])!;
        Assert.Same(admitted, f.Registry.AdmitPublication(origin, Source, Hash, [Target("A")]));
        Assert.Throws<InvalidOperationException>(() => f.Registry.AdmitPublication(origin, Source, Hash, [Target("B")]));
        admitted.ConfirmAdmitted();
        f.Registry.CompleteProcessing(new Message(origin, Target("A")), true);
        f.Registry.CompleteProcessing(new Message(origin, Target("A")), true);
        f.Root.CompleteAfterDurableEffectsRegistered();
        await f.Barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Committed_outbox_work_blocks_clock_until_dispatch_marker_and_downstream_delivery()
    {
        var f = new Fixture(); MessageOrigin origin; IReplayStagedEffect staged;
        using (f.Registry.EnterRoot(f.Root))
        {
            origin = f.Capture(); staged = f.Registry.PrepareEffect(origin, "projector/42/7", Hash)!;
            Assert.Throws<InvalidOperationException>(() => staged.EnterDispatchContext());
            staged.ConfirmCommitted();
            Assert.Equal("REPLAY.COMMITTED_EFFECT_CANNOT_BE_ROLLED_BACK", Assert.Throws<InvalidOperationException>(() => staged.ConfirmRolledBack()).Message);
        }
        f.Root.CompleteAfterDurableEffectsRegistered();
        Assert.True(f.Barrier.OutstandingCount > 0);
        var committed = f.Registry.ClaimCommittedEffect(origin, "projector/42/7", Hash)!;
        using (committed.EnterDispatchContext()) f.Registry.PreparePublication(origin, Source, Hash)!.ConfirmPublished();
        f.Registry.AdmitPublication(origin, Source, Hash, [Target("A")])!.ConfirmAdmitted();
        f.Registry.CompleteProcessing(new Message(origin, Target("A")), true);
        Assert.Equal(1, f.Barrier.OutstandingCount); // Durable published marker has not succeeded yet.
        committed.ConfirmDispatched();
        await f.Barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Verified_rollback_releases_only_uncommitted_staging_and_never_dispatches_it()
    {
        var f = new Fixture(); IReplayStagedEffect staged;
        using (f.Registry.EnterRoot(f.Root)) staged = f.Registry.PrepareEffect(f.Capture(), "rollback", Hash)!;
        Assert.Equal(2, f.Barrier.OutstandingCount);
        staged.ConfirmRolledBack();
        Assert.Equal("REPLAY.EFFECT_NOT_DISPATCHABLE", Assert.Throws<InvalidOperationException>(() => staged.EnterDispatchContext()).Message);
        f.Root.CompleteAfterDurableEffectsRegistered();
        await f.Barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }

    [Fact]
    public void Capacity_rejection_does_not_partially_register_a_publication_or_fanout()
    {
        var f = new Fixture(maximumWork: 2);
        using (f.Registry.EnterRoot(f.Root))
        {
            Assert.Throws<InvalidOperationException>(() => f.Registry.PreparePublication(f.Capture(), Source, Hash));
            Assert.Equal(1, f.Barrier.OutstandingCount);
        }
        var other = new Fixture(maximumWork: 4); MessageOrigin origin;
        using (other.Registry.EnterRoot(other.Root)) { origin = other.Capture(); other.Registry.PreparePublication(origin, Source, Hash); }
        Assert.Throws<InvalidOperationException>(() => other.Registry.AdmitPublication(origin, Source, Hash, [Target("A"), Target("B")]));
        Assert.Equal(3, other.Barrier.OutstandingCount);
    }

    [Fact]
    public void Unregistered_foreign_or_completed_parent_work_cannot_create_new_business_effects()
    {
        var f = new Fixture(); var foreign = new ReplayCausalBarrier(f.Generation).BeginFrame(f.Generation, 1);
        Assert.Throws<InvalidOperationException>(() => f.Registry.EnterRoot(foreign));
        using (f.Registry.EnterRoot(f.Root))
        {
            var origin = f.Capture();
            Assert.Throws<InvalidOperationException>(() => f.Registry.ClaimCommittedEffect(origin, "not-staged", Hash));
            Assert.Throws<InvalidOperationException>(() => f.Registry.AdmitPublication(origin, Source, Hash, [Target("A")]));
        }
        Assert.Throws<InvalidDataException>(() => f.Registry.PreparePublication(null, Source, Hash));
    }

    sealed class Message(MessageOrigin origin, ActorSubject subject) : IActorMessage
    {
        public MessageOrigin Origin => origin;
        public ActorSubject Subject => subject;
        public ActorSubject ReplySubject { get; set; } = default!;
        public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => null;
        public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => null;
        public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => null;
        public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class => ValueTask.CompletedTask;
        public void ReleasePayload() { }
        public void Dispose() { }
    }
}
