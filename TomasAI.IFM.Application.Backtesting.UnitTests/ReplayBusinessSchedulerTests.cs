using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayBusinessSchedulerTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    [Fact]
    public async Task AwaitedOwnerCanRegisterDueNowReplacementWorkInsideTheSameAdmittedFrame()
    {
        var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);
        var observed=new List<Guid?>();
        using var parent=scheduler.Schedule("session-replacement",TimeSpan.Zero,Timeout.InfiniteTimeSpan,async _ => {
            observed.Add(clock.ReplayFrameId);await Task.Yield();
            scheduler.Schedule("replacement-exposure",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_ => {
                observed.Add(clock.ReplayFrameId);return ValueTask.CompletedTask;
            });
        });
        var root=barrier.BeginFrame(clock.Identity,1);
        using(registry.EnterRoot(root))await scheduler.DispatchDueAsync(root,default);
        Assert.Equal(new Guid?[]{root.FrameId,root.FrameId},observed);Assert.Null(clock.NextTimerUtc);
        root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,barrier.OutstandingCount);Assert.Equal(Start,clock.GetUtcNow());
    }

    [Fact]
    public async Task ReadinessWaitsForActualOwnerRegistrationWithoutMovingTheFrozenBusinessClock()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var waiting = scheduler.WaitForOwnersAsync(new[] { "required-a", "required-b" }, TimeSpan.FromSeconds(3), default);
        Assert.False(waiting.IsCompleted);
        using var a = scheduler.Schedule("required-a", TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => ValueTask.CompletedTask);
        Assert.False(waiting.IsCompleted);
        using var b = scheduler.Schedule("required-b", TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => ValueTask.CompletedTask);
        await waiting.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { "required-a", "required-b" }, scheduler.RegisteredOwners);
        Assert.Equal(Start, clock.GetUtcNow()); Assert.Equal(0, barrier.OutstandingCount);
    }
    [Fact]
    public async Task MissingBusinessOwnerFailsPhysicallyAndCannotBeReportedReadyAtFrozenTime()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var error = await Assert.ThrowsAsync<TimeoutException>(() => scheduler.WaitForOwnersAsync(new[] { "missing-owner" }, TimeSpan.FromMilliseconds(100), default));
        Assert.Contains("missing-owner", error.Message); Assert.Equal(Start, clock.GetUtcNow());
        using var cancellation = new CancellationTokenSource();
        var waiting = scheduler.WaitForOwnersAsync(new[] { "missing-owner" }, TimeSpan.FromSeconds(30), cancellation.Token);
        cancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
    [Fact]
    public async Task FutureAsyncWorkUsesItsAdmittedTimerFrameInsteadOfTheExpiredRegistrationFrame()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var first = barrier.BeginFrame(clock.Identity, 1); Guid? before = null, after = null;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable registration;
        using (registry.EnterRoot(first))
            registration = scheduler.Schedule("controlled-future-activity", TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan,
                async token => { before = clock.ReplayFrameId; await release.Task.WaitAsync(token); after = MessageOrigins.Capture(new object(), clock).ReplayFrameId; });
        using (registration)
        {
            first.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, barrier.OutstandingCount);
            clock.AdvanceClockTo(Start.AddSeconds(1)); var second = barrier.BeginFrame(clock.Identity, 2);
            using (registry.EnterRoot(second))
            {
                var dispatch = scheduler.DispatchDueAsync(second, default).AsTask();
                Assert.False(dispatch.IsCompleted); Assert.Equal(second.FrameId, before); Assert.NotEqual(first.FrameId, before);
                release.SetResult(); await dispatch; Assert.Equal(second.FrameId, after);
            }
            second.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, barrier.OutstandingCount);
        }
    }

    [Fact]
    public async Task RetiredSchedulesCannotGenerateBusinessWorkAndOwnersCannotBeRegisteredTwice()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var called = false;
        var registration = scheduler.Schedule("controlled-owner", TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => { called = true; return ValueTask.CompletedTask; });
        Assert.Throws<InvalidOperationException>(() => scheduler.Schedule("controlled-owner", TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => ValueTask.CompletedTask));
        registration.Dispose(); clock.AdvanceClockTo(Start.AddSeconds(2));
        var root = barrier.BeginFrame(clock.Identity, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.DispatchDueAsync(root, default).AsTask());
        using (registry.EnterRoot(root)) await scheduler.DispatchDueAsync(root, default);
        root.CompleteAfterDurableEffectsRegistered(); Assert.False(called);
    }
}
