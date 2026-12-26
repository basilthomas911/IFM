using System.Globalization;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotMatrixVerifier;
public static class MatrixBoundaryVerifier
{
 public static void RequireSourcePins(JsonObject receipt,WorkerPinnedFile[] selected)
 {
  if(receipt["Schema"]?.GetValue<string>()!="IFM.SP10.ImmutableAFBearWindowSupplementReceipt.v1"||receipt["Files"] is not JsonArray files||receipt["Root"]?.GetValue<string>() is not{} root)throw new InvalidDataException("MATRIX.BOUNDARY.SOURCE_RECEIPT");
  foreach(var pin in selected){var relative=Path.GetRelativePath(root,WorkerV2Files.Within(root,pin.Path)).Replace('\\','/');var rows=files.OfType<JsonObject>().Where(f=>f["Path"]?.GetValue<string>().Replace('\\','/')==relative).ToArray();if(rows.Length!=1||rows[0]["Bytes"]?.GetValue<long>()!=pin.Bytes||rows[0]["Sha256"]?.GetValue<string>()!=pin.Sha256)throw new InvalidDataException("MATRIX.BOUNDARY.SOURCE_PIN");}
 }
 public static void Verify(MatrixVerificationInput input,MatrixBoundaryInput boundary,Action<bool,string> require)
 {
  var oracle=boundary.Oracle;var coverage=boundary.Coverage;require(oracle["schema"]?.GetValue<string>()=="IFM.SP10.AFBearBoundaryOracleSupplement.v1"&&coverage["schema"]?.GetValue<string>()=="IFM.SP10.MatrixDeliveryCoverage.v1","BOUNDARY.ORACLE_SCHEMA");
  var cases=oracle["cases"]!.AsArray().OfType<JsonObject>().Where(c=>input.Case.CaseId.EndsWith("."+c["case"]!.GetValue<string>()+".v1",StringComparison.Ordinal)).ToArray();if(cases.Length!=1){require(false,"BOUNDARY.EXACT_CASE");return;}var expected=cases[0];
  var rows=input.Actual.Evaluations.Where(e=>e.Snapshot?.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBearExtension).ToArray();require(rows.Length==input.Expected.Groups.Length,"BOUNDARY.ACTUAL_TARGET_ROSTER");
  var window=expected["originalWindowId"]!.GetValue<string>();var extensionNs=expected["originalFirstExtensionEventNs"]!.GetValue<string>();
  foreach(var row in rows){var body=row.Snapshot!.AfternoonBearExtension.Value;VerifyOriginal(row.Snapshot!,window,extensionNs,require);}
  string? Group(string key){var alias=expected[key]?.GetValue<string>();if(alias is null)return null;var found=coverage["groups"]!.AsArray().OfType<JsonObject>().Where(g=>g["alias"]?.GetValue<string>()==alias).ToArray();if(found.Length!=1){require(false,"BOUNDARY.EXACT_GROUP_ALIAS");return null;}return found[0]["groupId"]!.GetValue<string>();}
  var selected=Group("selectedGroupAlias");if(selected is not null){var target=rows.SingleOrDefault(r=>r.Snapshot!.Identity.GroupId==selected);if(target is null){require(false,"BOUNDARY.SELECTED_GROUP");}else{var composed=target.Operators.SingleOrDefault(r=>r.Operator==EsDailyOperator.OrderComposition);try{var candidate=EsDailyComposedCandidateCodec.Read(composed!);var lower=expected["candidateValidityMustBeAfterCaptureNs"]?.GetValue<string>();var upper=expected["candidateValidityUpperBoundNs"]!.GetValue<string>();VerifyValidity(candidate.ValidUntilNs,lower,upper,require);}catch(Exception error)when(error is InvalidOperationException or InvalidDataException or ArgumentException or NullReferenceException){require(false,"BOUNDARY.ACTUAL_COMPOSITION_UNAVAILABLE");}}}
  var later=Group("laterGroupAlias");if(later is not null){var row=rows.SingleOrDefault(r=>r.Snapshot!.Identity.GroupId==later);require(row?.Snapshot?.AfternoonBearExtension.Value?.OriginalEventWindow.Value?.WindowId.Value==expected["laterOriginalWindowIdMustRemain"]!.GetValue<string>()&&row.Operators.Count(r=>r.Operator==EsDailyOperator.TradeSelection&&r.BusinessDecision==EsDailyBusinessDecision.Selected)==(expected["laterSelectedCount"]?.GetValue<int>()??0),"BOUNDARY.LATER_NO_REOPEN");}
  if(expected["selectedCount"] is{} count)require(rows.Sum(r=>r.Operators.Count(o=>o.Operator==EsDailyOperator.TradeSelection&&o.BusinessDecision==EsDailyBusinessDecision.Selected))==count.GetValue<int>(),"BOUNDARY.NO_SELECTION");require(input.PreparedEnvelopes.Length==expected["collectorRequests"]!.GetValue<int>(),"BOUNDARY.COLLECTOR_COUNT");
 }
 public static void VerifyOriginal(EsDailyStrategySnapshot snapshot,string windowId,string originalExtensionNs,Action<bool,string> require)
 {
  var body=snapshot.AfternoonBearExtension.Value;require(body?.OriginalEventWindow.Value?.WindowId.Value==windowId&&body.Wave.Value?.FirstExtension.Value?.EventNs.Value?.ExactText==originalExtensionNs,"BOUNDARY.ORIGINAL_EVENT_WINDOW_RETAINED");
 }
 public static void VerifyValidity(long actual,string? lower,string upper,Action<bool,string> require)=>require((lower is null||actual>long.Parse(lower,CultureInfo.InvariantCulture))&&actual<=long.Parse(upper,CultureInfo.InvariantCulture),"BOUNDARY.CANDIDATE_VALIDITY");
}
