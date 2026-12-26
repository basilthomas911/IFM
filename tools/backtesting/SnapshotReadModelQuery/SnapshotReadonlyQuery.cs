using System.Collections.Immutable;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery;

/// <summary>Compose inside an existing owned read-only repeatable-read transaction. No connection, evaluator or write dependency.</summary>
public sealed class SnapshotReadonlyQuery
{
    readonly string schema;readonly SnapshotQueryBounds bounds;readonly SnapshotReadModelMapper mapper;readonly EsDailySnapshotQueries existing;
    public SnapshotReadonlyQuery(string schema,EsDailyCanonicalLimits limits,SnapshotQueryBounds bounds)
    {
        this.schema=EsDailySnapshotSchema.Name(schema);SnapshotReadModelMapper.ValidateBounds(bounds);
        this.bounds=bounds;mapper=new(limits,bounds);existing=new(this.schema);
    }
    public async Task<SnapshotSessionPage> SessionAsync(IEnlistedPostgresTransaction transaction,SnapshotSessionRequest request,CancellationToken token=default)
    {
        Text(request.Namespace);Text(request.Scope);Text(request.Contract);Text(request.AfterEvaluationId,true);
        if(request.Limit<1||request.Limit>bounds.MaximumPage||request.FromEventNs.HasValue&&request.ThroughEventNs.HasValue&&request.FromEventNs>request.ThroughEventNs)
            throw new ArgumentOutOfRangeException(nameof(request));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(bounds.TimeoutMilliseconds);
        var read=new ReadOnlyBoundedTransaction(transaction,bounds.TimeoutMilliseconds);
        var rows=await existing.ForSessionAsync(read,request.Namespace,request.Scope,request.Contract,request.ValueDate,
            request.AfterEvaluationId,request.FromEventNs,request.ThroughEventNs,request.Limit+1,deadline.Token).ConfigureAwait(false);
        if(rows.Count>request.Limit+1)throw new InvalidDataException("Session query exceeded requested bound.");
        var results=ImmutableArray.CreateBuilder<SnapshotEvaluationView>();var after=request.AfterEvaluationId;
        foreach(var row in rows.Take(request.Limit))
        {
            deadline.Token.ThrowIfCancellationRequested();Text(row.EvaluationId);
            if(StringComparer.Ordinal.Compare(row.EvaluationId,after)<=0)throw new InvalidDataException("Session cursor order conflict.");
            after=row.EvaluationId;
            var view=mapper.Map(row,await Operators(read,row.EvaluationId,deadline.Token).ConfigureAwait(false));
            var id=view.Identity;var instrument=view.ReadonlySnapshot.InstrumentSession.Value;
            if(id.Namespace!=request.Namespace||id.EvaluationScopeId!=request.Scope||instrument?.Contract.Value!=request.Contract||
               instrument.ValueDate.Value!=request.ValueDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidDataException("Session query returned a foreign snapshot scope.");
            results.Add(view);
        }
        var page=new SnapshotSessionPage(results.ToImmutable(),rows.Count>request.Limit,results.Count==0?null:after);
        Response(page);return page;
    }
    public async Task<ImmutableArray<SnapshotEvaluationView>> TriggerAsync(IEnlistedPostgresTransaction transaction,string environmentNamespace,
        string scope,Guid trigger,CancellationToken token=default)
    {
        Text(environmentNamespace);Text(scope);if(trigger==Guid.Empty)throw new ArgumentException("Original trigger required.",nameof(trigger));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(bounds.TimeoutMilliseconds);
        var read=new ReadOnlyBoundedTransaction(transaction,bounds.TimeoutMilliseconds);
        // Fetch one sentinel so an unexpected fifth target cannot be silently hidden.
        var rows=await existing.ForTriggerAsync(read,environmentNamespace,scope,trigger,5,deadline.Token).ConfigureAwait(false);
        if(rows.Count>4)throw new InvalidDataException("Trigger has more than four targets.");
        var views=ImmutableArray.CreateBuilder<SnapshotEvaluationView>();var targets=new HashSet<EsDailyStrategyCode>();
        foreach(var row in rows)
        {
            deadline.Token.ThrowIfCancellationRequested();Text(row.EvaluationId);
            var view=mapper.Map(row,await Operators(read,row.EvaluationId,deadline.Token).ConfigureAwait(false));
            if(view.Identity.Namespace!=environmentNamespace||view.Identity.EvaluationScopeId!=scope||view.Identity.OriginalTriggerId!=trigger||!targets.Add(view.Identity.StrategyCode))
                throw new InvalidDataException("Trigger query returned foreign/duplicate target.");
            views.Add(view);
        }
        var result=views.ToImmutable();Response(result);return result;
    }
    async Task<IReadOnlyList<SnapshotPersistedOperatorRow>> Operators(IEnlistedPostgresTransaction tx,string evaluation,CancellationToken token)
    {
        return await tx.QueryAsync($"SELECT operator_ordinal,decision_id,content_hash,result_data::text,result_canonical,octet_length(result_data::text),octet_length(result_canonical) FROM {schema}.es_daily_strategy_operator_decision WHERE evaluation_id=$1 ORDER BY operator_ordinal LIMIT 6",[evaluation],r=>
        {
            if(r.GetInt32(5)>bounds.MaximumRowBytes||r.GetInt32(6)>bounds.MaximumRowBytes)throw new InvalidDataException("Operator source row exceeds bound.");
            return new SnapshotPersistedOperatorRow(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetFieldValue<byte[]>(4));
        },token).ConfigureAwait(false);
    }
    void Response<T>(T value)
    {
        // Bounded stream rejects overgrowth while encoding, before allocating an unbounded response buffer.
        using var sink=new CountingStream(bounds.MaximumResponseBytes);JsonSerializer.Serialize(sink,value,EsDailySnapshotJson.CreateOptions());
    }
    static void Text(string value,bool emptyAllowed=false)
    {if(value.Length>512||(!emptyAllowed&&string.IsNullOrWhiteSpace(value))||value.Any(char.IsControl))throw new ArgumentException("Invalid bounded query identity.");}
    sealed class ReadOnlyBoundedTransaction(IEnlistedPostgresTransaction inner,int milliseconds):IEnlistedPostgresTransaction
    {
        readonly PostgresQueryTimeout timeout=new(TimeSpan.FromMilliseconds(milliseconds));
        public Task<int> ExecuteAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? supplied=null)=>throw new InvalidOperationException("Snapshot presentation is read-only.");
        public Task<object?> ScalarAsync(string sql,object?[] p,CancellationToken token,PostgresQueryTimeout? supplied=null)=>throw new InvalidOperationException("No scalar command is declared by this query contract.");
        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] p,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? supplied=null)
        {if(!sql.StartsWith("SELECT ",StringComparison.Ordinal))throw new InvalidOperationException("Only declared SELECT queries are allowed.");return inner.QueryAsync(sql,p,map,token,timeout);}
    }
    sealed class CountingStream(int maximum):Stream
    {
        long count;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;
        public override long Length=>count;public override long Position{get=>count;set=>throw new NotSupportedException();}
        public override void Write(byte[] buffer,int offset,int length)=>Write(buffer.AsSpan(offset,length));
        public override void Write(ReadOnlySpan<byte> bytes){if(bytes.Length>maximum-count)throw new InvalidDataException("Snapshot query response exceeds declared byte bound.");count+=bytes.Length;}
        public override void Flush(){}public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();
        public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
}
