using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed class WorkflowAuditIsolationTests
{
    static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
    sealed class ThrowingSink:IEsDailySnapshotDecisionSink
    {
        public List<EsDailyOperatorResult> Actual=[];public int Initial;
        public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken token){Initial++;throw new InvalidOperationException("Synthetic audit outage");}
        public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Actual.Add(result);throw new InvalidOperationException("Synthetic audit outage");}
    }
    static EvaluateEsDailyStrategySnapshotCommand Command()
    {
        var snapshot=EsDailySnapshotCapture.Capture(new("audit-isolation-unit","scope",Guid.NewGuid()),null,Limits)[0];
        EsDailyNumber N(string value)=>new(EsDailyNumericType.Int64,"technical","unit-fixture",value);
        return new(new("EvaluateEsDailyStrategySnapshotCommand"),snapshot,new(),new("unit","1","source","scenario","physical",N("0"),N("0"),N("1"),N("1")),"unit");
    }
    [Fact]public async Task ThrowingInitialAndOperatorAuditCannotSuppressActualFiveStageDecisions()
    {
        var sink=new ThrowingSink();long tick=0;var workflow=new EsDailySnapshotWorkflow(sink,()=>Interlocked.Increment(ref tick),Limits,"unit-physical");
        await workflow.EvaluateAsync(Command());Assert.Equal(1,sink.Initial);Assert.Equal(5,sink.Actual.Count);Assert.Equal(6,workflow.AuditFailureCount);Assert.Equal(6,workflow.AuditFailures.Length);
        Assert.Equal(EsDailyBusinessDecision.InputUnavailable,sink.Actual[0].BusinessDecision);Assert.All(sink.Actual.Skip(1),r=>Assert.Equal(EsDailyBusinessDecision.BlockedByUpstream,r.BusinessDecision));
        Assert.All(sink.Actual,r=>Assert.Equal(EsDailyExecutionStatus.Evaluated,r.ExecutionStatus));
    }
    sealed class CancellingSink(CancellationTokenSource cancellation):IEsDailySnapshotDecisionSink
    {
        public int Stages;
        public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken token){cancellation.Cancel();throw new OperationCanceledException(token);}
        public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Stages++;return ValueTask.CompletedTask;}
    }
    [Fact]public async Task ActualInvocationCancellationIsHonoredRatherThanRecordedAsAuditSuccess()
    {
        using var cancellation=new CancellationTokenSource();var sink=new CancellingSink(cancellation);var workflow=new EsDailySnapshotWorkflow(sink,()=>1,Limits,"unit-physical");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>workflow.EvaluateAsync(Command(),cancellation.Token).AsTask());Assert.Equal(0,sink.Stages);Assert.Equal(0,workflow.AuditFailureCount);
    }
}
