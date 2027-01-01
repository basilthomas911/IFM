using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
public sealed record EsDailySignalAuditRow(string EvaluationId,string SnapshotHash,string SnapshotJson,string OperatorLinksJson,string RecordingState,string? FinalizedJson,string? GroupJson);
public sealed record EsDailyAuditProjectionIssue(Guid EventIdentity,string Stream,long Revision,string State,string? Diagnostic);
public sealed record EsDailyAuditProjectionProgress(string Stream,long ProjectedRevision,long ObservedCommittedHead,bool CaughtUp);
/// <summary>Explicit readonly projection queries. Incomplete/lag evidence is never converted into NoTrade.</summary>
public sealed class EsDailySnapshotQueries(string schema="trade")
{
    readonly string prefix=EsDailySnapshotSchema.Name(schema);
    public async Task<EsDailyAuditProjectionProgress> ProgressAsync(IEnlistedPostgresTransaction readOnlyTransaction,string stream,long actualCommittedHead,CancellationToken token=default)
    {
        if(actualCommittedHead<0)throw new ArgumentOutOfRangeException(nameof(actualCommittedHead));
        var value=await readOnlyTransaction.ScalarAsync($"SELECT revision FROM {prefix}.es_daily_strategy_projection_source WHERE stream=$1",[stream],token).ConfigureAwait(false);
        var revision=value is null?0:Convert.ToInt64(value,System.Globalization.CultureInfo.InvariantCulture);
        return new(stream,revision,actualCommittedHead,revision==actualCommittedHead);
    }
    public Task<IReadOnlyList<EsDailySignalAuditRow>> ForTriggerAsync(IEnlistedPostgresTransaction readOnlyTransaction,string environmentNamespace,string scope,Guid trigger,int limit=4,CancellationToken token=default)
    {
        if(limit is <1 or >100)throw new ArgumentOutOfRangeException(nameof(limit));
        return readOnlyTransaction.QueryAsync($"SELECT s.evaluation_id,s.snapshot_hash,s.snapshot_data::text,s.operator_links::text,s.recording_state,s.finalized_data::text,g.group_evidence::text FROM {prefix}.es_daily_strategy_signal_state s LEFT JOIN {prefix}.es_daily_strategy_selection_group g ON s.group_id=g.group_id WHERE s.namespace=$1 AND s.scope_id=$2 AND s.trigger_id=$3 ORDER BY s.evaluation_id LIMIT $4",[environmentNamespace,scope,trigger,limit],r=>new EsDailySignalAuditRow(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6)),token);
    }
    public Task<IReadOnlyList<EsDailyAuditProjectionIssue>> IssuesAsync(IEnlistedPostgresTransaction readOnlyTransaction,string stream,int limit=100,CancellationToken token=default)
    {
        if(limit is <1 or >1000)throw new ArgumentOutOfRangeException(nameof(limit));
        return readOnlyTransaction.QueryAsync($"SELECT event_identity,stream,revision,projection_state,diagnostic FROM {prefix}.es_daily_strategy_projection_event WHERE stream=$1 AND projection_state<>'Projected' ORDER BY revision LIMIT $2",[stream,limit],r=>new EsDailyAuditProjectionIssue(r.GetGuid(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.IsDBNull(4)?null:r.GetString(4)),token);
    }
    public Task<IReadOnlyList<EsDailySignalAuditRow>> ForSessionAsync(IEnlistedPostgresTransaction readOnlyTransaction,string environmentNamespace,string scope,string contract,DateOnly valueDate,string afterEvaluationId="",long? fromEventNs=null,long? throughEventNs=null,int limit=100,CancellationToken token=default)
    {
        if(limit is <1 or >1000)throw new ArgumentOutOfRangeException(nameof(limit));
        if(fromEventNs.HasValue&&throughEventNs.HasValue&&fromEventNs>throughEventNs)throw new ArgumentException("Invalid explicit event-time query interval.");
        return readOnlyTransaction.QueryAsync($"SELECT s.evaluation_id,s.snapshot_hash,s.snapshot_data::text,s.operator_links::text,s.recording_state,s.finalized_data::text,g.group_evidence::text FROM {prefix}.es_daily_strategy_signal_state s LEFT JOIN {prefix}.es_daily_strategy_selection_group g ON s.group_id=g.group_id WHERE s.namespace=$1 AND s.scope_id=$2 AND s.contract=$3 AND s.value_date=$4 AND s.evaluation_id>$5 AND ($6::bigint IS NULL OR s.exchange_event_ns>=$6) AND ($7::bigint IS NULL OR s.exchange_event_ns<=$7) ORDER BY s.evaluation_id LIMIT $8",[environmentNamespace,scope,contract,valueDate,afterEvaluationId,fromEventNs,throughEventNs,limit],r=>new EsDailySignalAuditRow(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6)),token);
    }
}
