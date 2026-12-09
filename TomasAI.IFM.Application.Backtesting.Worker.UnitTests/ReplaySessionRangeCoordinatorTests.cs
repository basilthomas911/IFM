using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Sessions;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed partial class ReplaySessionPlanPreflightTests
{
    /// <summary>Controlled lifecycle mechanics only. Actual actor/native/financial
    /// evidence remains required separately; no historical fill is manufactured.</summary>
    sealed class RangeBackend : IReplaySessionRangeBackend, IReplayProjectionBoundary, IDisposable
    {
        internal readonly ReplayTimeProvider Clock;
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly List<string> Trace=[];
        internal TaskCompletionSource? CloseRelease;
        internal readonly TaskCompletionSource CloseEntered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool RejectReadiness,ForeignClose,BufferQuotes;
        public bool HasPendingProjection{get;private set;}
        public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Frame(frame);token.ThrowIfCancellationRequested();
            if(HasPendingProjection){Trace.Add("projection-flush/"+frame.FrameSequence);HasPendingProjection=false;}
            return ValueTask.CompletedTask;
        }
        internal CancellationTokenSource? StopAfterMarket;
        internal readonly Fixture Source;
        public TimeProvider BusinessClock=>Clock;
        internal RangeBackend(ReplaySessionPlanPreflightReceipt receipt,Fixture fixture)
        {
            Source=fixture;Clock=new(receipt.FrozenPlan.Sessions[0].Market.BusinessStartUtc,receipt.FrozenPlan.Identity);
            Barrier=new(Clock.Identity);Registry=new(Clock,Barrier);Scheduler=new(Clock,Barrier,Registry);
            // Real startup has already owned and drained causal work. The range
            // must continue that actual counter rather than restarting at one.
            var startup=Barrier.BeginFrame(Clock.Identity,1);startup.CompleteAfterDurableEffectsRegistered();
        }
        void Frame(ReplayCausalBarrier.Work frame){Assert.Equal(frame.FrameId,Clock.ReplayFrameId);Barrier.RequireFrame(Clock.Identity,frame.FrameId);}
        public ValueTask AcknowledgeNativeClockAsync(CancellationToken token){token.ThrowIfCancellationRequested();Assert.Equal(0,Barrier.OutstandingCount);return ValueTask.CompletedTask;}
        public ValueTask BeginAsync(ReplaySessionSlice session,ReplaySessionCloseReceipt? previous,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Frame(frame);Assert.False(HasPendingProjection);Assert.Equal(session.Sequence-1,previous is null?0:session.Sequence-1);Assert.Equal(1,Barrier.OutstandingCount);
            if(session.Sequence>1){Assert.NotNull(previous);Assert.Equal(previous.CommittedNextValueDate,session.Market.ValueDate);}
            Trace.Add("begin/"+session.Sequence);return ValueTask.CompletedTask;
        }
        public ValueTask<ReplaySessionOpenReceipt> OpenAsync(ReplaySessionSlice session,IReadOnlyList<ReplaySessionCloseReceipt> history,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Frame(frame);Assert.Equal(session.Sequence-1,history.Count);Assert.All(history,row=>Assert.True(row.ValueDate<session.Market.ValueDate));
            Trace.Add("open/"+session.Sequence);return ValueTask.FromResult(new ReplaySessionOpenReceipt(Clock.Identity,session.SessionEpoch,session.Market.ValueDate,true,!RejectReadiness,true));
        }
        public ValueTask DispatchMarketAsync(ReplaySessionSlice session,ReplayScheduledInput<ReplayMarketFrame> input,bool initializationOnly,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Frame(frame);Trace.Add((initializationOnly?"quiet/":"business/")+session.Sequence);HasPendingProjection=BufferQuotes;StopAfterMarket?.Cancel();return ValueTask.CompletedTask;
        }
        public ValueTask DispatchTimersAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>Scheduler.DispatchDueAsync(frame,token);
        public async ValueTask<ReplaySessionCloseReceipt> CloseAsync(ReplaySessionSlice session,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Frame(frame);Assert.False(HasPendingProjection);CloseEntered.TrySetResult();if(CloseRelease is not null)await CloseRelease.Task.WaitAsync(token);
            Frame(frame);Trace.Add("close-history-advance/"+session.Sequence);
            var next=session.Market.ValueDate.AddDays(1);while(!Source.Calendar.IsTradingDate(next))next=next.AddDays(1);
            return new(Clock.Identity,ForeignClose?Guid.NewGuid():session.SessionEpoch,session.Market.ValueDate,next,Guid.NewGuid(),new('a',64));
        }
        internal ReplaySessionRangeCoordinator Coordinator(ReplaySessionPlanPreflightReceipt receipt)=>new(receipt,Clock,Barrier,Registry,this,Source.Calendar,TimeSpan.FromSeconds(5));
        internal IAsyncEnumerable<ReplaySessionRuntimeInput> Inputs(ReplaySessionPlanPreflightReceipt receipt)=>ReplaySessionRangeInputs.ReadAsync(receipt,Read);
        async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Read(ReplaySessionSlice slice,DateTimeOffset from,[EnumeratorCancellation]CancellationToken token)
        {
            foreach(var frame in Source.Decoder.Rows[slice.Market.MarketArchives[0].Path])
            {
                token.ThrowIfCancellationRequested();if(ReplayInputMerge.ClockInstant(frame.AvailableNs)<from)continue;
                yield return new(frame.AvailableNs,frame.EventNs,frame.ReceiveNs,"es",(long)frame.Ordinal,ReplayInputPriority.MarketData,frame);
            }
            await Task.CompletedTask;
        }
        public void Dispose()=>Scheduler.Dispose();
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RangeProjectionReservationDrainsBeforeSessionLifecycleAndNormalStopFence(bool stop)
    {
        using var fixture=new Fixture();var first=fixture.Slice(new(2026,11,4));
        var second=fixture.Slice(new(2026,11,5),2);
        var receipt=await fixture.Validate(fixture.Plan(first,second));using var backend=new RangeBackend(receipt,fixture){BufferQuotes=true};
        using var stopping=new CancellationTokenSource();if(stop)backend.StopAfterMarket=stopping;
        var result=await backend.Coordinator(receipt).RunAsync(backend.Inputs(receipt),default,stopping.Token);
        Assert.Equal(stop,result.Stopped);Assert.False(backend.HasPendingProjection);
        Assert.Contains(backend.Trace,row=>row.StartsWith("projection-flush/",StringComparison.Ordinal));
        if(!stop)
        {
            var close=backend.Trace.IndexOf("close-history-advance/1");
            var flush=backend.Trace.FindIndex(row=>row.StartsWith("projection-flush/",StringComparison.Ordinal));
            Assert.InRange(flush,0,close-1);Assert.Equal(2,result.ClosedSessions.Count);
        }
        Assert.Throws<InvalidOperationException>(()=>backend.Barrier.BeginFrame(backend.Clock.Identity,100));
    }

    [Fact]
    public async Task ContinuousRangeJoinsActualCloseBeforeNextEpochAndDoesNotFenceOrResetBetweenSessions()
    {
        using var f=new Fixture();var first=f.Slice(new(2026,11,4));var second=f.Slice(new(2026,11,5),2);
        var path=second.Market.MarketArchives[0].Path;var business=f.Decoder.Rows[path][0];var quiet=business;
        quiet.AvailableNs-=60L*1000000000;quiet.EventNs=quiet.AvailableNs-2;quiet.ReceiveNs=quiet.AvailableNs-1;business.Ordinal=2;
        f.Decoder.Rows[path]=[quiet,business];var receipt=await f.Validate(f.Plan(first,second));using var backend=new RangeBackend(receipt,f);
        backend.CloseRelease=new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cutoff=backend.Scheduler.Schedule("close-cutoff",first.ExchangeSession.EndUtc-backend.Clock.GetUtcNow(),Timeout.InfiniteTimeSpan,
            _=>{Assert.NotNull(backend.Clock.ReplayFrameId);backend.Trace.Add("cutoff");return ValueTask.CompletedTask;});
        var run=backend.Coordinator(receipt).RunAsync(backend.Inputs(receipt),default);
        await backend.CloseEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.False(run.IsCompleted);Assert.DoesNotContain("begin/2",backend.Trace);
        backend.CloseRelease.SetResult();var result=await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[]{"begin/1","open/1","business/1","cutoff","close-history-advance/1","begin/2","quiet/2","open/2","business/2","close-history-advance/2"},backend.Trace);
        Assert.Equal(2,result.ClosedSessions.Count);Assert.Equal(second.ExchangeSession.EndUtc,result.EndedAtUtc);Assert.False(result.Stopped);
        Assert.Equal(3,result.MarketFrames);Assert.Equal(1,result.TimerFrames);Assert.Same(receipt.FrozenPlan.Account,receipt.FrozenPlan.Account);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>backend.Barrier.WaitForQuiescenceAsync(default));
    }
    [Fact]
    public async Task IntradayRangeEndMarksWithoutInventingNormalCloseOrSessionHistory()
    {
        using var f=new Fixture();var original=f.Slice(new(2026,11,4));var slice=original with{Market=original.Market with{BusinessExclusiveEndUtc=original.Market.BusinessStartUtc.AddHours(1)}};
        var receipt=await f.Validate(f.Plan(slice));using var backend=new RangeBackend(receipt,f);
        var result=await backend.Coordinator(receipt).RunAsync(backend.Inputs(receipt),default);
        Assert.Empty(result.ClosedSessions);Assert.DoesNotContain(backend.Trace,value=>value.StartsWith("close-",StringComparison.Ordinal));
        Assert.Equal(slice.Market.BusinessExclusiveEndUtc,result.EndedAtUtc);
    }
    [Theory]
    [InlineData(true)][InlineData(false)]
    public async Task RangeRefusesUnqualifiedSessionReadinessOrForeignDurableCloseReceipt(bool readiness)
    {
        using var f=new Fixture();var receipt=await f.Validate(f.Plan(f.Slice(new(2026,11,4))));using var backend=new RangeBackend(receipt,f);
        backend.RejectReadiness=readiness;backend.ForeignClose=!readiness;
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>backend.Coordinator(receipt).RunAsync(backend.Inputs(receipt),default));
        Assert.Contains(readiness?"ACTUAL_SESSION_READINESS_REQUIRED":"DURABLE_EOD_HISTORY",error.Message);
        if(readiness)Assert.DoesNotContain("business/1",backend.Trace);
    }
    [Fact]
    public async Task StopDrainsAdmittedWorkWithoutMovingToNextDayOrRunningAForcedClose()
    {
        using var f=new Fixture();var receipt=await f.Validate(f.Plan(f.Slice(new(2026,11,4)),f.Slice(new(2026,11,5),2)));
        using var backend=new RangeBackend(receipt,f);using var stop=new CancellationTokenSource();backend.StopAfterMarket=stop;
        var result=await backend.Coordinator(receipt).RunAsync(backend.Inputs(receipt),default,stop.Token);
        Assert.True(result.Stopped);Assert.Empty(result.ClosedSessions);Assert.DoesNotContain("begin/2",backend.Trace);
        Assert.Equal(receipt.FrozenPlan.Sessions[0].Market.BusinessStartUtc,result.EndedAtUtc);
    }
}
