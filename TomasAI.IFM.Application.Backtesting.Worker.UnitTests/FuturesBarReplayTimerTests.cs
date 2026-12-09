using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Command.Model;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class FuturesBarReplayTimerTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan Period = TimeSpan.FromMilliseconds(20);
    sealed class Fixture : IAsyncDisposable
    {
        public readonly ReplayTimeProvider Clock = new(Now, new(Guid.NewGuid(), 1));
        public readonly ReplayCausalBarrier Barrier;
        public readonly ReplayCausalWorkRegistry Registry;
        public readonly ReplayBusinessScheduler Scheduler;
        public readonly FuturesBarDataTimer Timer;
        long sequence;
        public Fixture() { Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock, Barrier, Registry); Timer = new(Period, Clock, Scheduler); }
        public async Task Frame(Func<ReplayCausalBarrier.Work, Task> action)
        {
            var root = Barrier.BeginFrame(Clock.Identity, ++sequence);
            using (Registry.EnterRoot(root)) await action(root);
            root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, Barrier.OutstandingCount);
        }
        public async ValueTask DisposeAsync() { await Timer.StopAllAsync(); Scheduler.Dispose(); }
    }
    [Fact]
    public async Task NoPhysicalCallbacksEscapeStartupFrameAndLogicalCallbackAndStopBothJoinActualWork()
    {
        await using var f = new Fixture(); var id = new FuturesBarDataStreamingId(new DateOnly(2026,11,4));
        var entered = new TaskCompletionSource<Guid?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        await f.Frame(_ =>
        {
            Assert.True(f.Timer.Start(id, async () => { Interlocked.Increment(ref calls); entered.TrySetResult(f.Clock.ReplayFrameId); await release.Task; }));
            Assert.False(f.Timer.Start(id, () => throw new InvalidOperationException("Duplicate callback")));
            return Task.CompletedTask;
        });
        await Task.Delay(Period * 4, TimeProvider.System);
        Assert.Equal(0, calls); Assert.True(f.Timer.IsRunning(id)); Assert.Equal(Now + Period, f.Clock.NextTimerUtc);
        f.Clock.AdvanceClockTo(Now + Period);
        await f.Frame(async root =>
        {
            var dispatch = f.Scheduler.DispatchDueAsync(root, default).AsTask();
            Assert.Equal(root.FrameId, await entered.Task.WaitAsync(TimeSpan.FromSeconds(5))); Assert.False(dispatch.IsCompleted);
            var stop = f.Timer.StopAsync(id).AsTask(); Assert.False(stop.IsCompleted); Assert.False(f.Timer.IsRunning(id));
            release.SetResult(); await dispatch.WaitAsync(TimeSpan.FromSeconds(5)); Assert.True(await stop.WaitAsync(TimeSpan.FromSeconds(5)));
        });
        Assert.Null(f.Clock.NextTimerUtc); await Task.Delay(Period * 2, TimeProvider.System); Assert.Equal(1,calls);
    }
    [Fact]
    public async Task PeriodicLogicalCallbacksUseFreshAdmittedFramesAndStopAllRemovesTheirTimers()
    {
        await using var f = new Fixture(); var id = new FuturesBarDataStreamingId(new DateOnly(2026,11,4));
        List<(Guid? Frame,DateTimeOffset At)> seen = [];
        await f.Frame(_ => { Assert.True(f.Timer.Start(id, () => { seen.Add((f.Clock.ReplayFrameId,f.Clock.GetUtcNow())); return ValueTask.CompletedTask; })); return Task.CompletedTask; });
        for(var index=1;index<=3;index++)
        {
            var at=Now+Period*index; f.Clock.AdvanceClockTo(at);
            await f.Frame(root => f.Scheduler.DispatchDueAsync(root,default).AsTask());
            Assert.Equal(index,seen.Count); Assert.Equal(at,seen[^1].At); Assert.NotNull(seen[^1].Frame);
        }
        Assert.Equal(3,seen.Select(value=>value.Frame).Distinct().Count());
        await f.Timer.StopAllAsync(); Assert.False(f.Timer.IsRunning(id)); Assert.Null(f.Clock.NextTimerUtc);
        Assert.True(f.Timer.Start(id,()=>ValueTask.CompletedTask)); Assert.True(f.Timer.IsRunning(id)); await f.Timer.StopAllAsync();
    }
    [Fact]
    public void RejectsAReplaySchedulerBoundToAnotherClock()
    {
        var first=new ReplayTimeProvider(Now,new(Guid.NewGuid(),1)); var second=new ReplayTimeProvider(Now,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(first.Identity);var registry=new ReplayCausalWorkRegistry(first,barrier);
        using var scheduler=new ReplayBusinessScheduler(first,barrier,registry);
        Assert.Throws<ArgumentException>(()=>new FuturesBarDataTimer(Period,second,scheduler));
    }
}
