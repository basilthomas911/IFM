using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ResidentReplayTimeProviderTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Same_clock_port_reads_selected_run_time_and_provenance_without_reinitialization()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayTimeProvider(router);
        var first = Register(router, At); var second = Register(router, At.AddDays(1));
        using (router.EnterRun(first))
        {
            Assert.Equal(At, port.GetUtcNow()); Assert.Equal(first.Clock.GetTimestamp(), port.GetTimestamp());
            var origin = MessageOrigins.Capture(new object(), port);
            Assert.Equal(first.RunId, origin.RunId); Assert.Equal(first.Clock.WorkerGenerationId, origin.Generation);
            Assert.Equal(first.Clock.ClockDomainId, origin.ClockDomainId);
            using (router.EnterRun(second))
            {
                Assert.Equal(At.AddDays(1), port.GetUtcNow()); Assert.Equal(second.RunId, port.RunId);
                Assert.Equal(second.Clock.WorkerGenerationId, port.Generation);
            }
            Assert.Equal(first.RunId, port.RunId); Assert.Equal(At, port.GetUtcNow());
        }
        router.Release(first); router.Release(second);
    }

    [Fact]
    public void Missing_scope_and_foreign_frame_identity_are_rejected()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayTimeProvider(router);
        Assert.Throws<InvalidOperationException>(() => port.GetUtcNow());
        Assert.Throws<InvalidOperationException>(() => port.RunId);
        Assert.Throws<InvalidOperationException>(() => port.CreateTimer(_ => { }, null, TimeSpan.Zero, Timeout.InfiniteTimeSpan));
        var context = Register(router, At);
        using (router.EnterRun(context))
        {
            Assert.Throws<InvalidOperationException>(() => port.EnterReplayFrame(Guid.NewGuid(), context.Clock.WorkerGenerationId, Guid.NewGuid()));
            Assert.Throws<InvalidOperationException>(() => port.EnterReplayFrame(context.RunId, Guid.NewGuid(), Guid.NewGuid()));
            Assert.Null(port.ReplayFrameId);
        }
        router.Release(context);
    }

    [Fact]
    public void Timer_and_change_stay_on_original_run_while_other_run_is_selected()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayTimeProvider(router);
        var first = Register(router, At); var second = Register(router, At.AddDays(1));
        var seen = new List<Guid>(); ITimer timer;
        using (router.EnterRun(first))
            timer = port.CreateTimer(_ =>
            {
                seen.Add(router.RequireCurrent().RunId);
                Assert.Equal(first.RunId, FinancialDecisionStateScope.CurrentRunId);
                Assert.Equal(first.Clock.GetUtcNow(), port.GetUtcNow());
            }, null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        using (router.EnterRun(second))
        {
            first.Clock.AdvanceClockTo(At.AddSeconds(1)); Assert.Equal(1, first.Clock.DispatchDueTimers());
            Assert.Same(second, router.RequireCurrent());
            Assert.True(timer.Change(TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan));
            Assert.Null(second.Clock.NextTimerUtc);
            first.Clock.AdvanceClockTo(At.AddSeconds(2)); Assert.Equal(1, first.Clock.DispatchDueTimers());
            Assert.Equal([first.RunId, first.RunId], seen);
            Assert.Same(second, router.RequireCurrent());
        }
        Assert.Throws<InvalidOperationException>(() => router.Release(first));
        timer.Dispose(); router.Release(first); router.Release(second);
        Assert.False(timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
    }

    [Fact]
    public async Task Async_disposal_joins_inflight_callback_before_run_release()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayTimeProvider(router);
        var context = Register(router, At);
        using var started = new ManualResetEventSlim(); using var finish = new ManualResetEventSlim();
        ITimer timer;
        using (router.EnterRun(context))
            timer = port.CreateTimer(_ =>
            {
                started.Set();
                Assert.True(finish.Wait(TimeSpan.FromSeconds(5)));
                Assert.Equal(context.RunId, router.RequireCurrent().RunId);
            }, null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        var dispatch = Task.Run(() => context.Clock.DispatchDueTimers());
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        var joined = timer.DisposeAsync();
        try
        {
            Assert.False(joined.IsCompleted);
            Assert.Throws<InvalidOperationException>(() => router.Release(context));
        }
        finally { finish.Set(); }
        await joined; Assert.Equal(1, await dispatch);
        router.Release(context); Assert.Equal(0, router.RetainedContextCount);
    }

    [Fact]
    public void Failed_timer_creation_does_not_retain_run_lease()
    {
        var router = new ResidentReplayRunRouter(); var port = new ResidentReplayTimeProvider(router);
        var context = Register(router, At);
        using (router.EnterRun(context))
            Assert.Throws<ArgumentOutOfRangeException>(() => port.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(-2), Timeout.InfiniteTimeSpan));
        router.Release(context);
    }

    static ResidentReplayRunContext Register(ResidentReplayRunRouter router, DateTimeOffset at)
    {
        var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        return router.Register(clock, barrier, new(clock, barrier), new object());
    }
}
