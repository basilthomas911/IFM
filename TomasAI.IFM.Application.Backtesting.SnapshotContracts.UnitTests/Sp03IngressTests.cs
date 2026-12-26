using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
public sealed class Sp03IngressTests
{
    sealed class Source(bool fail=false):IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>fail?throw new InvalidOperationException("source unavailable"):null;}
    sealed class Sink(bool fail=false):IEsDailySnapshotCommandDispatcher
    {
        public List<EvaluateEsDailyStrategySnapshotCommand> Commands {get;}=[];
        public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token){Commands.Add(command);if(fail)throw new NotSupportedException("SP05 unbound");return ValueTask.CompletedTask;}
    }
    static EsDailySnapshotCaptureTrigger Trigger()=>new("test","scope",Guid.NewGuid());
    static EsDailySnapshotIngress Route(Sink sink,bool failSource=false)=>new(new Source(failSource),sink,_=>new("test","1","source","scenario","physical",N(0),N(0),N(1),N(1)),new(128,4*1024*1024,100000));
    static EsDailyNumber N(long value)=>new(EsDailyNumericType.Int64,"technical","test",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    [Fact]public async Task MissingEverythingStillDispatchesFourWithLiveIdempotencyAndConflicts()
    {
        var sink=new Sink();var route=Route(sink);var trigger=Trigger();
        Assert.Equal(4,(await route.ReceiveAsync(new(trigger,EsDailyDeliveryKind.LiveCompletion))).SnapshotCount);
        Assert.Equal(4,sink.Commands.Count);
        Assert.Equal("Duplicate",(await route.ReceiveAsync(new(trigger with{CapturedNs=42,KnowledgeCutNs=42},EsDailyDeliveryKind.LiveCompletion))).Disposition);
        Assert.Equal("ConflictingDuplicate",(await route.ReceiveAsync(new(trigger with{SourceOrdinal=42},EsDailyDeliveryKind.LiveCompletion))).Disposition);
        Assert.Equal(4,sink.Commands.Count);
    }
    [Fact]public async Task RecoveryAndUnknownNeverDispatchOrReserveIdentity()
    {
        var sink=new Sink();var route=Route(sink);var trigger=Trigger();
        foreach(var kind in new[]{EsDailyDeliveryKind.Recovery,EsDailyDeliveryKind.CatchUp,EsDailyDeliveryKind.Unknown})Assert.Equal(0,(await route.ReceiveAsync(new(trigger,kind))).DispatchAttempts);
        Assert.Equal(4,(await route.ReceiveAsync(new(trigger,EsDailyDeliveryKind.SuppliedSnapshot))).DispatchAttempts);
    }
    [Fact]public async Task FaultsAreExplicitAndNeverRetried()
    {
        var sink=new Sink(true);var route=Route(sink,true);var trigger=Trigger();
        var result=await route.ReceiveAsync(new(trigger,EsDailyDeliveryKind.LiveCompletion));
        Assert.Equal(4,result.SnapshotCount);Assert.Equal(4,result.DispatchAttempts);Assert.Equal(5,result.Failures.Length);
        Assert.Equal("TechnicalDispatchFailure",result.Disposition);
        Assert.Equal("Duplicate",(await route.ReceiveAsync(new(trigger,EsDailyDeliveryKind.LiveCompletion))).Disposition);
        Assert.Equal(4,sink.Commands.Count);
    }
    [Fact]public async Task CancellationCapturesFourWithoutDispatching()
    {
        var sink=new Sink();var route=Route(sink);using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        var result=await route.ReceiveAsync(new(Trigger(),EsDailyDeliveryKind.LiveCompletion),cancellation.Token);
        Assert.Equal(4,result.SnapshotCount);Assert.Equal(0,result.DispatchAttempts);Assert.Equal(4,result.Failures.Length);Assert.Empty(sink.Commands);
    }
}
