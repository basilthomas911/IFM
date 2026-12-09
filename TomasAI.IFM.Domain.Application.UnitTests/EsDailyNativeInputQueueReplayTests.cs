using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed partial class EsDailyNativeInputQueueTests
{
    static (ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Registry) ReplayOwner()
    {
        var clock = new ReplayTimeProvider(new(2026, 12, 7, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        registry.RequireFrames(); return (clock, barrier, registry);
    }
    [Fact]
    public async Task Replay_native_input_holds_its_frame_until_real_processing_and_durable_acknowledgement()
    {
        var (clock, barrier, registry) = ReplayOwner();
        await using var queue = new EsDailyNativeInputQueue(directory, registry, clock);
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root)) await queue.AppendAsync([Source(1)], default);
        root.CompleteAfterDurableEffectsRegistered(); Assert.True(barrier.OutstandingCount > 0);
        var lease = (await queue.PeekAsync(default))!;
        Assert.NotNull(lease.ReplayEffect); Assert.NotNull(MessageOrigins.Get(lease.Sources[0]));
        using (lease.ReplayEffect!.EnterDispatchContext())
        {
            Assert.Equal(root.FrameId, clock.ReplayFrameId);
            Assert.Equal(root.FrameId, MessageOrigins.Capture(new object(), clock).ReplayFrameId);
        }
        Assert.Null(clock.ReplayFrameId); Assert.Same(lease, await queue.PeekAsync(default));
        await queue.AcknowledgeAsync(lease, default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await barrier.WaitForQuiescenceAsync(timeout.Token);
        Assert.Equal(0, barrier.OutstandingCount); Assert.Null(await queue.PeekAsync(default));
    }
    [Fact]
    public async Task Replay_WAL_restores_original_context_and_identity_after_queue_reopen()
    {
        var (clock, barrier, registry) = ReplayOwner(); var root = barrier.BeginFrame(clock.Identity, 1);
        MessageOrigin original;
        await using (var first = new EsDailyNativeInputQueue(directory, registry, clock))
        {
            using (registry.EnterRoot(root)) await first.AppendAsync([Source(1)], default);
            original = MessageOrigins.Get((await first.PeekAsync(default))!.Sources[0])!;
        }
        root.CompleteAfterDurableEffectsRegistered();
        await using var reopened = new EsDailyNativeInputQueue(directory, registry, clock);
        var restored = (await reopened.PeekAsync(default))!;
        Assert.NotNull(original); Assert.Equal(original, MessageOrigins.Get(restored.Sources[0]));
        using (restored.ReplayEffect!.EnterDispatchContext()) Assert.Equal(root.FrameId, clock.ReplayFrameId);
        await reopened.AcknowledgeAsync(restored, default); Assert.Equal(0, barrier.OutstandingCount);
    }
    [Fact]
    public async Task Replay_queue_rejects_unframed_capture_and_a_different_clock_object()
    {
        var (clock, barrier, registry) = ReplayOwner();
        Assert.Throws<ArgumentException>(() => new EsDailyNativeInputQueue(directory, registry, new ReplayTimeProvider(clock.GetUtcNow(), clock.Identity)));
        await using var queue = new EsDailyNativeInputQueue(directory, registry, clock);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.AppendAsync([Source(1)], default).AsTask());
        Assert.Equal(0, barrier.OutstandingCount);
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root)) await queue.AppendAsync([Source(1)], default);
        root.CompleteAfterDurableEffectsRegistered();
        await queue.AcknowledgeAsync((await queue.PeekAsync(default))!, default); Assert.Equal(0, barrier.OutstandingCount);
    }
    [Fact]
    public async Task A_foreign_run_and_a_Development_queue_cannot_consume_replay_WAL()
    {
        var (clock, barrier, registry) = ReplayOwner(); var root = barrier.BeginFrame(clock.Identity, 1);
        await using (var first = new EsDailyNativeInputQueue(directory, registry, clock))
            using (registry.EnterRoot(root)) await first.AppendAsync([Source(1)], default);
        root.CompleteAfterDurableEffectsRegistered();
        var foreign = ReplayOwner();
        await using (var wrong = new EsDailyNativeInputQueue(directory, foreign.Registry, foreign.Clock))
            await Assert.ThrowsAsync<InvalidDataException>(() => wrong.PeekAsync(default));
        await using (var development = new EsDailyNativeInputQueue(directory))
            await Assert.ThrowsAsync<InvalidDataException>(() => development.PeekAsync(default));
        Assert.True(barrier.OutstandingCount > 0); barrier.Fence();
    }
    [Fact]
    public async Task A_failed_acknowledgement_keeps_the_same_pending_lease_and_origin_for_retry()
    {
        var (clock, barrier, registry) = ReplayOwner(); var root = barrier.BeginFrame(clock.Identity, 1);
        await using var queue = new EsDailyNativeInputQueue(directory, registry, clock);
        using (registry.EnterRoot(root)) await queue.AppendAsync([Source(1)], default);
        root.CompleteAfterDurableEffectsRegistered();
        var lease = (await queue.PeekAsync(default))!;
        var checkpoint = Path.Combine(directory, "consumer-checkpoint.json"); Directory.CreateDirectory(checkpoint);
        var error = await Record.ExceptionAsync(() => queue.AcknowledgeAsync(lease, default));
        Assert.True(error is IOException or UnauthorizedAccessException); Assert.True(barrier.OutstandingCount > 0);
        Assert.Same(lease, await queue.PeekAsync(default));
        Directory.Delete(checkpoint);
        await queue.AcknowledgeAsync(lease, default); Assert.Equal(0, barrier.OutstandingCount);
    }
    [Fact]
    public async Task Durable_append_wakes_a_waiter_without_losing_the_empty_to_nonempty_race()
    {
        await using var queue = new EsDailyNativeInputQueue(directory);
        Assert.Null(await queue.PeekAsync(default));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var waiting = queue.WaitForAvailableAsync(timeout.Token).AsTask(); Assert.False(waiting.IsCompleted);
        await queue.AppendAsync([Source(1)], timeout.Token); await waiting;
        var lease = (await queue.PeekAsync(timeout.Token))!; await queue.AcknowledgeAsync(lease, timeout.Token);
        var again = queue.WaitForAvailableAsync(timeout.Token).AsTask(); Assert.False(again.IsCompleted);
        await queue.AppendAsync([Source(2)], timeout.Token); await again;
        Assert.Equal(2, Assert.Single((await queue.PeekAsync(timeout.Token))!.Sources).SourceCursor!.Ordinal);
    }
}
