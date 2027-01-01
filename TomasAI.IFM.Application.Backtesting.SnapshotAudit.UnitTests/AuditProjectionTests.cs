using System.Data;
using System.Data.Common;
using MessagePack;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class AuditProjectionTests
{
    static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
    [Theory][InlineData(false)][InlineData(true)]
    public async Task Compact_decision_requires_original_snapshot_without_rewriting_it(bool conflictingHash)
    {
        var snapshot=EsDailySnapshotCapture.Capture(new("compact-unit","scope",Guid.NewGuid()),null,Limits)[0];
        var result=new EsDailyOperatorResult{DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=conflictingHash?new('a',64):snapshot.SnapshotHash!,Operator=EsDailyOperator.RegimeDiscovery,
            ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotApplicable,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="Fixture",ReasonCode="UNIT.NOT_APPLICABLE",Explanation="Observed  2.50; required 3.00.\n"+new string('x',5000)};
        var eventId=Guid.NewGuid();var source=EsDailyAuditEventFactory.Create(new EsDailyStrategyCompactPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded",Major:2),eventId.ToString("D"),result,null),eventId,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup("compact"),snapshot.Identity.EvaluationId,DateTime.UtcNow,Limits);
        var tx=new Transaction{Revision=1,SnapshotHash=snapshot.SnapshotHash,ParentIdentity=snapshot.Identity};
        var projection=new EsDailySnapshotProjection("audit_replacement",Limits);
        if(conflictingHash)await Assert.ThrowsAsync<InvalidDataException>(()=>projection.ApplyAsync(tx,source,2));
        else {Assert.True(await projection.ApplyAsync(tx,source,2));Assert.Equal(result.Explanation,tx.DecisionExplanation);using var stored=System.Text.Json.JsonDocument.Parse(tx.DecisionData!);Assert.Equal(result.Explanation,stored.RootElement.GetProperty("explanation").GetString());using var original=source.ReadPayload(Limits);Assert.Equal(result.Explanation,original.RootElement.GetProperty("result").GetProperty("explanation").GetString());}
        Assert.Null(tx.SnapshotBytes);
    }
    static EsDailyAuditEvent Incident(Guid identity,int minor=0,string explanation="source fault")=>EsDailyAuditEventFactory.Create(new EsDailyStrategyEvaluationIncidentRecorded(new("EsDailyStrategyEvaluationIncidentRecorded",Minor:minor),identity.ToString("D"),null,"SourceFault",explanation,null,new EsDailyCanonicalValue.Null(),null),identity,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup("test"),"incident",DateTime.UtcNow,Limits);
    [Fact]public void ExistingMessagePackEnvelopePreservesOriginalImmutablePayloadAndIdentity()
    {
        var original=Incident(Guid.NewGuid());var bytes=MessagePackSerializer.Serialize<EsDailyAuditEvent>(original);
        var copy=MessagePackSerializer.Deserialize<EsDailyAuditEvent>(bytes);
        Assert.Equal(original.Id,copy.Id);Assert.Equal(original.CommandId,copy.CommandId);Assert.Equal(original.PayloadSha256,copy.PayloadSha256);Assert.Equal(original.PayloadUtf8.ToArray(),copy.PayloadUtf8.ToArray());
        using var payload=copy.ReadPayload(Limits);Assert.Equal(original.Id.ToString("D"),payload.RootElement.GetProperty("eventId").GetString());
    }
    [Fact]public async Task RedeliveryIsIdempotentAndConflictingEventCannotOverwrite()
    {
        var transaction=new Transaction();var projection=new EsDailySnapshotProjection("audit_replacement",Limits);var identity=Guid.NewGuid();var source=Incident(identity);
        Assert.True(await projection.ApplyAsync(transaction,source,1));var count=transaction.Writes;
        Assert.True(await projection.ApplyAsync(transaction,source,1));Assert.Equal(count,transaction.Writes);
        await Assert.ThrowsAsync<InvalidDataException>(()=>projection.ApplyAsync(transaction,Incident(identity,explanation:"different"),1));
    }
    [Fact]public async Task UnknownSchemaPreservesRawPayloadAndDoesNotAdvanceSourceCheckpoint()
    {
        var transaction=new Transaction();var source=Incident(Guid.NewGuid(),1);
        Assert.False(await new EsDailySnapshotProjection("audit_replacement",Limits).ApplyAsync(transaction,source,1));
        Assert.Equal("Incompatible",transaction.State);Assert.Equal(0,transaction.Revision);Assert.Equal(source.PayloadUtf8.ToArray(),transaction.Payload);
    }
    [Fact]public async Task MissingCommittedRevisionRaisesGapBeforeAnyReadModelWrite()
    {
        var transaction=new Transaction();var error=await Assert.ThrowsAsync<EsDailyProjectionGapException>(()=>new EsDailySnapshotProjection("audit_replacement",Limits).ApplyAsync(transaction,Incident(Guid.NewGuid()),2));
        Assert.Equal(1,error.Expected);Assert.Equal(2,error.Observed);Assert.Null(transaction.Payload);
    }
    [Fact]public void UnsafeProjectionTargetRejectedAndBusinessTablesRemainExplicit()
    {
        Assert.Throws<ArgumentException>(()=>EsDailySnapshotSchema.Create("trade;drop schema trade"));
        var ddl=EsDailySnapshotSchema.Create("audit_replacement");Assert.Contains("es_daily_strategy_signal_state",ddl);Assert.Contains("es_daily_strategy_operator_decision",ddl);Assert.Contains("es_daily_strategy_selection_group",ddl);Assert.DoesNotContain("DROP ",ddl);
    }
    [Fact]public async Task InitialParentPreservesExactCanonicalSnapshotWithoutBusinessReadiness()
    {
        var snapshot=EsDailySnapshotCapture.Capture(new("audit-test","scope",Guid.NewGuid()),null,Limits)[0];
        var identity=Guid.NewGuid();var payload=new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),identity.ToString("D"),snapshot,"EvaluationRequested",[EsDailyOperator.RegimeDiscovery,EsDailyOperator.MarketCondition,EsDailyOperator.TradeSelection,EsDailyOperator.OrderComposition,EsDailyOperator.RiskManagement],null);
        var source=EsDailyAuditEventFactory.Create(payload,identity,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(snapshot.Identity.GroupId),snapshot.Identity.EvaluationId,DateTime.UtcNow,Limits);
        var transaction=new Transaction();Assert.True(await new EsDailySnapshotProjection("audit_replacement",Limits).ApplyAsync(transaction,source,1));
        Assert.Equal(EsDailyCanonical.Encode(EsDailyCanonical.SnapshotValue(snapshot),Limits),transaction.SnapshotBytes);
        Assert.Equal(snapshot.SnapshotHash,transaction.SnapshotHash);Assert.Equal("Projected",transaction.State);
    }
    sealed class Transaction:IEnlistedPostgresTransaction
    {
        public EsDailyIdentity? ParentIdentity;
        public string? DecisionExplanation;public string? DecisionData;
        public int Writes;public long Revision;public string? Hash;public string State="";public byte[]? Payload;public byte[]? SnapshotBytes;public string? SnapshotHash;
        public Task<int> ExecuteAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)
        {
            if(!sql.StartsWith("SELECT",StringComparison.Ordinal))Writes++;
            if(sql.Contains("INSERT INTO audit_replacement.es_daily_strategy_projection_event",StringComparison.Ordinal)){Hash=(string)p[3]!;Payload=(byte[])p[5]!;State="Pending";}
            if(sql.Contains("projection_state='Projected'",StringComparison.Ordinal))State="Projected";
            if(sql.Contains("projection_state='Incompatible'",StringComparison.Ordinal))State="Incompatible";
            if(sql.Contains("INSERT INTO audit_replacement.es_daily_strategy_projection_source",StringComparison.Ordinal))Revision=(long)p[1]!;
            return Task.FromResult(1);
        }
        public Task<object?> ScalarAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)
        {
            if(sql.Contains("INSERT INTO audit_replacement.es_daily_strategy_operator_decision",StringComparison.Ordinal)){DecisionExplanation=(string)p[9]!;DecisionData=(string)p[16]!;}
            if(sql.StartsWith("SELECT 1 FROM audit_replacement.es_daily_strategy_signal_state",StringComparison.Ordinal))
                return Task.FromResult<object?>(ParentIdentity is{} id&&Equals(p[0],id.EvaluationId)&&Equals(p[1],SnapshotHash)&&Equals(p[2],id.SnapshotId)&&Equals(p[3],id.GroupId)?1:null);
            if(sql.Contains("INSERT INTO audit_replacement.es_daily_strategy_signal_state",StringComparison.Ordinal)){SnapshotHash=(string)p[8]!;SnapshotBytes=(byte[])p[9]!;}
            return Task.FromResult<object?>(sql.StartsWith("SELECT revision",StringComparison.Ordinal)?Revision==0?null:Revision:1);
        }
        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] p,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null)
        {
            var values=new List<T>();if(Hash is null)return Task.FromResult<IReadOnlyList<T>>(values);
            var table=new DataTable();table.Columns.Add("hash",typeof(string));table.Columns.Add("state",typeof(string));table.Rows.Add(Hash,State);using var reader=table.CreateDataReader();while(reader.Read())values.Add(map(reader));return Task.FromResult<IReadOnlyList<T>>(values);
        }
    }
}
