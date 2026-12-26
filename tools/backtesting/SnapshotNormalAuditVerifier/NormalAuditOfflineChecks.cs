using System.Text.Json;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNormalAuditVerifier;
public static class NormalAuditOfflineChecks
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static string Canonical<T>(T value)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,Json)),new(128,8388608,100000));
 static void Require(bool ok,string code){if(!ok)throw new InvalidDataException(code);}
 public static void Correspondence(PrivateSnapshotObservationResult original,PrivateSnapshotObservationResult actual)
 {
  PrivateSnapshotObservation.RequireComplete(actual);
  Require(actual.ReadOnly&&actual.Isolation=="RepeatableRead","NORMAL.VERIFY.READ_ONLY_SQL_OBSERVATION");
  Require(actual.CaseId==original.CaseId&&actual.ExpectedEvaluations==4&&actual.Evaluations.Length==4,"NORMAL.VERIFY.EVALUATION_ROSTER");
  Require(actual.SourceEvents.Length==28&&original.SourceEvents.Length==28&&actual.SourceEvents.Select(s=>s.EventId).Distinct().Count()==28,"NORMAL.VERIFY.SOURCE_ROSTER");
  foreach(var expected in original.SourceEvents){var found=actual.SourceEvents.SingleOrDefault(s=>s.EventId==expected.EventId);Require(found is not null&&found.Type==expected.Type&&found.Stream==expected.Stream&&found.Revision==expected.Revision&&found.PayloadSchema==expected.PayloadSchema&&found.PayloadSha256==expected.PayloadSha256&&found.EncodedEventSha256==expected.EncodedEventSha256&&Canonical(JsonDocument.Parse(found.PayloadJson).RootElement)==Canonical(JsonDocument.Parse(expected.PayloadJson).RootElement),"NORMAL.VERIFY.ORIGINAL_SOURCE_CORRESPONDENCE");}
  Require(actual.SourceEvents.All(s=>s.EventVersion>0)&&actual.SourceEvents.Select(s=>s.EventVersion).Distinct().Count()==28,"NORMAL.VERIFY.ACTUAL_PHYSICAL_EVENT_VERSIONS");
  foreach(var expected in original.Evaluations){var found=actual.Evaluations.SingleOrDefault(s=>s.EvaluationId==expected.EvaluationId);Require(found is not null&&found.SnapshotHash==expected.SnapshotHash&&found.ExpectedSnapshotHash==expected.ExpectedSnapshotHash&&found.SnapshotProjected&&found.OperatorsProjected==5&&found.FinalizationProjected&&found.ActualRecordingState=="Complete"&&found.Operators.Length==5,"NORMAL.VERIFY.PROJECTED_EVALUATION");Require(Canonical(found!.Snapshot)==Canonical(expected.Snapshot)&&Canonical(found.Finalization)==Canonical(expected.Finalization)&&Canonical(found.Operators)==Canonical(expected.Operators),"NORMAL.VERIFY.PROJECTED_CANONICAL_CONTENT");}
  var counts=new Dictionary<string,int>{{"public.event_log",28},{"public.event_name_id",3},{"public.event_stream_id",1},{"trade.es_daily_strategy_signal_state",4},{"trade.es_daily_strategy_operator_decision",20},{"trade.es_daily_strategy_selection_group",1},{"trade.es_daily_strategy_projection_event",28},{"trade.es_daily_strategy_projection_source",1}};
  Require(actual.Tables.Select(t=>t.Schema+"."+t.Table).Distinct().Count()==actual.Tables.Length,"NORMAL.VERIFY.TABLE_ROSTER_DUPLICATE");
  foreach(var pair in counts)Require(actual.Tables.SingleOrDefault(t=>t.Schema+"."+t.Table==pair.Key)?.Rows==pair.Value,"NORMAL.VERIFY.ACTUAL_SQL_TABLE_COUNT");
  Require(actual.Tables.All(t=>t.RowSha256.Length==t.Rows)&&actual.TotalRows==actual.Tables.Sum(t=>(long)t.Rows),"NORMAL.VERIFY.SQL_ROW_RECEIPTS");
 }
}
