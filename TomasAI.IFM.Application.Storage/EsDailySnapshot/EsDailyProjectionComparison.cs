using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
public sealed record EsDailyProjectionManifest(string Schema,int Signals,int Decisions,int Groups,int Issues,string CanonicalEvidenceHash);
public sealed record EsDailyProjectionComparisonResult(bool Equivalent,bool Complete,EsDailyProjectionManifest Original,EsDailyProjectionManifest Replacement);
/// <summary>Read-only parity evidence. Produces no cutover, deletion, strategy or financial operations.</summary>
public static class EsDailyProjectionComparison
{
    public static Task<EsDailyProjectionManifest> ObserveReadOnlyAsync(IPostgresEventTransaction owner,string schema,CancellationToken token=default,int maximumRows=10000,long maximumCanonicalBytes=64*1024*1024)=>
        owner.ExecuteReadOnlySnapshotAsync((transaction,cancellation)=>ObserveAsync(transaction,schema,cancellation,maximumRows,maximumCanonicalBytes),token);
    public static async Task<EsDailyProjectionManifest> ObserveAsync(IEnlistedPostgresTransaction readOnlyTransaction,string schema,CancellationToken token=default,int maximumRows=10000,long maximumCanonicalBytes=64*1024*1024)
    {
        if(maximumRows<1||maximumCanonicalBytes<1)throw new ArgumentOutOfRangeException(nameof(maximumRows));
        schema=EsDailySnapshotSchema.Name(schema);
        var count=await readOnlyTransaction.ScalarAsync($"SELECT (SELECT count(*) FROM {schema}.es_daily_strategy_signal_state)+(SELECT count(*) FROM {schema}.es_daily_strategy_operator_decision)+(SELECT count(*) FROM {schema}.es_daily_strategy_selection_group)+(SELECT count(*) FROM {schema}.es_daily_strategy_projection_source)",[],token).ConfigureAwait(false);
        if(Convert.ToInt64(count,System.Globalization.CultureInfo.InvariantCulture)>maximumRows)throw new InvalidDataException("Projection comparison row budget exceeded before loading payloads.");
        var size=await readOnlyTransaction.ScalarAsync($"SELECT coalesce((SELECT sum(octet_length(snapshot_canonical)+octet_length(coalesce(finalized_data::text,''))+octet_length(operator_links::text)) FROM {schema}.es_daily_strategy_signal_state),0)+coalesce((SELECT sum(octet_length(result_canonical)) FROM {schema}.es_daily_strategy_operator_decision),0)+coalesce((SELECT sum(octet_length(group_canonical)) FROM {schema}.es_daily_strategy_selection_group),0)",[],token).ConfigureAwait(false);
        if(Convert.ToInt64(size,System.Globalization.CultureInfo.InvariantCulture)>maximumCanonicalBytes)throw new InvalidDataException("Projection comparison byte budget exceeded before loading payloads.");
        var signals=await readOnlyTransaction.QueryAsync($"SELECT evaluation_id,snapshot_hash,encode(snapshot_canonical,'hex'),coalesce(finalized_data::text,'null'),operator_links::text,recording_state FROM {schema}.es_daily_strategy_signal_state ORDER BY evaluation_id",[],r=>ImmutableArray.Create(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5)),token).ConfigureAwait(false);
        var decisions=await readOnlyTransaction.QueryAsync($"SELECT evaluation_id,operator_ordinal::text,decision_id,content_hash,encode(result_canonical,'hex') FROM {schema}.es_daily_strategy_operator_decision ORDER BY evaluation_id,operator_ordinal",[],r=>ImmutableArray.Create(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4)),token).ConfigureAwait(false);
        var groups=await readOnlyTransaction.QueryAsync($"SELECT group_id,content_hash,encode(group_canonical,'hex') FROM {schema}.es_daily_strategy_selection_group ORDER BY group_id",[],r=>ImmutableArray.Create(r.GetString(0),r.GetString(1),r.GetString(2)),token).ConfigureAwait(false);
        var checkpoints=await readOnlyTransaction.QueryAsync($"SELECT stream,revision::text,event_identity::text,payload_hash FROM {schema}.es_daily_strategy_projection_source ORDER BY stream",[],r=>ImmutableArray.Create(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3)),token).ConfigureAwait(false);
        var issues=await readOnlyTransaction.ScalarAsync($"SELECT count(*) FROM {schema}.es_daily_strategy_projection_event WHERE projection_state<>'Projected'",[],token).ConfigureAwait(false);
        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Signals=signals,Decisions=decisions,Groups=groups,Checkpoints=checkpoints});
        return new(schema,signals.Count,decisions.Count,groups.Count,Convert.ToInt32(issues,System.Globalization.CultureInfo.InvariantCulture),Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    public static EsDailyProjectionComparisonResult Compare(EsDailyProjectionManifest original,EsDailyProjectionManifest replacement)=>
        new(original.CanonicalEvidenceHash==replacement.CanonicalEvidenceHash&&original.Signals==replacement.Signals&&original.Decisions==replacement.Decisions&&original.Groups==replacement.Groups,
            original.Issues==0&&replacement.Issues==0,original,replacement);
}
