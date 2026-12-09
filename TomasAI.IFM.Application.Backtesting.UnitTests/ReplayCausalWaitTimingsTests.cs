using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class ReplayCausalWaitTimingsTests
{
    static readonly ReplayGeneration Generation=new(Guid.NewGuid(),1);
    [Fact]
    public async Task Completed_or_disabled_wait_never_captures_and_original_fault_is_unchanged()
    {
        var diagnostics=new Diagnostics(()=>throw new InvalidOperationException("must not capture"));var timings=new ReplayStageTimings();
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disabled=ReplayCausalWaitTimings.ObserveAsync(release.Task,diagnostics,timings,Generation);
        Assert.False(disabled.IsCompleted);release.SetResult();await disabled;
        timings.Enable();await ReplayCausalWaitTimings.ObserveAsync(Task.CompletedTask,diagnostics,timings,Generation);
        var failure=new IOException("original");Assert.Same(failure,await Assert.ThrowsAsync<IOException>(()=>ReplayCausalWaitTimings.ObserveAsync(Task.FromException(failure),diagnostics,timings,Generation)));
        Assert.Equal(0,diagnostics.Calls);Assert.Equal(0,timings.Snapshot().DependencyWaits);
    }
    [Theory]
    [InlineData("Realtime")] [InlineData("Notify")] [InlineData("Function")]
    public async Task One_snapshot_deduplicates_actor_entities_and_never_skips_original_wait(string actorType)
    {
        var timings=new ReplayStageTimings();timings.Enable();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var diagnostics=new Diagnostics(()=>Snapshot(new ReplayPendingWorkItem("Delivery",Guid.NewGuid(),actorType+".Actor.Verb.first-entity","pending"),new("Delivery",Guid.NewGuid(),actorType+".Actor.Verb.other-entity","pending")));
        var waiting=ReplayCausalWaitTimings.ObserveAsync(release.Task,diagnostics,timings,Generation);
        Assert.False(waiting.IsCompleted);Assert.Equal(1,diagnostics.Calls);
        release.SetResult();await waiting;
        var result=timings.Snapshot();var row=Assert.Single(result.Dependencies,x=>x.Name!="DependencyOverflow");
        Assert.Equal("Delivery:"+actorType+".Actor.Verb",row.Name);Assert.Equal(1,row.Count);Assert.Equal(1,row.Succeeded);Assert.Equal(1,result.DependencyWaits);Assert.True(result.Complete);
    }
    [Theory]
    [InlineData("throws")] [InlineData("foreign")] [InlineData("truncated")] [InlineData("absent")]
    public async Task Diagnostics_failure_or_truncation_cannot_replace_original_cancellation(string mode)
    {
        var timings=new ReplayStageTimings();timings.Enable();using var cancel=new CancellationTokenSource();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var diagnostics=mode=="absent"?null:new Diagnostics(()=>mode switch
        {
            "throws"=>throw new IOException("diagnostics only"),
            "foreign"=>Snapshot() with{Generation=new(Guid.NewGuid(),1)},
            _=>Snapshot(new ReplayPendingWorkItem("Deferred",Guid.NewGuid(),"iti-ordered/secret-message-id","pending")) with{Truncated=true}
        });
        var original=release.Task.WaitAsync(cancel.Token);var observed=ReplayCausalWaitTimings.ObserveAsync(original,diagnostics,timings,Generation);
        Assert.False(observed.IsCompleted);cancel.Cancel();var error=await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>observed);
        Assert.Equal(cancel.Token,error.CancellationToken);Assert.True(original.IsCanceled);
        var result=timings.Snapshot();Assert.Equal(0,result.ActiveScopes);Assert.False(result.Complete);
        Assert.Equal(mode=="truncated"?1:0,result.DependencyCaptureTruncations);Assert.Equal(mode=="truncated"?0:1,result.DependencyCaptureFailures);
        Assert.DoesNotContain(result.Dependencies,x=>x.Name.Contains("secret-message-id",StringComparison.Ordinal));
    }
    [Fact]
    public async Task Actual_registry_ticket_completion_is_still_required_and_labels_omit_ids()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.UnixEpoch,Generation);var barrier=new ReplayCausalBarrier(Generation);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var timings=new ReplayStageTimings();timings.Enable();var root=barrier.BeginFrame(Generation,1);IReplayDeferredWork work;
        using(registry.EnterRoot(root)){work=registry.RegisterDeferredWork(MessageOrigins.Capture(new object(),clock),"iti-ordered/"+Guid.NewGuid().ToString("N"))!;work.ConfirmAdmitted();}
        root.CompleteAfterDurableEffectsRegistered();var waiting=ReplayCausalWaitTimings.ObserveAsync(barrier.WaitForQuiescenceAsync(default),registry,timings,Generation);
        Assert.False(waiting.IsCompleted);Assert.Equal(1,barrier.OutstandingCount);work.ConfirmCompleted();await waiting;
        Assert.Equal(0,barrier.OutstandingCount);Assert.Equal(1,Assert.Single(timings.Snapshot().Dependencies,x=>x.Name=="Deferred:iti-ordered").Succeeded);
    }
    [Fact]
    public async Task Dependency_cardinality_is_bounded_separately_from_timer_owners()
    {
        var timings=new ReplayStageTimings();timings.Enable();timings.RegisterOwner("timer-owner");
        for(var i=0;i<130;i++)
        {
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var diagnostics=new Diagnostics(()=>Snapshot(new ReplayPendingWorkItem("Delivery",Guid.NewGuid(),"Realtime.Actor"+i+".Verb.entity","pending")));
            var waiting=ReplayCausalWaitTimings.ObserveAsync(release.Task,diagnostics,timings,Generation);release.SetResult();await waiting;
        }
        var result=timings.Snapshot();Assert.Equal(129,result.Dependencies.Length);Assert.Equal(2,result.DependencyOverflowRegistrations);
        Assert.Equal(0,result.OwnerOverflowRegistrations);Assert.Equal(2,Assert.Single(result.Dependencies,x=>x.Name=="DependencyOverflow").Succeeded);Assert.False(result.Complete);
    }
    static ReplayPendingWorkSnapshot Snapshot(params ReplayPendingWorkItem[] items)=>new(1,Generation,Guid.NewGuid(),items.Length,items.Length,false,items);
    sealed class Diagnostics(Func<ReplayPendingWorkSnapshot> capture):IReplayPendingWorkDiagnostics
    {
        internal int Calls;
        public ReplayPendingWorkSnapshot CapturePendingWork(int maximumItems=16){Assert.Equal(16,maximumItems);Calls++;return capture();}
    }
}
