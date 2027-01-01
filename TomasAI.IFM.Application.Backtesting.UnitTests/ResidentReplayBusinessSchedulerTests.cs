using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ResidentReplayBusinessSchedulerTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Scheduler_and_application_binding_expose_the_exact_stable_clock_instance()
    {
        var router = new ResidentReplayRunRouter(); var clock = new ResidentReplayTimeProvider(router);
        var scheduler = new ResidentReplayBusinessScheduler(router, clock); var binding = new ResidentReplayClockBinding(clock);
        Assert.Same(clock, scheduler.BusinessClock); Assert.Same(clock, binding.BusinessClock);
        var first = Register(router); var second = Register(router);
        using (router.EnterRun(first))
        {
            Assert.Same(clock, ((IReplayClockBinding)scheduler).BusinessClock);
            Assert.Same(first.Clock, first.RequireState<State>().Scheduler.BusinessClock);
            using (router.EnterRun(second)) Assert.Same(clock, scheduler.BusinessClock);
            Assert.Same(first.Clock, router.BusinessClock);
        }
        Dispose(router, first); Dispose(router, second);
    }

    [Fact]
    public void Missing_context_or_foreign_clock_router_cannot_schedule()
    {
        var router = new ResidentReplayRunRouter(); var clock = new ResidentReplayTimeProvider(router);
        var scheduler = new ResidentReplayBusinessScheduler(router, clock);
        Assert.Throws<InvalidOperationException>(() => scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask));
        Assert.Throws<InvalidOperationException>(() => new ResidentReplayBusinessScheduler(new(), clock));
        Assert.Throws<InvalidOperationException>(() => scheduler.RegisteredOwners);
    }

    [Fact]
    public void Same_resident_scheduler_routes_identical_owner_names_to_separate_run_state()
    {
        var router = new ResidentReplayRunRouter(); var scheduler = new ResidentReplayBusinessScheduler(router, new(router));
        var first = Register(router); var second = Register(router); IDisposable a, b;
        using (router.EnterRun(first))
        {
            a = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask);
            Assert.Equal(["Monitor"], scheduler.RegisteredOwners);
        }
        using (router.EnterRun(second))
        {
            Assert.Empty(scheduler.RegisteredOwners);
            b = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask);
            Assert.Equal(["Monitor"], scheduler.RegisteredOwners);
        }
        Assert.Throws<InvalidOperationException>(() => router.Release(first));
        a.Dispose(); b.Dispose(); Dispose(router, first); Dispose(router, second);
    }

    [Fact]
    public async Task Due_callback_reenters_original_run_after_await_while_another_run_is_selected()
    {
        var router = new ResidentReplayRunRouter(); var scheduler = new ResidentReplayBusinessScheduler(router, new(router));
        var first = Register(router); var second = Register(router); var calls = 0; IDisposable registration;
        using (router.EnterRun(first))
            registration = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, async _ =>
            {
                await Task.Yield(); Assert.Same(first, router.RequireCurrent());
                Assert.Equal(first.RunId, FinancialDecisionStateScope.CurrentRunId); calls++;
            });
        var frame = first.Barrier.BeginFrame(first.Clock.Identity, 1);
        using (router.EnterRun(second)) using (first.Work.EnterRoot(frame))
        {
            await first.RequireState<State>().Scheduler.DispatchDueAsync(frame, default);
            Assert.Same(second, router.RequireCurrent());
        }
        Assert.Equal(1, calls); frame.CompleteAfterDurableEffectsRegistered();
        registration.Dispose(); Dispose(router, first); Dispose(router, second);
    }

    [Fact]
    public async Task Selected_context_dispatches_finite_jobs_and_waits_only_for_its_owners()
    {
        var router = new ResidentReplayRunRouter(); var scheduler = new ResidentReplayBusinessScheduler(router, new(router));
        var context = Register(router); var calls = 0;
        using (router.EnterRun(context))
        {
            using var registration = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan,
                _ => { calls++; return ValueTask.CompletedTask; });
            await scheduler.WaitForOwnersAsync(["Monitor"], TimeSpan.FromSeconds(1), default);
            var frame = context.Barrier.BeginFrame(context.Clock.Identity, 1);
            using (context.Work.EnterRoot(frame))
                await scheduler.DispatchFiniteDueAsync(frame, new HashSet<string> { "Monitor" }, default);
            frame.CompleteAfterDurableEffectsRegistered(); Assert.Equal(1, calls); Assert.False(scheduler.HasDueWork);
        }
        Dispose(router, context);
    }

    [Fact]
    public void Incompatible_underlying_clock_is_rejected_without_retaining_a_callback_lease()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayBusinessScheduler(router, new(router));
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier);
        var wrong = new ReplayTimeProvider(At, clock.Identity); var wrongBarrier = new ReplayCausalBarrier(wrong.Identity);
        using var scheduler = new ReplayBusinessScheduler(wrong, wrongBarrier, new(wrong, wrongBarrier));
        var context = router.Register(clock, barrier, work, new State(scheduler));
        using (router.EnterRun(context))
            Assert.Throws<InvalidOperationException>(() => port.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask));
        router.Release(context);
    }

    [Fact]
    public void Rejected_duplicate_schedule_does_not_leave_an_extra_run_lease()
    {
        var router = new ResidentReplayRunRouter(); var scheduler = new ResidentReplayBusinessScheduler(router, new(router));
        var context = Register(router); IDisposable registration;
        using (router.EnterRun(context))
        {
            registration = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask);
            Assert.Throws<InvalidOperationException>(() => scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, _ => ValueTask.CompletedTask));
        }
        registration.Dispose(); Dispose(router, context);
    }

    [Fact]
    public async Task Async_registration_disposal_waits_for_the_original_run_callback_to_join()
    {
        var router = new ResidentReplayRunRouter(); var scheduler = new ResidentReplayBusinessScheduler(router, new(router));
        var context = Register(router);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var frame = context.Barrier.BeginFrame(context.Clock.Identity, 1);
        using (router.EnterRun(context)) using (context.Work.EnterRoot(frame))
        {
            var registration = scheduler.Schedule("Monitor", TimeSpan.Zero, Timeout.InfiniteTimeSpan, async _ =>
            {
                started.TrySetResult(); await finish.Task;
                Assert.Same(context, router.RequireCurrent());
            });
            var dispatch = scheduler.DispatchDueAsync(frame, default).AsTask();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var joined = ((IAsyncDisposable)registration).DisposeAsync();
            try
            {
                Assert.False(joined.IsCompleted);
                Assert.Throws<InvalidOperationException>(() => router.Release(context));
            }
            finally { finish.TrySetResult(); }
            await joined; await dispatch;
        }
        frame.CompleteAfterDurableEffectsRegistered(); Dispose(router, context);
    }

    static ResidentReplayRunContext Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier);
        return router.Register(clock, barrier, work, new State(new(clock, barrier, work)));
    }
    static void Dispose(ResidentReplayRunRouter router, ResidentReplayRunContext context)
    {
        context.RequireState<State>().Scheduler.Dispose(); router.Release(context);
    }
    sealed record State(ReplayBusinessScheduler Scheduler) : IResidentReplaySchedulerRunState;
}
