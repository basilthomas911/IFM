using System.Collections.Immutable;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedEvaluationDiff(string TemplateEvaluationId,string MaterializedEvaluationId,ImmutableArray<string> ChangedPaths);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedWhitelistDiff(int Version,string Contract,FinancialOwnedSubject Subject,WorkerPinnedFile OriginalTemplateCase,WorkerPinnedFile SnapshotInputs,ImmutableArray<FinancialMaterializedEvaluationDiff> Evaluations);
public static class FinancialMaterializedDiffRules
{
 public static void Require(FinancialMaterializedWhitelistDiff diff,FinancialMaterializedCaseDescriptor descriptor,ImmutableArray<EsDailyStrategySnapshot> before,ImmutableArray<EsDailyStrategySnapshot> after)
 {
  if(diff.Version!=1||diff.Contract!="FinancialMaterializedWhitelistDiff.v1"||diff.Subject!=descriptor.Subject||diff.OriginalTemplateCase!=descriptor.OriginalTemplateCase||diff.SnapshotInputs!=descriptor.SnapshotInputs||diff.Evaluations.IsDefault||diff.Evaluations.Length!=descriptor.EvaluationMap.Length)throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_DIFF_SCOPE_REQUIRED");
  for(var i=0;i<descriptor.EvaluationMap.Length;i++){
   var m=descriptor.EvaluationMap[i];var d=diff.Evaluations[i];var b=before.Single(s=>s.Identity.EvaluationId==m.TemplateEvaluationId);var a=after.Single(s=>s.Identity.EvaluationId==m.MaterializedEvaluationId);var actual=FinancialMaterializedWhitelistRules.Require(b,a);
   if(d.TemplateEvaluationId!=m.TemplateEvaluationId||d.MaterializedEvaluationId!=m.MaterializedEvaluationId||d.ChangedPaths.IsDefault||d.ChangedPaths.Length!=d.ChangedPaths.Distinct(StringComparer.Ordinal).Count()||!d.ChangedPaths.Order(StringComparer.Ordinal).SequenceEqual(actual.Order(StringComparer.Ordinal)))throw new InvalidDataException("FINANCIAL.MATERIALIZED.UNREPORTED_OR_DUPLICATE_INPUT_DIFF");
  }
 }
}
