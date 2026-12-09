using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayCausalBarrierTests
{
    readonly ReplayGeneration identity = new(Guid.NewGuid(), 1);

    [Fact]
    public async Task ParentAckDoesNotHideDownstreamProjectionAndBrokerWork()
    {
        var barrier = new ReplayCausalBarrier(identity);
        var source = barrier.BeginFrame(identity, 1);
        var projection = source.RegisterChild(identity);
        var broker = projection.RegisterChild(identity);
        source.CompleteAfterDurableEffectsRegistered();
        projection.CompleteAfterDurableEffectsRegistered();
        var waiting = barrier.WaitForQuiescenceAsync(CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(identity, 2));
        broker.CompleteAfterDurableEffectsRegistered();
        await waiting.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, barrier.OutstandingCount);
        barrier.BeginFrame(identity, 2).CompleteAfterDurableEffectsRegistered();
    }

    [Fact]
    public void AckCannotPrecedeChildRegistration()
    {
        var barrier = new ReplayCausalBarrier(identity);
        var parent = barrier.BeginFrame(identity, 1);
        parent.CompleteAfterDurableEffectsRegistered();
        Assert.Throws<InvalidOperationException>(() => parent.RegisterChild(identity));
        parent.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(0, barrier.OutstandingCount);
    }

    [Fact]
    public void CapacityFailureRetainsPendingWorkAndDoesNotAdvanceSequence()
    {
        var barrier = new ReplayCausalBarrier(identity, 1);
        var parent = barrier.BeginFrame(identity, 1);
        Assert.Throws<InvalidOperationException>(() => parent.RegisterChild(identity));
        Assert.Equal(1, barrier.OutstandingCount);
        parent.CompleteAfterDurableEffectsRegistered();
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(identity, 3));
        barrier.BeginFrame(identity, 2).CompleteAfterDurableEffectsRegistered();
    }

    [Fact]
    public async Task FenceWakesWaitersAndRejectsLateOldGenerationChildren()
    {
        var barrier = new ReplayCausalBarrier(identity);
        var parent = barrier.BeginFrame(identity, 1);
        var waiting = barrier.WaitForQuiescenceAsync(CancellationToken.None);
        barrier.Fence();
        await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
        Assert.Throws<InvalidOperationException>(() => parent.RegisterChild(identity));
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(identity, 2));
        Assert.Equal(1, barrier.OutstandingCount);
    }

    [Fact]
    public async Task PhysicalCancellationDoesNotPretendDurableRetryFinished()
    {
        var barrier = new ReplayCausalBarrier(identity);
        var retry = barrier.BeginFrame(identity, 1);
        using var cancellation = new CancellationTokenSource();
        var waiting = barrier.WaitForQuiescenceAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(1, barrier.OutstandingCount);
        retry.CompleteAfterDurableEffectsRegistered();
        await barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }

    [Fact]
    public void DifferentRunAndGenerationCannotRegisterWork()
    {
        var barrier = new ReplayCausalBarrier(identity);
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(new(Guid.NewGuid(), 1), 1));
        Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(new(identity.RunId, 2), 1));
        Assert.Equal(0, barrier.OutstandingCount);
    }

    [Fact]
    public async Task CompletedFramesDoNotAccumulateHistory()
    {
        var barrier = new ReplayCausalBarrier(identity, 2);
        for (var frame = 1; frame <= 10_000; frame++)
        {
            var parent = barrier.BeginFrame(identity, frame);
            var child = parent.RegisterChild(identity);
            parent.CompleteAfterDurableEffectsRegistered();
            child.CompleteAfterDurableEffectsRegistered();
        }
        Assert.Equal(0, barrier.OutstandingCount);
        await barrier.WaitForQuiescenceAsync(CancellationToken.None);
    }
}
