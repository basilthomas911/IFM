using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
public sealed class GroupFanoutTests
{
    sealed class Source:IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>null;}
    sealed class Peers:IEsDailySnapshotCommandDispatcher
    {
        int arrived;readonly TaskCompletionSource all=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token)
        {if(Interlocked.Increment(ref arrived)==4)all.TrySetResult();await all.Task.WaitAsync(token);}
    }
    [Fact]public async Task FourTargetsCanReachPeerResolutionWithoutSequentialDispatchDeadlock()
    {
        EsDailyNumber N(string v)=>new(EsDailyNumericType.Int64,"clock mapping","fixture",ExactText:v);
        var ingress=new EsDailySnapshotIngress(new Source(),new Peers(),_=>new("test","1","UTC","UTC","UTC",N("0"),N("0"),N("1"),N("1")),new(128,4*1024*1024,100000));
        var receipt=await ingress.ReceiveAsync(new(new("test","scope",Guid.NewGuid()),EsDailyDeliveryKind.LiveCompletion)).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("Dispatched",receipt.Disposition);Assert.Equal(4,receipt.SnapshotCount);Assert.Equal(4,receipt.DispatchAttempts);
    }
}
