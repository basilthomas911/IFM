using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayFrameScopeTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Frame_identity_matches_independent_vector_and_children_keep_the_same_root()
    {
        var generation = new ReplayGeneration(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), 42);
        var barrier = new ReplayCausalBarrier(generation);
        var first = barrier.BeginFrame(generation, 1); var child = first.RegisterChild(generation);
        Assert.Equal(Guid.Parse("5620abab-89b2-8a35-8106-c154e739622e"), first.FrameId);
        Assert.Equal(first.FrameId, child.FrameId);
        first.CompleteAfterDurableEffectsRegistered(); child.CompleteAfterDurableEffectsRegistered();
        var next = barrier.BeginFrame(generation, 2); Assert.NotEqual(first.FrameId, next.FrameId);
        var repeat = new ReplayCausalBarrier(generation).BeginFrame(generation, 1);
        Assert.Equal(first.FrameId, repeat.FrameId);
        var other = new ReplayGeneration(generation.RunId, 43);
        Assert.NotEqual(first.FrameId, new ReplayCausalBarrier(other).BeginFrame(other, 1).FrameId);
    }

    [Fact]
    public async Task Async_frame_scope_preserves_clock_domain_and_nested_scopes_restore_previous_frame()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        var first = Guid.NewGuid(); var second = Guid.NewGuid();
        Assert.Null(clock.ReplayFrameId);
        using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, first))
        {
            await Task.Yield();
            var origin = MessageOrigins.Capture(new object(), clock);
            Assert.Equal(first, origin.ReplayFrameId); Assert.Equal(clock.ClockDomainId, origin.ClockDomainId);
            using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, second))
                Assert.Equal(second, MessageOrigins.Capture(new object(), clock).ReplayFrameId);
            Assert.Equal(first, clock.ReplayFrameId);
        }
        Assert.Null(clock.ReplayFrameId);
        Assert.Null(MessageOrigins.Capture(new object(), clock).ReplayFrameId);
    }

    [Fact]
    public async Task Escaped_async_work_cannot_reuse_an_expired_parent_scope()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<MessageOrigin> escaped;
        using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, Guid.NewGuid()))
            escaped = Task.Run(async () => { await release.Task; return MessageOrigins.Capture(new object(), clock); });
        release.SetResult();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => escaped);
        Assert.Equal("REPLAY.CAUSAL_SCOPE_EXPIRED", error.Message);
        Assert.Null(clock.ReplayFrameId);
    }

    [Fact]
    public void Foreign_scope_and_out_of_order_scope_disposal_fail_explicitly()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        Assert.Throws<InvalidOperationException>(() => clock.EnterReplayFrame(Guid.NewGuid(), clock.WorkerGenerationId, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => clock.EnterReplayFrame(generation.RunId, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, Guid.Empty));
        using var outer = clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        using var inner = clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => outer.Dispose());
    }
}
