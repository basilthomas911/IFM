using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayTransientProjectorTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static DomainEvent Event() => new() { Id = Guid.NewGuid() };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transient_projection_restores_frame_and_failure_cannot_certify_completion(bool fail)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(At, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        var root = barrier.BeginFrame(generation, 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var queue = new EventProjectorTransientQueue("ReplayTransient", 1, NullLogger.Instance, registry, clock);
        await queue.StartAsync(async (value, _) =>
        {
            Assert.Equal(root.FrameId, clock.ReplayFrameId); Assert.Equal(At, clock.GetUtcNow());
            Assert.Equal(root.FrameId, MessageOrigins.Get(value)?.ReplayFrameId);
            entered.SetResult(); await release.Task;
            Assert.Equal(root.FrameId, clock.ReplayFrameId);
            if (fail) throw new IOException("Injected transient handler failure");
        });
        try
        {
            using (registry.EnterRoot(root)) await queue.EnqueueAsync(Event());
            root.CompleteAfterDurableEffectsRegistered();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, barrier.OutstandingCount); Assert.Null(clock.ReplayFrameId);
            release.TrySetResult(); await queue.StopAsync();
            Assert.Equal(fail ? 1 : 0, barrier.OutstandingCount);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task Full_snapshot_queue_and_cancelled_admission_release_only_the_rejected_receipts()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(At, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        var root = barrier.BeginFrame(generation, 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var queue = new EventProjectorTransientQueue("ReplayTransient", 1, NullLogger.Instance, registry, clock);
        await queue.StartAsync(async (_, _) => { Interlocked.Increment(ref calls); entered.TrySetResult(); await release.Task; });
        try
        {
            using (registry.EnterRoot(root))
            {
                await queue.EnqueueAsync(Event()); await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.True(queue.TryEnqueueSnapshot(Event()));
                Assert.False(queue.TryEnqueueSnapshot(Event()));
                using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queue.EnqueueAsync(Event(), cancelled.Token).AsTask());
                Assert.Equal(3, barrier.OutstandingCount);
            }
            root.CompleteAfterDurableEffectsRegistered();
            release.TrySetResult(); await queue.StopAsync();
            Assert.Equal(2, calls); Assert.Equal(0, barrier.OutstandingCount);
        }
        finally { release.TrySetResult(); }
    }
}
