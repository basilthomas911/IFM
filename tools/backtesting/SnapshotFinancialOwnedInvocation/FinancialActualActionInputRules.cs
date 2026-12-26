using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialValidatedActionInputs(FinancialActualActionInputs Inputs,FinancialActualActionOriginReceipt Origin,ImmutableArray<EsDailyStrategySnapshot> Snapshots);
public static class FinancialActualActionInputRules
{
 public static FinancialValidatedActionInputs Require(FinancialOwnedInvocationEnvelope e,WorkerPinnedFile preparedPin,Guid actualNativeEpoch,WorkerPinnedFile actualPin,SnapshotRuntimeProfileBinding binding)
 {
  var d=FinancialMaterializedCaseRules.Read<FinancialActualActionInputs>(actualPin,e.Worker.MutableDirectory,1048576);
  var financial=d.Version==2&&d.Contract=="FinancialActualActionInputs.v2"&&d.ActualFinancialExport is not null;
  if((!financial&&(d.Version!=1||d.Contract!="FinancialActualActionInputs.v1"||d.ActualFinancialExport is not null))||d.Subject!=e.Subject||d.PreparedTemplateInputs!=preparedPin||d.ActionId==Guid.Empty)throw new InvalidDataException("FINANCIAL.ACTION.EXACT_PREPARED_TEMPLATE_AND_SUBJECT_REQUIRED");
  var p=FinancialMaterializedCaseRules.Read<FinancialPreparedTemplateDescriptor>(preparedPin,e.Worker.MutableDirectory,1048576);if(p.Subject!=e.Subject||p.OriginalTemplateCase!=e.Worker.Case||p.AuthoredActionTape!=e.ClockAndCausalTape||p.OriginBinding!="DeferredUntilActualAcknowledgement")throw new InvalidDataException("FINANCIAL.ACTION.ORIGINAL_PREPARED_BINDING_CHANGED");
  var authored=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(e.ClockAndCausalTape,e.Worker.MutableDirectory,4194304);var action=authored.Actions.SingleOrDefault(x=>x.ActionId==d.ActionId)??throw new InvalidDataException("FINANCIAL.ACTION.AUTHORED_ACTION_MISSING");
  if(action.OriginalRawOrdinal<=p.ActualPreparedRawOrdinal||action.SourceAvailableNs<p.ActualPreparedOriginalNs)throw new InvalidDataException("FINANCIAL.ACTION.POST_PREPARATION_ACK_REQUIRED");
  var origin=FinancialMaterializedCaseRules.Read<FinancialActualActionOriginReceipt>(d.ActualOriginReceipt,e.Worker.MutableDirectory,1048576);FinancialActualOriginRules.RequireReceipt(e.Subject,actualNativeEpoch,action,origin);
  var templates=FinancialMaterializedCaseRules.Read<FinancialPreparedSnapshotTemplateInputs>(p.SnapshotTemplateInputs,e.Worker.MutableDirectory,33554432);var actions=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(p.TemplateActions,e.Worker.MutableDirectory,4194304);var scheduled=actions.Actions.Single(x=>x.ActionId==d.ActionId);var before=templates.Snapshots.Where(x=>x.Identity.GroupId==scheduled.GroupId).ToImmutableArray();
  var actual=FinancialMaterializedCaseRules.Read<FinancialMaterializedSnapshotInputs>(d.FinalSnapshotInputs,e.Worker.MutableDirectory,33554432);
  if(actual.Version!=1||actual.Contract!="FinancialMaterializedSnapshotInputs.v1"||actual.Subject!=e.Subject||actual.OriginalTemplateCase!=e.Worker.Case||actual.AuthoredActionTape!=e.ClockAndCausalTape||before.Length!=4||actual.Snapshots.Length!=4)throw new InvalidDataException("FINANCIAL.ACTION.EXACT_ONE_FOUR_TARGET_GROUP_REQUIRED");
  var expectedMap=p.EvaluationMap.Where(x=>before.Any(s=>s.Identity.EvaluationId==x.MaterializedEvaluationId)).ToImmutableArray();if(d.EvaluationMap.IsDefault||!d.EvaluationMap.SequenceEqual(expectedMap))throw new InvalidDataException("FINANCIAL.ACTION.PREPARED_EVALUATION_MAP_CHANGED");
  var transport=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.ACTION.CANONICAL_LIMITS_REQUIRED");var limits=new EsDailyCanonicalLimits(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount);
  var diff=FinancialMaterializedCaseRules.Read<FinancialActualOriginDiff>(d.WhitelistDiff,e.Worker.MutableDirectory,1048576);if(diff.Version!=1||diff.Contract!="FinancialActualOriginDiff.v1"||diff.Subject!=e.Subject||diff.PreparedTemplateInputs!=preparedPin||diff.ActionId!=d.ActionId||diff.FinalSnapshotInputs!=d.FinalSnapshotInputs||diff.ActualOriginReceipt!=d.ActualOriginReceipt||diff.Evaluations.IsDefault||diff.Evaluations.Length!=4)throw new InvalidDataException("FINANCIAL.ACTION.EXACT_ACTUAL_ORIGIN_DIFF_REQUIRED");
  var authority=financial?FinancialMaterializedCaseRules.Read<FinancialActualFinancialExport>(d.ActualFinancialExport!,e.Worker.MutableDirectory,4194304):null;
  for(var i=0;i<expectedMap.Length;i++){
   var map=expectedMap[i];var b=before.Single(x=>x.Identity.EvaluationId==map.MaterializedEvaluationId);var a=actual.Snapshots.Single(x=>x.Identity.EvaluationId==map.MaterializedEvaluationId);if(authority is null)FinancialActualOriginRules.RequireOnlyActualOriginChanges(b,a,origin,limits);else FinancialActualFinancialExportRules.Require(b,a,origin,authority,limits);var changes=FinancialActualOriginRules.ChangedPaths(b,a);var report=diff.Evaluations[i];
   if(report.TemplateEvaluationId!=map.TemplateEvaluationId||report.MaterializedEvaluationId!=map.MaterializedEvaluationId||report.ChangedPaths.IsDefault||report.ChangedPaths.Distinct(StringComparer.Ordinal).Count()!=report.ChangedPaths.Length||!report.ChangedPaths.Order(StringComparer.Ordinal).SequenceEqual(changes.Order(StringComparer.Ordinal)))throw new InvalidDataException("FINANCIAL.ACTION.UNREPORTED_OR_DUPLICATE_ORIGIN_DIFF");
  }
  return new(d,origin,actual.Snapshots);
 }
}
