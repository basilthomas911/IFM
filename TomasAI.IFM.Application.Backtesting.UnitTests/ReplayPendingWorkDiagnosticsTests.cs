using System.Runtime.CompilerServices;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayPendingWorkDiagnosticsTests
{
    static readonly DateTimeOffset At=new(2026,11,4,14,30,0,TimeSpan.Zero);
    static readonly ActorSubject Source=new(ActorType.Event,"Source","Published","known");
    static readonly ActorSubject Target=new(ActorType.Event,"Target","Consume","known");
    static readonly string Hash=new('a',64);

    [Fact]
    public void SnapshotClassifiesEveryPendingOwnerWithoutChangingOrCompletingWork()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        using(registry.EnterRoot(root))
        {
            MessageOrigin Capture()=>MessageOrigins.Capture(new object(),clock);
            registry.PreparePublication(Capture(),Source,Hash);
            registry.PreparePublication(Capture(),Source,Hash)!.ConfirmPublished();
            var delivered=Capture();registry.PreparePublication(delivered,Source,Hash)!.ConfirmPublished();
            registry.AdmitPublication(delivered,Source,Hash,[Target])!.ConfirmAdmitted();
            registry.PrepareEffect(Capture(),"effect-before-commit",Hash);
            registry.PrepareEffect(Capture(),"effect-after-commit",Hash)!.ConfirmCommitted();
            registry.RegisterDeferredWork(Capture(),"queued-before-admission");
            registry.RegisterDeferredWork(Capture(),"iti-ordered/fixed-id")!.ConfirmAdmitted();
        }
        var before=barrier.OutstandingCount;var snapshot=registry.CapturePendingWork();
        Assert.Equal(9,before);Assert.Equal(before,snapshot.OutstandingCausalWork);Assert.Equal(8,snapshot.RegisteredPendingItems);
        Assert.Equal(root.FrameId,snapshot.FrameId);Assert.Equal(id,snapshot.Generation);Assert.False(snapshot.Truncated);
        Assert.Contains(snapshot.Items,item=>item.Kind=="Deferred"&&item.Owner=="iti-ordered/fixed-id"&&item.Stage=="AdmittedAwaitingCompletion");
        Assert.Contains(snapshot.Items,item=>item.Kind=="Effect"&&item.Owner=="effect-after-commit"&&item.Stage=="CommittedAwaitingDispatch");
        Assert.Contains(snapshot.Items,item=>item.Kind=="Publication"&&item.Stage=="AwaitingSendAcknowledgement");
        Assert.Contains(snapshot.Items,item=>item.Kind=="Publication"&&item.Stage=="AwaitingArrivalAdmission");
        Assert.Contains(snapshot.Items,item=>item.Kind=="Delivery"&&item.Owner==Target.ToString());
        Assert.DoesNotContain(Hash,JsonSerializer.Serialize(snapshot));Assert.Equal(before,barrier.OutstandingCount);Assert.Equal(At,clock.GetUtcNow());
        var limited=registry.CapturePendingWork(2);Assert.Equal(2,limited.Items.Count);Assert.Equal(8,limited.RegisteredPendingItems);Assert.True(limited.Truncated);
        Assert.Throws<ArgumentOutOfRangeException>(()=>registry.CapturePendingWork(0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>registry.CapturePendingWork(65));
    }

    [Fact]
    public void DeferredOwnerIsBoundedAndCompletedOrFailedDeliveriesRetainTheirRealDisposition()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        IReplayDeferredWork deferred;MessageOrigin origin;
        using(registry.EnterRoot(root))
        {
            origin=MessageOrigins.Capture(new object(),clock);registry.PreparePublication(origin,Source,Hash)!.ConfirmPublished();
            registry.AdmitPublication(origin,Source,Hash,[Target])!.ConfirmAdmitted();
            deferred=registry.RegisterDeferredWork(MessageOrigins.Capture(new object(),clock),new('x',2048))!;deferred.ConfirmAdmitted();
        }
        root.CompleteAfterDurableEffectsRegistered();registry.CompleteProcessing(new Message(origin),false);
        var snapshot=registry.CapturePendingWork();Assert.Equal(2,snapshot.Items.Count);
        Assert.Equal(256,Assert.Single(snapshot.Items,item=>item.Kind=="Deferred").Owner.Length);
        registry.CompleteProcessing(new Message(origin),true);deferred.ConfirmCompleted();
        Assert.Equal(0,barrier.OutstandingCount);Assert.Empty(registry.CapturePendingWork().Items);
        Assert.Equal(2,snapshot.Items.Count);Assert.Equal(At,clock.GetUtcNow());
    }

    [Fact]
    public async Task RealCoordinatorCapturesExactDeferredOrphanBeforeFencingAndKeepsFrozenClock()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var dispatcher=new Dispatcher(registry,clock,id);var coordinator=new ReplayCoordinator<string>(id,clock,barrier,dispatcher,TimeSpan.FromMilliseconds(100),registry);
        var error=await Assert.ThrowsAsync<TimeoutException>(()=>coordinator.RunAsync(Input(),At.AddSeconds(3),default));
        Assert.Contains("REPLAY.PHYSICAL_PROGRESS_STALLED",error.Message);
        var raw=error.Message[(error.Message.IndexOf("; PendingWork=",StringComparison.Ordinal)+14)..];
        var snapshot=JsonSerializer.Deserialize<ReplayPendingWorkSnapshot>(raw)!;
        Assert.Equal(1,snapshot.OutstandingCausalWork);var pending=Assert.Single(snapshot.Items);
        Assert.Equal("actual-orphan-owner",pending.Owner);Assert.Equal("Deferred",pending.Kind);
        Assert.Equal(id,snapshot.Generation);Assert.NotEqual(Guid.Empty,snapshot.FrameId);Assert.Equal(1,barrier.OutstandingCount);
        Assert.Equal(At.AddSeconds(1),clock.GetUtcNow());Assert.Equal(1,dispatcher.Inputs);
    }

    [Fact]
    public async Task DiagnosticCaptureFailureNeverMasksTheActualStallOrLeaksItsExceptionDetail()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var coordinator=new ReplayCoordinator<string>(id,clock,barrier,new Dispatcher(registry,clock,id),TimeSpan.FromMilliseconds(100),new BrokenDiagnostic());
        var error=await Assert.ThrowsAsync<TimeoutException>(()=>coordinator.RunAsync(Input(),At.AddSeconds(3),default));
        Assert.Contains("REPLAY.PHYSICAL_PROGRESS_STALLED",error.Message);Assert.Contains("PendingDiagnosticsUnavailable=InvalidOperationException",error.Message);
        Assert.DoesNotContain("PRIVATE-DIAGNOSTIC-DETAIL",error.Message);Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
        Assert.Equal(1,barrier.OutstandingCount);Assert.Equal(At.AddSeconds(1),clock.GetUtcNow());
    }

    sealed class BrokenDiagnostic:IReplayPendingWorkDiagnostics
    {public ReplayPendingWorkSnapshot CapturePendingWork(int maximumItems=16)=>throw new InvalidOperationException("PRIVATE-DIAGNOSTIC-DETAIL");}
    sealed class Dispatcher(ReplayCausalWorkRegistry registry,ReplayTimeProvider clock,ReplayGeneration id):IReplayFrameDispatcher<string>
    {
        public int Inputs;
        public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation,DateTimeOffset instant,CancellationToken token)=>ValueTask.CompletedTask;
        public ValueTask DispatchDueTimersAsync(ReplayTimeProvider provider,ReplayCausalBarrier.Work frame,CancellationToken token)=>ValueTask.CompletedTask;
        public ValueTask DispatchInputAsync(ReplayScheduledInput<string> input,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            Inputs++;Assert.Equal(id,clock.Identity);
            using(registry.EnterRoot(frame))registry.RegisterDeferredWork(MessageOrigins.Capture(new object(),clock),"actual-orphan-owner")!.ConfirmAdmitted();
            return ValueTask.CompletedTask;
        }
    }
    static async IAsyncEnumerable<ReplayScheduledInput<string>> Input([EnumeratorCancellation]CancellationToken token=default)
    {
        await Task.CompletedTask;
        for(var i=1;i<=2;i++)
        {
            token.ThrowIfCancellationRequested();var ns=checked((At.AddSeconds(i)-DateTimeOffset.UnixEpoch).Ticks*100);
            yield return new(ns,ns,ns,"source",i,ReplayInputPriority.MarketData,"row");
        }
    }
    sealed class Message(MessageOrigin origin):IActorMessage
    {
        public MessageOrigin? Origin=>origin;public ActorSubject Subject=>Target;public ActorSubject ReplySubject{get;set;}=default!;
        public TEvent? AsEvent<TEvent>()where TEvent:class,IEvent=>null;
        public TCommand? AsCommand<TCommand>()where TCommand:class,ICommand=>null;
        public TQuery? AsQuery<TQuery,TResult>()where TQuery:class,IQuery<TResult>where TResult:class=>null;
        public ValueTask ReplyAsync<TResult>(TResult result)where TResult:class=>ValueTask.CompletedTask;
        public void ReleasePayload(){}public void Dispose(){}
    }
}
