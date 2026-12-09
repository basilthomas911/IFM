using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayTimeProviderTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void NativeAndOriginEpochMatchTheIndependentDeterministicUuidVector()
    {
        var id = new ReplayGeneration(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), 42);
        var clock = new ReplayTimeProvider(Start, id);
        Assert.Equal(Guid.Parse("84d414a3-64c7-8307-823e-ce94e9620fa5"), clock.WorkerGenerationId);
        Assert.Equal("backtesting/00112233445566778899aabbccddeeff/42", clock.ClockDomainId);
        Assert.Equal(clock.WorkerGenerationId, new ReplayTimeProvider(Start.AddDays(1), id).WorkerGenerationId);
    }

    [Fact]
    public void NewMessagesCaptureRunOriginAndRetriesKeepItAfterClockAdvances()
    {
        var id = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, id);
        var message = new object();
        var origin = MessageOrigins.Capture(message, clock);
        Assert.Equal(Start, origin.OriginatedAtUtc);
        Assert.Equal(id.RunId, origin.RunId);
        Assert.Equal(clock.WorkerGenerationId, origin.Generation);
        Assert.Equal(clock.ClockDomainId, origin.ClockDomainId);
        clock.AdvanceClockTo(Start.AddDays(1));
        Assert.Same(origin, MessageOrigins.Capture(message, clock));
        var decodedRetry = MessageOrigins.Restore(new object(), origin);
        Assert.Same(origin, MessageOrigins.Capture(decodedRetry, clock));
    }

    [Fact]
    public void ANewLifecycleGenerationCannotShareTheOldWorkerEpoch()
    {
        var run = Guid.NewGuid();
        var first = new ReplayTimeProvider(Start, new(run, 1));
        var second = new ReplayTimeProvider(Start, new(run, 2));
        Assert.NotEqual(first.WorkerGenerationId, second.WorkerGenerationId);
        Assert.NotEqual(first.ClockDomainId, second.ClockDomainId);
        Assert.Equal(run, MessageOrigins.Capture(new object(), first).RunId);
    }

    [Fact]
    public async Task LogicalDelayDoesNotUseWallTimeAndYieldsUntilItsDueInstant()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        var delay = Task.Delay(TimeSpan.FromMinutes(30), clock);
        Assert.False(delay.IsCompleted);
        Assert.Equal(Start.AddMinutes(30), clock.NextTimerUtc);
        clock.AdvanceClockTo(Start.AddMinutes(30));
        Assert.False(delay.IsCompleted); // No callback before the native clock acknowledgement boundary.
        Assert.Equal(1, clock.DispatchDueTimers());
        await delay.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void EarlierTimerCannotBeSkippedAndBackwardsTimeIsRejected()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        using var timer = clock.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        Assert.Throws<InvalidOperationException>(() => clock.AdvanceClockTo(Start.AddSeconds(2)));
        Assert.Equal(Start, clock.GetUtcNow());
        Assert.Throws<InvalidOperationException>(() => clock.AdvanceClockTo(Start.AddTicks(-1)));
    }

    [Fact]
    public void SameInstantTimersUseStableRegistrationOrder()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        var callbacks = new List<int>();
        using var first = clock.CreateTimer(_ => callbacks.Add(1), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        using var second = clock.CreateTimer(_ => callbacks.Add(2), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        Assert.Equal(2, clock.DispatchDueTimers());
        Assert.Equal([1, 2], callbacks);
        Assert.Null(clock.NextTimerUtc);
    }

    [Fact]
    public void PeriodicTimerMovesToNextDueTimeAndDisposeRemovesIt()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        var count = 0;
        var timer = clock.CreateTimer(_ => count++, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        clock.AdvanceClockTo(Start.AddSeconds(1));
        Assert.Equal(1, clock.DispatchDueTimers());
        Assert.Equal(1, count);
        Assert.Equal(Start.AddSeconds(2), clock.NextTimerUtc);
        timer.Dispose();
        Assert.Null(clock.NextTimerUtc);
        Assert.False(timer.Change(TimeSpan.Zero, TimeSpan.Zero));
    }

    [Fact]
    public void TimerChangeAndCancellationDoNotRetainStaleQueueEntries()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1), 1);
        using var timer = clock.CreateTimer(_ => { }, null, TimeSpan.FromDays(1), Timeout.InfiniteTimeSpan);
        for (var index = 0; index < 10_000; index++) Assert.True(timer.Change(TimeSpan.FromSeconds(1), TimeSpan.Zero));
        Assert.Throws<InvalidOperationException>(() => clock.CreateTimer(_ => { }, null, TimeSpan.Zero, TimeSpan.Zero));
        Assert.True(timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan));
        Assert.Null(clock.NextTimerUtc);
        clock.AdvanceClockTo(Start.AddDays(2));
    }

    [Fact]
    public void ZeroTimeCallbackLoopFailsVisiblyWithoutDiscardingDueWork()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        ITimer? timer = null;
        timer = clock.CreateTimer(_ => timer!.Change(TimeSpan.Zero, TimeSpan.Zero), null, TimeSpan.Zero, TimeSpan.Zero);
        using (timer)
        {
            Assert.Throws<InvalidOperationException>(() => clock.DispatchDueTimers(10));
            Assert.Equal(Start, clock.NextTimerUtc);
        }
    }

    [Fact]
    public void CallbackCannotAdvanceClockOrRecursivelyDispatch()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        using var timer = clock.CreateTimer(_ =>
        {
            Assert.Throws<InvalidOperationException>(() => clock.AdvanceClockTo(Start.AddSeconds(1)));
            Assert.Throws<InvalidOperationException>(() => clock.DispatchDueTimers());
        }, null, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(1, clock.DispatchDueTimers());
        Assert.Equal(Start, clock.GetUtcNow());
    }

    [Fact]
    public void MonotonicTimestampFollowsReplayElapsedTime()
    {
        var clock = new ReplayTimeProvider(Start, new ReplayGeneration(Guid.NewGuid(), 1));
        var timestamp = clock.GetTimestamp();
        clock.AdvanceClockTo(Start.AddHours(6));
        Assert.Equal(TimeSpan.FromHours(6), clock.GetElapsedTime(timestamp));
    }
}
