using Npgsql;
using NpgsqlTypes;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
public sealed partial class EsDailyBinaryAuditWriter
{
 static async Task CopyShared(NpgsqlConnection db,List<SharedRow> rows,EsDailyBinaryAuditBuffer buffer,CancellationToken t)
 {await using var w=await db.BeginBinaryImportAsync("COPY audit_shared_stage FROM STDIN (FORMAT BINARY)",t);foreach(var row in rows){await w.StartRowAsync(t);await w.WriteAsync(row.Id,NpgsqlDbType.Uuid,t);await w.WriteAsync(row.Kind,NpgsqlDbType.Smallint,t);await w.WriteAsync(buffer.Slice(row.Payload),NpgsqlDbType.Bytea,t);}await w.CompleteAsync(t);}
 static async Task CopySource(NpgsqlConnection db,List<SourceRow> rows,EsDailyBinaryAuditBuffer buffer,EsDailyBinaryAuditScope scope,CancellationToken t)
 {
  await using var w=await db.BeginBinaryImportAsync("COPY audit_source_stage FROM STDIN (FORMAT BINARY)",t);
  foreach(var row in rows){await w.StartRowAsync(t);await w.WriteAsync(row.Id,NpgsqlDbType.Uuid,t);await Scope(w,scope,t);await w.WriteAsync(row.Group,NpgsqlDbType.Text,t);await w.WriteAsync(row.Evaluation,NpgsqlDbType.Text,t);await w.WriteAsync(row.Snapshot,NpgsqlDbType.Text,t);await w.WriteAsync(row.Kind,NpgsqlDbType.Smallint,t);await w.WriteAsync(row.Ordinal,NpgsqlDbType.Smallint,t);await w.WriteAsync(buffer.Slice(row.Payload),NpgsqlDbType.Bytea,t);}await w.CompleteAsync(t);
 }
 static async Task CopySnapshots(NpgsqlConnection db,List<SnapshotRow> rows,EsDailyBinaryAuditBuffer buffer,EsDailyBinaryAuditScope scope,CancellationToken t)
 {
  await using var w=await db.BeginBinaryImportAsync("COPY audit_snapshot_stage FROM STDIN (FORMAT BINARY)",t);
  foreach(var row in rows){var s=row.Evaluation.Snapshot!;var id=s.Identity;await w.StartRowAsync(t);await Scope(w,scope,t);await w.WriteAsync(id.EvaluationId,NpgsqlDbType.Text,t);await w.WriteAsync(id.SnapshotId,NpgsqlDbType.Text,t);await w.WriteAsync(id.GroupId,NpgsqlDbType.Text,t);await w.WriteAsync(row.RuntimeId,NpgsqlDbType.Uuid,t);await w.WriteAsync(id.StrategyCode.ToString(),NpgsqlDbType.Text,t);await w.WriteAsync(id.OriginalTriggerId,NpgsqlDbType.Uuid,t);await w.WriteAsync(s.InstrumentSession.Value?.Contract.Value??"",NpgsqlDbType.Text,t);await Nullable(w,Ns(s.ObservationCut.Value?.GeneratedNs),t);await Nullable(w,Ns(s.ObservationCut.Value?.SignalCreatedNs),t);await Nullable(w,Ns(s.ObservationCut.Value?.SourceOrdinal),t);await w.WriteAsync(buffer.Slice(row.Trigger),NpgsqlDbType.Bytea,t);await w.WriteAsync(row.Milestones,NpgsqlDbType.Array|NpgsqlDbType.Text,t);await w.WriteAsync(row.SnapshotEvent,NpgsqlDbType.Uuid,t);await w.WriteAsync(row.FinalEvent,NpgsqlDbType.Uuid,t);}await w.CompleteAsync(t);
 }
 static async Task CopyDecisions(NpgsqlConnection db,List<DecisionRow> rows,EsDailyBinaryAuditScope scope,CancellationToken t)
 {
  await using var w=await db.BeginBinaryImportAsync("COPY audit_decision_stage FROM STDIN (FORMAT BINARY)",t);
  foreach(var row in rows){var d=row.Decision;await w.StartRowAsync(t);await Scope(w,scope,t);await w.WriteAsync(d.Identity.EvaluationId,NpgsqlDbType.Text,t);await w.WriteAsync((short)d.Operator,NpgsqlDbType.Smallint,t);await w.WriteAsync(d.DecisionId,NpgsqlDbType.Text,t);await w.WriteAsync(d.Operator.ToString(),NpgsqlDbType.Text,t);await w.WriteAsync(d.ExecutionStatus.ToString(),NpgsqlDbType.Text,t);if(d.BusinessDecision is{} business)await w.WriteAsync(business.ToString(),NpgsqlDbType.Text,t);else await w.WriteNullAsync(t);await w.WriteAsync(d.ReasonCode,NpgsqlDbType.Text,t);await w.WriteAsync(d.Explanation,NpgsqlDbType.Text,t);await w.WriteAsync(row.Event,NpgsqlDbType.Uuid,t);}await w.CompleteAsync(t);
 }
 static async Task CopyRouting(NpgsqlConnection db,List<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation> rows,EsDailyBinaryAuditScope scope,CancellationToken t)
 {
  await using var w=await db.BeginBinaryImportAsync("COPY audit_routing_stage FROM STDIN (FORMAT BINARY)",t);
  foreach(var row in rows){await w.StartRowAsync(t);await Scope(w,scope,t);await w.WriteAsync(row.GroupId,NpgsqlDbType.Uuid,t);await w.WriteAsync(row.OriginalTriggerId,NpgsqlDbType.Uuid,t);await Nullable(w,row.SourceOrdinal,t);await Nullable(w,row.GeneratedNs,t);await w.WriteAsync(row.Contract,NpgsqlDbType.Text,t);await w.WriteAsync(row.GroupId,NpgsqlDbType.Uuid,t);}await w.CompleteAsync(t);
 }
 static async Task Scope(NpgsqlBinaryImporter w,EsDailyBinaryAuditScope s,CancellationToken t){await w.WriteAsync(s.Namespace,NpgsqlDbType.Text,t);await w.WriteAsync(s.EvaluationScopeId,NpgsqlDbType.Text,t);await w.WriteAsync(s.Generation,NpgsqlDbType.Bigint,t);await w.WriteAsync(s.SourceEpoch,NpgsqlDbType.Uuid,t);}
 static async Task Nullable(NpgsqlBinaryImporter w,long? value,CancellationToken t){if(value is{} n)await w.WriteAsync(n,NpgsqlDbType.Bigint,t);else await w.WriteNullAsync(t);}
}
