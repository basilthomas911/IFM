using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using Xunit;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyExecutionSourceBufferTests
{
    [Fact]
    public async Task Durable_waiters_wake_only_after_commit_and_cancellation_does_not_cancel_the_writer()
    {
        var buffer=new EsDailyExecutionSourceBuffer(4);
        using var stop=new CancellationTokenSource();
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer=buffer.RunWriterAsync(async (_,_)=>{entered.SetResult();await release.Task;},stop.Token);
        try
        {
            Assert.True(buffer.TryReserve(1,out var slot));slot!.Publish([new(){Revision=1}]);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var wait=buffer.WaitForDurableAsync(1,default);Assert.False(wait.IsCompleted);
            using(var cancel=new CancellationTokenSource())
            {
                var cancelled=buffer.WaitForDurableAsync(1,cancel.Token);cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>cancelled);
            }
            Assert.False(wait.IsCompleted);release.SetResult();await wait.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1,buffer.DurableRevision);Assert.True(buffer.IsHealthy);
            await buffer.WaitForDurableAsync(1,default);
            var pending=buffer.WaitForDurableAsync(2,default);stop.Cancel();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>pending);
        }
        finally
        {
            release.TrySetResult();stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>writer);
        }
    }

    [Fact]
    public async Task Replay_commit_runs_in_the_admitting_frame_context_including_async_continuations()
    {
        var frame=new AsyncLocal<string?>();
        frame.Value="writer-startup";
        var buffer=new EsDailyExecutionSourceBuffer(4,preserveExecutionContext:true);
        using var stop=new CancellationTokenSource();
        var seen=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer=buffer.RunWriterAsync(async (_,_) => { await Task.Yield(); seen.TrySetResult(frame.Value); },stop.Token);
        try
        {
            frame.Value="admitted-business-frame";
            Assert.True(buffer.TryReserve(1,out var slot));
            slot!.Publish([new() { Revision=1 }]);
            frame.Value="caller-after-admission";
            Assert.Equal("admitted-business-frame",await seen.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("caller-after-admission",frame.Value);
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>writer);
        }
    }

    [Fact]
    public async Task RestoredDurableFenceCanOnlyBeInitializedBeforeTheFirstWriterLifetime()
    {
        var buffer = new EsDailyExecutionSourceBuffer(4);
        buffer.InitializeCommittedRevision(100);
        Assert.Equal(100, buffer.DurableRevision);
        Assert.Throws<InvalidOperationException>(() => buffer.InitializeCommittedRevision(0));
        using var stop = new CancellationTokenSource();
        var writer = buffer.RunWriterAsync((_, _) => Task.CompletedTask, stop.Token);
        Assert.Throws<InvalidOperationException>(() => buffer.InitializeCommittedRevision(0));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer);
        Assert.Throws<InvalidOperationException>(() => buffer.InitializeCommittedRevision(0));
        Assert.Equal(100, buffer.DurableRevision);
    }

    [Fact]
    public void ConstructionStartsNoWriterAndCannotAdmitUnpreparedPersistence()
    {
        var buffer = new EsDailyExecutionSourceBuffer(4);
        Assert.False(buffer.IsHealthy);
        Assert.False(buffer.TryReserve(1, out _));
        Assert.Equal(4, buffer.AvailableSlots);
        Assert.Equal(0, buffer.DurableRevision);
    }

    [Fact]
    public async Task ReservedCapacityIsBoundedAndUnusedTicketsReturnExactlyOnce()
    {
        var buffer = new EsDailyExecutionSourceBuffer(4);
        using var stop = new CancellationTokenSource();
        var writer = buffer.RunWriterAsync((_, _) => Task.CompletedTask, stop.Token);
        Assert.True(buffer.TryReserve(3, out var ticket));
        Assert.False(buffer.TryReserve(2, out _));
        Assert.Equal(1, buffer.AvailableSlots);
        ticket!.Dispose(); ticket.Dispose();
        Assert.Equal(4, buffer.AvailableSlots);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer);
    }

    [Fact]
    public async Task CancellingAWriterRetainsItsUncommittedBatchForTheNextSupervisedLifetime()
    {
        var buffer = new EsDailyExecutionSourceBuffer(4);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var firstStop = new CancellationTokenSource();
        var first = buffer.RunWriterAsync(async (_, token) =>
        { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }, firstStop.Token);
        Assert.True(buffer.TryReserve(2, out var ticket));
        var source = Event(1);
        ticket!.Publish([source]);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, buffer.DurableRevision);
        firstStop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(2, buffer.AvailableSlots);
        Assert.False(buffer.IsHealthy);
        using var secondStop = new CancellationTokenSource();
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = buffer.RunWriterAsync((events, _) =>
        { Assert.Same(source, Assert.Single(events)); committed.SetResult(); return Task.CompletedTask; }, secondStop.Token);
        await committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitFor(() => buffer.DurableRevision == 1);
        Assert.Equal(4, buffer.AvailableSlots);
        secondStop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
    }

    [Fact]
    public async Task StorageFailuresBlockNewCreditsAndRetryOnlyTheSameHistoryBatch()
    {
        var buffer = new EsDailyExecutionSourceBuffer(4);
        using var stop = new CancellationTokenSource();
        var attempts = 0;
        var allowCommit = false;
        var source = Event(1);
        var writer = buffer.RunWriterAsync((events, _) =>
        {
            Assert.Same(source, Assert.Single(events));
            Interlocked.Increment(ref attempts);
            if (!Volatile.Read(ref allowCommit)) throw new IOException("storage unavailable");
            return Task.CompletedTask;
        }, stop.Token);
        Assert.True(buffer.TryReserve(2, out var ticket));
        ticket!.Publish([source]);
        await WaitFor(() => buffer.LastFailure is not null);
        Assert.False(buffer.TryReserve(1, out _));
        Assert.Equal(0, buffer.DurableRevision);
        Assert.Equal(2, buffer.AvailableSlots);
        Volatile.Write(ref allowCommit, true);
        await WaitFor(() => buffer.DurableRevision == 1);
        Assert.True(buffer.IsHealthy);
        Assert.True(attempts >= 2);
        Assert.Equal(4, buffer.AvailableSlots);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer);
    }

    static EsDailyTradeExecutionChangedEvent Event(long revision) => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid(), Revision = revision,
        Transition = EsDailyExecutionTransition.Disarmed, ReceivedOn = new(2026, 12, 11, 15, 0, 0, DateTimeKind.Utc)
    };
    static async Task WaitFor(Func<bool> predicate)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!predicate()) await Task.Delay(5, stop.Token);
    }
}
