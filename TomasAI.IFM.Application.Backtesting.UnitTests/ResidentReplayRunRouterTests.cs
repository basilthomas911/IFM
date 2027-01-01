using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ResidentReplayRunRouterTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    const string Hash = "1111111111111111111111111111111111111111111111111111111111111111";
    static ActorSubject Source => new(ActorType.Event, "Source", "Changed", "42");
    static ActorSubject Destination => new(ActorType.Event, "Target", "Changed", "42");

    [Fact]
    public void Resident_router_selects_isolated_state_without_replacing_it_or_guessing_current_run()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        Assert.Throws<InvalidOperationException>(() => router.RequireCurrent());
        using (router.EnterRun(first))
        {
            Assert.Same(first.State, router.RequireCurrent().State);
            Assert.Same(first.Clock, router.BusinessClock);
            Assert.Equal(first.RunId, FinancialDecisionStateScope.CurrentRunId);
            using (router.EnterRun(second))
            {
                Assert.Same(second, router.RequireCurrent());
                Assert.Equal(second.RunId, FinancialDecisionStateScope.CurrentRunId);
            }
            Assert.Same(first, router.RequireCurrent());
        }
        Assert.Throws<InvalidOperationException>(() => router.RequireCurrent());
        Assert.Equal(Guid.Empty, FinancialDecisionStateScope.CurrentRunId);
        router.Release(first); router.Release(second); Assert.Equal(0, router.RetainedContextCount);
        Assert.Throws<InvalidOperationException>(() => router.EnterRun(first));
        Assert.Throws<ObjectDisposedException>(() => first.State);
    }

    [Fact]
    public async Task Captured_callback_keeps_original_run_while_another_run_is_selected()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        ResidentReplayRunRouter.CapturedRun capture;
        using (router.EnterRun(first)) capture = router.CaptureCurrent();
        Assert.Throws<InvalidOperationException>(() => router.Release(first));
        using (router.EnterRun(second))
        {
            using (capture.Enter())
            {
                await Task.Yield(); Assert.Same(first, router.RequireCurrent());
                Assert.Throws<InvalidOperationException>(() => router.Release(first));
            }
            Assert.Same(second, router.RequireCurrent());
        }
        capture.Dispose(); router.Release(first); router.Release(second);
        Assert.Throws<ObjectDisposedException>(() => capture.Enter());
    }

    [Fact]
    public void Missing_foreign_and_released_message_origins_do_not_fall_back_to_selected_run()
    {
        var router = new ResidentReplayRunRouter(); var context = Register(router);
        using (router.EnterRun(context))
        {
            Assert.Throws<InvalidDataException>(() => router.Enter(new Message(null)));
            Assert.Throws<InvalidOperationException>(() => router.Enter(new Message(Origin(Register(new())))));
            var wrongClock = new MessageOrigin(At, "foreign", context.RunId, context.Clock.WorkerGenerationId);
            Assert.Throws<InvalidDataException>(() => router.Enter(new Message(wrongClock)));
            var wrongGeneration = new MessageOrigin(At, context.Clock.ClockDomainId, context.RunId, Guid.NewGuid());
            Assert.Throws<InvalidDataException>(() => router.Enter(new Message(wrongGeneration)));
            Assert.Same(context, router.RequireCurrent());
        }
        var origin = Origin(context); router.Release(context);
        Assert.Throws<InvalidOperationException>(() => router.Enter(new Message(origin)));
    }

    [Fact]
    public async Task Actor_delivery_and_completion_route_to_original_causal_work_while_other_run_is_selected()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        var root = first.Barrier.BeginFrame(first.Clock.Identity, 1); MessageOrigin origin;
        using (router.EnterRun(first)) using (first.Work.EnterRoot(root))
        {
            origin = MessageOrigins.Capture(new object(), first.Clock);
            router.PreparePublication(origin, Source, Hash)!.ConfirmPublished();
        }
        router.AdmitPublication(origin, Source, Hash, [Destination])!.ConfirmAdmitted();
        var message = new Message(origin); root.CompleteAfterDurableEffectsRegistered();
        using (router.EnterRun(second))
        {
            using (router.Enter(message))
            {
                await Task.Yield(); Assert.Same(first, router.RequireCurrent());
                Assert.Equal(origin.ReplayFrameId, first.Clock.ReplayFrameId);
            }
            router.CompleteProcessing(message, true); Assert.Same(second, router.RequireCurrent());
        }
        await first.Barrier.WaitForQuiescenceAsync(default);
        router.Release(first); router.Release(second);
    }

    [Fact]
    public void Mixed_run_batches_are_rejected_before_entering_either_context()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        Assert.Throws<InvalidDataException>(() => router.EnterBatch([new Message(Origin(first)), new Message(Origin(second))]));
        Assert.Throws<InvalidOperationException>(() => router.RequireCurrent());
    }

    [Fact]
    public void Resident_wrapper_preserves_completed_and_pending_delivery_markers_for_actual_actor_dispatch()
    {
        var router = new ResidentReplayRunRouter(); var context = Register(router);
        var root = context.Barrier.BeginFrame(context.Clock.Identity, 1); Message first, second;
        using (router.EnterRun(context)) using (context.Work.EnterRoot(root))
        {
            first = new(MessageOrigins.Capture(new object(), context.Clock));
            second = new(MessageOrigins.Capture(new object(), context.Clock));
            foreach (var message in new[] { first, second })
            {
                router.PreparePublication(message.Origin, Source, Hash)!.ConfirmPublished();
                router.AdmitPublication(message.Origin, Source, Hash, [Destination])!.ConfirmAdmitted();
            }
        }
        router.CompleteProcessing(first, true);
        using (var complete = router.Enter(first)) Assert.IsAssignableFrom<IActorCompletedDeliveryScope>(complete);
        using (var pending = router.EnterBatch([first, second]))
            Assert.Same(second, Assert.Single(Assert.IsAssignableFrom<IActorPendingDeliveryBatchScope>(pending).PendingMessages));
        router.CompleteProcessing(second, true);
        using (var complete = router.EnterBatch([first, second])) Assert.IsAssignableFrom<IActorCompletedDeliveryScope>(complete);
        root.CompleteAfterDurableEffectsRegistered(); router.Release(context);
    }

    [Fact]
    public void Failed_causal_entry_releases_context_and_restores_the_preceding_run()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        using (router.EnterRun(second))
        {
            Assert.Throws<InvalidDataException>(() => router.Enter(new Message(Origin(first))));
            Assert.Same(second, router.RequireCurrent());
            Assert.Equal(second.RunId, FinancialDecisionStateScope.CurrentRunId);
        }
        router.Release(first); router.Release(second);
    }

    [Fact]
    public void Effect_and_deferred_callbacks_restore_the_original_run_not_the_later_selection()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        var root = first.Barrier.BeginFrame(first.Clock.Identity, 1);
        IReplayStagedEffect effect; IReplayDeferredWork deferred;
        using (router.EnterRun(first)) using (first.Work.EnterRoot(root))
        {
            var origin = MessageOrigins.Capture(new object(), first.Clock);
            effect = router.PrepareEffect(origin, "close", Hash)!;
            deferred = router.RegisterDeferredWork(origin, "fill-callback")!;
        }
        root.CompleteAfterDurableEffectsRegistered();
        using (router.EnterRun(second))
        {
            effect.ConfirmCommitted();
            using (effect.EnterDispatchContext())
            {
                Assert.Same(first, router.RequireCurrent()); Assert.Equal(first.RunId, FinancialDecisionStateScope.CurrentRunId);
            }
            effect.ConfirmDispatched();
            deferred.ConfirmAdmitted();
            using (deferred.EnterProcessingContext()) Assert.Same(first, router.RequireCurrent());
            deferred.ConfirmCompleted(); Assert.Same(second, router.RequireCurrent());
        }
        router.Release(first); router.Release(second);
        Assert.Throws<InvalidOperationException>(() => effect.ConfirmDispatched());
    }

    [Fact]
    public void Release_requires_scope_callback_causal_work_and_virtual_timers_to_finish()
    {
        var router = new ResidentReplayRunRouter(); var context = Register(router);
        using (router.EnterRun(context)) Assert.Throws<InvalidOperationException>(() => router.Release(context));
        var root = context.Barrier.BeginFrame(context.Clock.Identity, 1);
        Assert.Throws<InvalidOperationException>(() => router.Release(context)); root.CompleteAfterDurableEffectsRegistered();
        using (context.Clock.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan))
            Assert.Throws<InvalidOperationException>(() => router.Release(context));
        router.Release(context);
    }

    [Fact]
    public void Release_readiness_keeps_context_unchanged_and_allows_only_its_single_coordinator_scope()
    {
        var router = new ResidentReplayRunRouter(); var context = Register(router); var state = context.State;
        using (router.EnterRun(context))
        {
            router.RequireReleaseReady(context);
            Assert.Same(context, router.RequireCurrent()); Assert.Same(state, context.State);
            Assert.Equal(1, router.RetainedContextCount);
            Assert.Throws<InvalidOperationException>(() => router.Release(context));
            using (var callback = router.CaptureCurrent())
                Assert.Throws<InvalidOperationException>(() => router.RequireReleaseReady(context));
            router.RequireReleaseReady(context);
            using (router.EnterRun(context))
                Assert.Throws<InvalidOperationException>(() => router.RequireReleaseReady(context));
            router.RequireReleaseReady(context);
            Assert.Same(context, router.RequireCurrent()); Assert.Same(state, context.State);
        }
        router.RequireReleaseReady(context); Assert.Equal(1, router.RetainedContextCount);
        router.Release(context);
        Assert.Throws<InvalidOperationException>(() => router.RequireReleaseReady(context));
    }

    [Fact]
    public void Release_readiness_requires_real_causal_and_timer_join_without_acknowledging_or_canceling_them()
    {
        var router = new ResidentReplayRunRouter(); var context = Register(router);
        using (router.EnterRun(context))
        {
            var root = context.Barrier.BeginFrame(context.Clock.Identity, 1);
            Assert.Throws<InvalidOperationException>(() => router.RequireReleaseReady(context));
            Assert.Equal(1, context.Barrier.OutstandingCount);
            root.CompleteAfterDurableEffectsRegistered(); router.RequireReleaseReady(context);
            using (context.Clock.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan))
            {
                var due = context.Clock.NextTimerUtc;
                Assert.Throws<InvalidOperationException>(() => router.RequireReleaseReady(context));
                Assert.Equal(due, context.Clock.NextTimerUtc);
            }
            router.RequireReleaseReady(context);
        }
        router.Release(context);
    }

    [Fact]
    public void Registration_rejects_mismatched_owners_reused_identity_and_explicit_memory_limit()
    {
        var router = new ResidentReplayRunRouter(maximumRunIdentities: 1); var context = Register(router);
        var otherClock = new ReplayTimeProvider(At, context.Clock.Identity);
        Assert.Throws<InvalidOperationException>(() => router.Register(otherClock, context.Barrier, context.Work, new object()));
        router.Release(context);
        Assert.Throws<InvalidOperationException>(() => router.Register(context.Clock, context.Barrier, context.Work, new object()));
        Assert.Throws<InvalidOperationException>(() => Register(router));
    }

    static ResidentReplayRunContext Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); work.RequireFrames();
        return router.Register(clock, barrier, work, new object());
    }
    static MessageOrigin Origin(ResidentReplayRunContext context)
        => new(At, context.Clock.ClockDomainId, context.RunId, context.Clock.WorkerGenerationId);

    sealed class Message(MessageOrigin? origin) : IActorMessage
    {
        public MessageOrigin? Origin => origin;
        public ActorSubject Subject => Destination;
        public ActorSubject ReplySubject { get; set; } = default!;
        public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => null;
        public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => null;
        public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => null;
        public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class => ValueTask.CompletedTask;
        public void ReleasePayload() { }
        public void Dispose() { }
    }
}
