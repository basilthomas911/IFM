using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayCoordinatorTests
{
    [Fact]
    public async Task First_business_frame_continues_after_the_actual_drained_bootstrap_root()
    {
        var identity = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(Start, identity);
        var barrier = new ReplayCausalBarrier(identity); var root = barrier.BeginFrame(identity, 1);
        var child = root.RegisterChild(identity); root.CompleteAfterDurableEffectsRegistered();
        var rejected = new ReplayCoordinator<string>(identity, clock, barrier, new Dispatcher(clock), TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rejected.RunAsync(Rows(1), Start.AddSeconds(2), CancellationToken.None));
        child.CompleteAfterDurableEffectsRegistered();
        var accepted = new ReplayCoordinator<string>(identity, clock, barrier, new Dispatcher(clock), TimeSpan.FromSeconds(5));
        var result = await accepted.RunAsync(Rows(1), Start.AddSeconds(2), CancellationToken.None);
        Assert.Equal(1, result.InputFrames); Assert.Equal(0, barrier.OutstandingCount);
    }
    [Fact]
    public async Task A_timed_out_input_is_actually_joined_before_iterator_disposal()
    {
        var identity = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(Start, identity);
        var source = new DelayedCancellationSource(); var dispatcher = new Dispatcher(clock);
        var coordinator = new ReplayCoordinator<string>(identity, clock, new(identity), dispatcher, TimeSpan.FromMilliseconds(150));
        var run = coordinator.RunAsync(source, Start.AddSeconds(1), CancellationToken.None);
        await source.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(source.Disposed); Assert.Equal(Start, clock.GetUtcNow()); Assert.Empty(dispatcher.Events);
        source.ReleaseCancellation.TrySetResult();
        await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(source.Disposed);
    }
    sealed class DelayedCancellationSource : IAsyncEnumerable<ReplayScheduledInput<string>>, IAsyncEnumerator<ReplayScheduledInput<string>>
    {
        internal readonly TaskCompletionSource CancellationObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ReleaseCancellation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Disposed;
        bool moving;
        CancellationToken stopping;
        public ReplayScheduledInput<string> Current => throw new InvalidOperationException("No synthetic input is admitted.");
        public IAsyncEnumerator<ReplayScheduledInput<string>> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        { stopping = cancellationToken; return this; }
        public async ValueTask<bool> MoveNextAsync()
        {
            moving = true;
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stopping); return false; }
            catch (OperationCanceledException)
            {
                CancellationObserved.TrySetResult(); await ReleaseCancellation.Task; throw;
            }
            finally { moving = false; }
        }
        public ValueTask DisposeAsync()
        {
            if (moving) throw new InvalidOperationException("Read must finish before disposal.");
            Disposed = true; return ValueTask.CompletedTask;
        }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static ReplayScheduledInput<string> Input(int seconds) => new(
        (Start.AddSeconds(seconds).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100,
        (Start.AddSeconds(seconds).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100 - 2,
        (Start.AddSeconds(seconds).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100 - 1,
        "es", seconds, ReplayInputPriority.MarketData, "input" + seconds);
    static async IAsyncEnumerable<ReplayScheduledInput<string>> Rows(params int[] seconds)
    {
        foreach (var value in seconds) { yield return Input(value); await Task.CompletedTask; }
    }

    [Fact]
    public async Task AClockFromAnotherRunIsRejectedBeforeNativeAdmission()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1));
        var dispatcher = new Dispatcher(clock);
        var coordinator = new ReplayCoordinator<string>(generation, clock, new(generation), dispatcher, TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RunAsync(Rows(1), Start.AddSeconds(2), CancellationToken.None));
        Assert.Equal(0, dispatcher.ClockAcknowledgements);
        Assert.Empty(dispatcher.Events);
    }

    [Fact]
    public async Task ChildCommitBlocksNextInputAndNativeClockAdvance()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var barrier = new ReplayCausalBarrier(generation);
        var admitted = new TaskCompletionSource<ReplayCausalBarrier.Work>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatcher = new Dispatcher(clock) { InputAction = (_, frame) => admitted.TrySetResult(frame.RegisterChild(generation)) };
        var coordinator = new ReplayCoordinator<string>(generation, clock, barrier, dispatcher, TimeSpan.FromSeconds(5));
        var replay = coordinator.RunAsync(Rows(1, 2), Start.AddSeconds(3), CancellationToken.None);
        var child = await admitted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(Start.AddSeconds(1), clock.GetUtcNow());
        Assert.DoesNotContain("input2", dispatcher.Events);
        dispatcher.InputAction = null;
        child.CompleteAfterDurableEffectsRegistered();
        var complete = await replay.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, complete.InputFrames);
        Assert.Equal(Start.AddSeconds(3), complete.EndedAtUtc);
        Assert.Equal(0, barrier.OutstandingCount);
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(generation, 3));
    }

    [Fact]
    public async Task InputAndYieldedTimerRunOnlyAfterMatchingNativeClockAcknowledgement()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var dispatcher = new Dispatcher(clock);
        using var timer = clock.CreateTimer(_ => dispatcher.Events.Add("timer"), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        var coordinator = new ReplayCoordinator<string>(generation, clock, new(generation), dispatcher, TimeSpan.FromSeconds(5));
        var result = await coordinator.RunAsync(Rows(1), Start.AddSeconds(2), CancellationToken.None);
        Assert.Equal(["input1", "timer"], dispatcher.Events);
        Assert.Equal(1, result.TimerFrames);
        Assert.Equal(Start.AddSeconds(2), result.EndedAtUtc);
    }

    [Fact]
    public async Task EofDoesNotFireEndBoundaryOrFutureTimersOrInventAnInput()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var dispatcher = new Dispatcher(clock);
        using var timer = clock.CreateTimer(_ => dispatcher.Events.Add("unexpected-exit"), null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
        var coordinator = new ReplayCoordinator<string>(generation, clock, new(generation), dispatcher, TimeSpan.FromSeconds(5));
        var result = await coordinator.RunAsync(Rows(1, 2), Start.AddSeconds(2), CancellationToken.None);
        Assert.Equal(["input1"], dispatcher.Events);
        Assert.Equal(0, result.TimerFrames);
        Assert.Equal(Start.AddSeconds(2), result.EndedAtUtc);
        Assert.Equal(Start.AddSeconds(2), clock.NextTimerUtc);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RunAsync(Rows(1), Start.AddSeconds(3), CancellationToken.None));
    }

    [Fact]
    public async Task PhysicalStallFailsWithoutCompletingUncommittedWorkOrMovingFrozenClock()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var barrier = new ReplayCausalBarrier(generation);
        var dispatcher = new Dispatcher(clock) { InputAction = (_, frame) => frame.RegisterChild(generation) };
        var coordinator = new ReplayCoordinator<string>(generation, clock, barrier, dispatcher, TimeSpan.FromMilliseconds(100));
        var error = await Assert.ThrowsAsync<TimeoutException>(() => coordinator.RunAsync(Rows(1, 2), Start.AddSeconds(3), CancellationToken.None));
        Assert.Contains("PROGRESS_STALLED", error.Message);
        Assert.Equal(1, barrier.OutstandingCount);
        Assert.Equal(Start.AddSeconds(1), clock.GetUtcNow());
        Assert.DoesNotContain("input2", dispatcher.Events);
    }

    [Fact]
    public async Task StopCancelsBlockedSourceWithoutWaitingForLogicalTime()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var disposed = false;
        async IAsyncEnumerable<ReplayScheduledInput<string>> Blocked([EnumeratorCancellation] CancellationToken token = default)
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); yield break; }
            finally { disposed = true; }
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100), TimeProvider.System);
        var coordinator = new ReplayCoordinator<string>(generation, clock, new(generation), new Dispatcher(clock), TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RunAsync(Blocked(), Start.AddHours(1), stop.Token));
        Assert.True(disposed);
        Assert.Equal(Start, clock.GetUtcNow());
    }

    [Fact]
    public async Task GracefulStopDrainsTheAdmittedFrameWithoutAdmittingTheNextOrAdvancingToEof()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(Start, generation);
        var barrier = new ReplayCausalBarrier(generation); using var stop = new CancellationTokenSource();
        ReplayCausalBarrier.Work? held = null;
        var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatcher = new Dispatcher(clock) { InputAction = (_, frame) =>
        { held = frame.RegisterChild(generation); admitted.TrySetResult(); } };
        var coordinator = new ReplayCoordinator<string>(generation, clock, barrier, dispatcher, TimeSpan.FromSeconds(5));
        var run = coordinator.RunAsync(Rows(1, 2), Start.AddHours(1), CancellationToken.None, stop.Token);
        await admitted.Task.WaitAsync(TimeSpan.FromSeconds(2)); stop.Cancel();
        Assert.False(run.IsCompleted); Assert.Equal(1, barrier.OutstandingCount);
        held!.CompleteAfterDurableEffectsRegistered();
        var completed = await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(completed.Stopped); Assert.Equal(1, completed.InputFrames);
        Assert.Equal(Start.AddSeconds(1), completed.EndedAtUtc); Assert.Equal(0, barrier.OutstandingCount);
        Assert.Equal(new[] { "input1" }, dispatcher.Events);
    }

    [Fact]
    public async Task GracefulStopCancelsAndJoinsBlockedInputWithoutAnInventedEofClockAdvance()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(Start, generation);
        var source = new DelayedCancellationSource(); using var stop = new CancellationTokenSource();
        var coordinator = new ReplayCoordinator<string>(generation, clock, new(generation), new Dispatcher(clock), TimeSpan.FromSeconds(5));
        var run = coordinator.RunAsync(source, Start.AddHours(1), CancellationToken.None, stop.Token);
        stop.Cancel(); await source.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(run.IsCompleted); Assert.False(source.Disposed);
        source.ReleaseCancellation.TrySetResult();
        var completed = await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(completed.Stopped); Assert.True(source.Disposed);
        Assert.Equal(Start, clock.GetUtcNow()); Assert.Equal(0, completed.InputFrames);
    }

    sealed class Dispatcher(ReplayTimeProvider clock) : IReplayFrameDispatcher<string>
    {
        DateTimeOffset nativeClock;
        public List<string> Events { get; } = [];
        public int ClockAcknowledgements { get; private set; }
        public Action<ReplayScheduledInput<string>, ReplayCausalBarrier.Work>? InputAction { get; set; }
        public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation, DateTimeOffset instant, CancellationToken cancellation)
        {
            Assert.Equal(clock.GetUtcNow(), instant); nativeClock = instant; ClockAcknowledgements++; return ValueTask.CompletedTask;
        }
        public ValueTask DispatchInputAsync(ReplayScheduledInput<string> input, ReplayCausalBarrier.Work frame, CancellationToken cancellation)
        {
            Assert.Equal(clock.GetUtcNow(), nativeClock); Events.Add(input.Payload); InputAction?.Invoke(input, frame); return ValueTask.CompletedTask;
        }
        public ValueTask DispatchDueTimersAsync(ReplayTimeProvider clock, ReplayCausalBarrier.Work frame, CancellationToken cancellation)
        {
            Assert.Equal(clock.GetUtcNow(), nativeClock); clock.DispatchDueTimers(); return ValueTask.CompletedTask;
        }
    }
}
