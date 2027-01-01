using System.Data.Common;
using System.Reflection;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Application.EventSourcing;
public sealed class RebuildAndLimitTests
{
    [Fact]public void RebuildComparisonSeparatesParityFromIncompatibleSourceCompleteness()
    {
        var original=new EsDailyProjectionManifest("original",4,20,1,0,"canonical-evidence");
        Assert.True(EsDailyProjectionComparison.Compare(original,original with{Schema="replacement"}).Equivalent);
        Assert.False(EsDailyProjectionComparison.Compare(original,original with{CanonicalEvidenceHash="changed"}).Equivalent);
        var comparison=EsDailyProjectionComparison.Compare(original,original with{Issues=1});Assert.True(comparison.Equivalent);Assert.False(comparison.Complete);
    }
    [Theory][InlineData(2,0,1,100)][InlineData(0,101,10,100)]
    public async Task ComparisonBudgetsRejectBeforeLoadingAnyPayload(long rows,long bytes,int rowLimit,long byteLimit)
    {
        var transaction=new BudgetTransaction(rows,bytes);
        await Assert.ThrowsAsync<InvalidDataException>(()=>EsDailyProjectionComparison.ObserveAsync(transaction,"replacement",maximumRows:rowLimit,maximumCanonicalBytes:byteLimit));
    }
    public class SourceProxy:DispatchProxy
    {
        public AggregateCheckpointWindow Window{get;set;}=new(0,[]);public int Calls;
        protected override object? Invoke(MethodInfo? method,object?[]? args){Calls++;if(method?.Name=="ReadAggregateCheckpointWindowAsync")return Task.FromResult(Window);throw new InvalidOperationException("Unexpected source operation.");}
    }
    [Fact]public async Task BoundedCommittedReaderRejectsOversizedRequestsBeforeDatabaseCall()
    {
        var source=DispatchProxy.Create<IEventSourceActorDbReadContext,SourceProxy>();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>new EsDailyCommittedAuditReader(source,2).ReadAsync("audit",1,3,CancellationToken.None));
        Assert.Equal(0,((SourceProxy)(object)source).Calls);
    }
    [Fact]public async Task MissingCommittedSourceCannotBeInventedForGapFill()
    {
        var source=DispatchProxy.Create<IEventSourceActorDbReadContext,SourceProxy>();
        var error=await Assert.ThrowsAsync<EsDailyProjectionGapException>(()=>new EsDailyCommittedAuditReader(source).ReadAsync("audit",1,2,CancellationToken.None));
        Assert.Equal(1,error.Expected);Assert.Equal(2,error.Observed);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task ExistingCommittedRangeUsesOriginalRevisionsAndRejectsCrossStreamOwnership(bool crossStream)
    {
        var source=DispatchProxy.Create<IEventSourceActorDbReadContext,SourceProxy>();var proxy=(SourceProxy)(object)source;
        var stream=EsDailyAuditEventFactory.StreamForGroup("range");
        EsDailyStrategyEvaluationIncidentRecordedEvent Audit()
        {
            var identity=Guid.NewGuid();return (EsDailyStrategyEvaluationIncidentRecordedEvent)EsDailyAuditEventFactory.Create(new EsDailyStrategyEvaluationIncidentRecorded(new("EsDailyStrategyEvaluationIncidentRecorded"),identity.ToString("D"),null,"diagnostic","original committed evidence",null,new EsDailyCanonicalValue.Null(),null),identity,Guid.NewGuid(),crossStream?EsDailyAuditEventFactory.StreamForGroup("wrong"):stream,"incident",DateTime.UtcNow,new(128,4*1024*1024,100000));
        }
        var first=Audit();var second=Audit();
        AggregateCheckpointRow Row(EsDailyStrategyEvaluationIncidentRecordedEvent audit,long revision)=>new(2,AggregateCheckpointRowKind.SourceEvent,0,new(){StreamVersion=revision,EventVersion=100+revision,EventTypeName=audit.GetType().FullName!,EventData=EventLogMessagePackCodec.Shared.Serialize(audit)});
        proxy.Window=new(2,[Row(second,2),Row(first,1)]);
        var reader=new EsDailyCommittedAuditReader(source);
        if(crossStream)await Assert.ThrowsAsync<InvalidDataException>(()=>reader.ReadAsync(stream,1,2,CancellationToken.None));
        else{var rows=await reader.ReadAsync(stream,1,2,CancellationToken.None);Assert.Equal(new long[]{1,2},rows.Select(r=>r.Revision));Assert.Equal(first.Id,rows[0].Event.Id);Assert.Equal(second.Id,rows[1].Event.Id);}
        Assert.Equal(1,proxy.Calls);
    }
    sealed class BudgetTransaction(long rows,long bytes):IEnlistedPostgresTransaction
    {
        int calls;
        public Task<int> ExecuteAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("No writes permitted.");
        public Task<object?> ScalarAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)=>Task.FromResult<object?>(++calls==1?rows:bytes);
        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] p,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("Payload query must not run after quota failure.");
    }
}
