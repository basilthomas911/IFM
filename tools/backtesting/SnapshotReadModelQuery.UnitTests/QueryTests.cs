using System.Data;
using System.Data.Common;
using System.Collections.Immutable;
using Ifm.SnapshotReadModelQuery;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery.UnitTests;

public sealed class QueryTests
{
    static SnapshotReadonlyQuery Query(SnapshotQueryBounds? bounds=null)=>new("trade",Fixture.Limits,bounds??Fixture.Bounds);
    static SnapshotSessionRequest Request(int limit=20,string after="")=>new("query-test","isolated","ES-test",new(2026,12,19),after,Limit:limit);
    [Fact]public async Task SessionUsesExistingSp08CursorAndScopedParameterContractWithOneSentinel()
    {
        var rows=Enumerable.Range(0,3).Select(_=>new Fixture()).OrderBy(f=>f.Row.EvaluationId,StringComparer.Ordinal).ToArray();
        var tx=new ReadTransaction(rows);var page=await Query().SessionAsync(tx,Request(2));
        Assert.Equal(2,page.Evaluations.Length);Assert.True(page.HasMore);Assert.Equal(rows[1].Row.EvaluationId,page.NextEvaluationId);
        Assert.Equal(rows.Take(2).Select(f=>f.Row.EvaluationId),page.Evaluations.Select(v=>v.Identity.EvaluationId));
        var request=tx.Calls[0];Assert.Contains("s.evaluation_id>$5",request.Sql);Assert.Contains("ORDER BY s.evaluation_id LIMIT $8",request.Sql);
        Assert.Equal(new object?[]{"query-test","isolated","ES-test",new DateOnly(2026,12,19),"",null,null,3},request.Parameters);
        Assert.All(tx.Calls,c=>{Assert.StartsWith("SELECT ",c.Sql);Assert.NotNull(c.Timeout);Assert.Equal(TimeSpan.FromMilliseconds(2000),c.Timeout!.StatementTimeout);});
        var next=await Query().SessionAsync(tx,Request(2,page.NextEvaluationId!));Assert.Single(next.Evaluations);Assert.False(next.HasMore);
        Assert.Equal(rows[2].Row.EvaluationId,next.Evaluations[0].Identity.EvaluationId);
    }
    [Fact]public async Task TriggerPreservesFourTargetsAndExactlyFiveActualOperatorsEach()
    {
        var trigger=Guid.NewGuid();var tx=new ReadTransaction(Enum.GetValues<EsDailyStrategyCode>().Select(t=>new Fixture(t,trigger:trigger)).ToArray());
        var rows=await Query().TriggerAsync(tx,"query-test","isolated",trigger);
        Assert.Equal(4,rows.Length);Assert.Equal(4,rows.Select(r=>r.Identity.StrategyCode).Distinct().Count());
        Assert.All(rows,r=>{Assert.Equal(trigger,r.Identity.OriginalTriggerId);Assert.Equal(5,r.Operators.Count(s=>s.ActualResult is not null));});
        Assert.Equal(5,tx.Calls[0].Parameters[3]); // Sentinel prevents silently cropping a fifth target.
    }
    [Fact]public async Task AbsentTriggerIsEmptyWithoutInventingFourEvaluations()
    {var tx=new ReadTransaction([]);Assert.Empty(await Query().TriggerAsync(tx,"query-test","isolated",Guid.NewGuid()));Assert.Single(tx.Calls);}
    [Theory][InlineData(0)][InlineData(21)]
    public async Task OverLimitOrZeroRequestsRejectBeforeAnyRead(int limit)
    {var tx=new ReadTransaction([]);await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>Query().SessionAsync(tx,Request(limit)));Assert.Empty(tx.Calls);}
    [Fact]public async Task UnsafeSchemaAndIdentityRejectBeforeAnyRead()
    {
        Assert.Throws<ArgumentException>(()=>new SnapshotReadonlyQuery("trade;DROP",Fixture.Limits,Fixture.Bounds));
        var tx=new ReadTransaction([]);await Assert.ThrowsAsync<ArgumentException>(()=>Query().SessionAsync(tx,Request() with{Namespace="line\nbreak"}));Assert.Empty(tx.Calls);
    }
    [Fact]public async Task ForeignSnapshotCannotHideBehindDenormalizedSessionColumns()
    {var tx=new ReadTransaction([new Fixture()]);await Assert.ThrowsAsync<InvalidDataException>(()=>Query().SessionAsync(tx,Request() with{Scope="foreign"}));}
    [Fact]public async Task OriginalCallerCancellationIsHonoredBeforeAnyRead()
    {var tx=new ReadTransaction([]);using var stop=new CancellationTokenSource();stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Query().SessionAsync(tx,Request(),stop.Token));Assert.Empty(tx.Calls);}
    [Fact]public async Task FiniteDeadlineCancelsAStalledReadRatherThanReturningAnEmptyPage()
    {var tx=new ReadTransaction([]){Stall=true};await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Query(Fixture.Bounds with{TimeoutMilliseconds=25}).SessionAsync(tx,Request()));Assert.Single(tx.Calls);}
    [Fact]public async Task OversizedOperatorRejectedBeforeItsTextOrCanonicalBytesAreMaterialized()
    {
        var f=new Fixture();var tx=new ReadTransaction([f]){AdvertisedOperatorBytes=Fixture.Bounds.MaximumRowBytes+1};
        await Assert.ThrowsAsync<InvalidDataException>(()=>Query().SessionAsync(tx,Request()));
    }
    [Fact]public async Task BoundedResponseIsRejectedWholeRatherThanTruncated()
    {
        var f=new Fixture(finalized:false);
        for(var i=0;i<5;i++){f.Results[i]=f.Results[i] with{Explanation=new('x',16000),PreviousResults=f.Results.Take(i).Select(Fixture.Reference).ToImmutableArray()};f.Operators[i]=Fixture.Stored(f.Results[i]);}
        f.Row=f.Row with{OperatorLinksJson=Fixture.Links(f.Results)};
        var bounds=Fixture.Bounds with{MaximumRowBytes=65536,MaximumResponseBytes=65536};
        var error=await Assert.ThrowsAsync<InvalidDataException>(()=>Query(bounds).SessionAsync(new ReadTransaction([f]),Request()));
        Assert.Contains("response exceeds",error.Message);
    }
    sealed record ReadCall(string Sql,object?[] Parameters,PostgresQueryTimeout? Timeout);
    sealed class ReadTransaction(Fixture[] rows):IEnlistedPostgresTransaction
    {
        internal readonly List<ReadCall> Calls=[];internal bool Stall;internal int? AdvertisedOperatorBytes;
        public Task<int> ExecuteAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("Test prohibits every write.");
        public Task<object?> ScalarAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("Undeclared scalar access.");
        public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] p,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null)
        {
            token.ThrowIfCancellationRequested();Calls.Add(new(sql,p,timeout));
            if(Stall)await Task.Delay(Timeout.InfiniteTimeSpan,token);
            var table=new DataTable();
            if(sql.Contains("es_daily_strategy_operator_decision",StringComparison.Ordinal))
            {
                table.Columns.Add("ordinal",typeof(int));table.Columns.Add("id",typeof(string));table.Columns.Add("hash",typeof(string));table.Columns.Add("json",typeof(string));table.Columns.Add("canonical",typeof(byte[]));table.Columns.Add("json_bytes",typeof(int));table.Columns.Add("canonical_bytes",typeof(int));
                foreach(var r in rows.Single(f=>f.Row.EvaluationId==(string)p[0]!).Operators)
                    table.Rows.Add(r.Ordinal,r.DecisionId,r.ContentSha256,r.ResultJson,r.CanonicalBytes,AdvertisedOperatorBytes??System.Text.Encoding.UTF8.GetByteCount(r.ResultJson),r.CanonicalBytes.Length);
            }
            else
            {
                for(var i=0;i<7;i++)table.Columns.Add("c"+i,typeof(string));
                var selected=rows.OrderBy(f=>f.Row.EvaluationId,StringComparer.Ordinal).AsEnumerable();
                if(sql.Contains("s.evaluation_id>$5",StringComparison.Ordinal))selected=selected.Where(f=>StringComparer.Ordinal.Compare(f.Row.EvaluationId,(string)p[4]!)>0);
                else selected=selected.Where(f=>f.Snapshot.Identity.OriginalTriggerId==(Guid)p[2]!);
                foreach(var f in selected.Take((int)p[^1]!)){var r=f.Row;table.Rows.Add(r.EvaluationId,r.SnapshotHash,r.SnapshotJson,r.OperatorLinksJson,r.RecordingState,r.FinalizedJson is null?DBNull.Value:r.FinalizedJson,r.GroupJson is null?DBNull.Value:r.GroupJson);}
            }
            var result=new List<T>();using var reader=table.CreateDataReader();while(reader.Read())result.Add(map(reader));return result;
        }
    }
}
