using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayProjectionDrainTests
{
    static readonly DateTimeOffset Start=new(2026,11,4,14,30,0,TimeSpan.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EofAndNormalStopJoinCurrentFrameProjectionBeforeFence(bool stop)
    {
        var identity=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,identity);
        var barrier=new ReplayCausalBarrier(identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var stopping=new CancellationTokenSource();
        var dispatch=new BufferedDispatcher(clock,barrier,registry){Stop=stop?stopping:null};
        var coordinator=new ReplayCoordinator<string>(identity,clock,barrier,dispatch,TimeSpan.FromSeconds(3));
        var run=coordinator.RunAsync(Rows(),Start.AddSeconds(3),default,stopping.Token);
        await dispatch.FlushEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(run.IsCompleted);Assert.True(dispatch.HasPendingProjection);
        Assert.NotEqual(dispatch.InputFrame,dispatch.FlushFrame);
        Assert.Equal(Start.AddSeconds(1),clock.GetUtcNow());
        dispatch.Release.SetResult();
        var result=await run;
        Assert.False(dispatch.HasPendingProjection);Assert.Equal(stop,result.Stopped);
        Assert.Equal(stop?Start.AddSeconds(1):Start.AddSeconds(3),result.EndedAtUtc);
        Assert.Equal(0,barrier.OutstandingCount);
        Assert.Throws<InvalidOperationException>(()=>barrier.BeginFrame(identity,3));
    }

    [Fact]
    public async Task FailedTerminalProjectionNeverProducesACompletionOrAcknowledgesBufferedRows()
    {
        var identity=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,identity);
        var barrier=new ReplayCausalBarrier(identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        var dispatch=new BufferedDispatcher(clock,barrier,registry){Fail=true};dispatch.Release.SetResult();
        var coordinator=new ReplayCoordinator<string>(identity,clock,barrier,dispatch,TimeSpan.FromSeconds(3));
        var failure=await Assert.ThrowsAsync<IOException>(()=>coordinator.RunAsync(Rows(),Start.AddSeconds(3),default));
        Assert.Equal("controlled projection persistence failure",failure.Message);
        Assert.True(dispatch.HasPendingProjection);Assert.Equal(Start.AddSeconds(1),clock.GetUtcNow());
        Assert.Throws<InvalidOperationException>(()=>barrier.BeginFrame(identity,3));
    }

    sealed class BufferedDispatcher(ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry)
        :IReplayFrameDispatcher<string>,IReplayProjectionBoundary
    {
        public bool HasPendingProjection{get;private set;}
        public readonly TaskCompletionSource FlushEntered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenSource? Stop;
        public Guid InputFrame,FlushFrame;
        public bool Fail;
        public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation,DateTimeOffset at,CancellationToken token)
        {Assert.Equal(clock.Identity,generation);Assert.Equal(clock.GetUtcNow(),at);Assert.Equal(0,barrier.OutstandingCount);return ValueTask.CompletedTask;}
        public ValueTask DispatchInputAsync(ReplayScheduledInput<string> input,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            using(registry.EnterRoot(frame)){InputFrame=clock.ReplayFrameId!.Value;HasPendingProjection=true;}
            Stop?.Cancel();return ValueTask.CompletedTask;
        }
        public ValueTask DispatchDueTimersAsync(ReplayTimeProvider time,ReplayCausalBarrier.Work frame,CancellationToken token)
            =>throw new InvalidOperationException("No timer was registered.");
        public async ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            using var current=registry.EnterRoot(frame);FlushFrame=clock.ReplayFrameId!.Value;
            Assert.NotEqual(InputFrame,FlushFrame);frame.RequireOwner(barrier);
            FlushEntered.SetResult();await Release.Task.WaitAsync(token);
            if(Fail)throw new IOException("controlled projection persistence failure");
            HasPendingProjection=false;
        }
    }
    static async IAsyncEnumerable<ReplayScheduledInput<string>> Rows([EnumeratorCancellation]CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();var ns=(Start.AddSeconds(1).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
        yield return new(ns,ns-2,ns-1,"es",1,ReplayInputPriority.MarketData,"quote");await Task.CompletedTask;
    }
}
