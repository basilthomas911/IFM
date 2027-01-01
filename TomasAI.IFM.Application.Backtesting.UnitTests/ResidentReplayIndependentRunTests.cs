using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ResidentReplayIndependentRunTests
{
    [Fact]
    public async Task Independent_poll_restores_each_original_run_and_cannot_release_enabled_context()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router); var second = Register(router);
        Assert.Empty(router.CaptureIndependentRuns("poll"));
        router.EnableIndependentRuns(first); router.EnableIndependentRuns(second);
        Assert.Throws<InvalidOperationException>(() => router.Release(first));
        var leases = router.CaptureIndependentRuns("poll"); Assert.Equal(2, leases.Count);
        using (router.EnterRun(second))
        {
            foreach (var lease in leases)
            {
                using (lease.Enter())
                {
                    Assert.Equal(lease.RunId, router.RequireCurrent().RunId);
                    Assert.Equal(lease.RunId, FinancialDecisionStateScope.CurrentRunId);
                    await Task.Yield();
                    Assert.Equal(lease.RunId, router.RequireCurrent().RunId);
                }
                Assert.Same(second, router.RequireCurrent());
                lease.Dispose();
                Assert.Throws<ObjectDisposedException>(() => lease.Enter());
            }
        }
        Assert.Throws<InvalidOperationException>(() => router.RequireCurrent());
        await router.StopIndependentRunsAsync(first); await router.StopIndependentRunsAsync(second);
        router.Release(first); router.Release(second);
    }

    [Fact]
    public async Task Stop_prevents_new_capture_and_joins_existing_lease_before_release()
    {
        var router = new ResidentReplayRunRouter(); var first = Register(router);
        router.EnableIndependentRuns(first);
        var lease = Assert.Single(router.CaptureIndependentRuns("poll"));
        var stopped = router.StopIndependentRunsAsync(first);
        Assert.False(stopped.IsCompleted);
        Assert.Empty(router.CaptureIndependentRuns("poll"));
        Assert.Throws<InvalidOperationException>(() => router.Release(first));
        using (lease.Enter()) Assert.Same(first, router.RequireCurrent());
        lease.Dispose(); lease.Dispose();
        await stopped.WaitAsync(TimeSpan.FromSeconds(5));
        router.Release(first);
        Assert.Equal(0, router.RetainedContextCount);
    }

    [Fact]
    public async Task Independent_registration_is_bounded_and_released_capacity_can_be_reused()
    {
        var router = new ResidentReplayRunRouter(); var runs = Enumerable.Range(0, 33).Select(_ => Register(router)).ToArray();
        foreach (var run in runs.Take(32)) router.EnableIndependentRuns(run);
        Assert.Throws<InvalidOperationException>(() => router.EnableIndependentRuns(runs[32]));
        await router.StopIndependentRunsAsync(runs[0]); router.Release(runs[0]);
        router.EnableIndependentRuns(runs[32]);
        var leases = router.CaptureIndependentRuns("poll"); Assert.Equal(32, leases.Count);
        foreach (var lease in leases) lease.Dispose();
        foreach (var run in runs.Skip(1)) { await router.StopIndependentRunsAsync(run); router.Release(run); }
        Assert.Equal(0, router.RetainedContextCount);
    }

    static ResidentReplayRunContext Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        return router.Register(clock, barrier, new ReplayCausalWorkRegistry(clock, barrier), new object());
    }
}
