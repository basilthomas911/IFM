using System.Collections.Immutable;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialRuntimeAdapter;

/// <summary>Exact technical completion evidence. Audit is best effort and grants no financial authority.
/// The caller must still drain and release the original financial frame independently.</summary>
public static class FinancialSnapshotDispatchCompletion
{
 public static void Require(FinancialSnapshotGroupDispatch dispatch,Guid originalFrame,string originalGroup,
  ImmutableArray<EsDailyStrategySnapshot> originalSnapshots)
 {
  var measurement=dispatch.SharedDispatchMeasurement;
  if(originalFrame==Guid.Empty||dispatch.ActualFrameId!=originalFrame||dispatch.GroupId!=originalGroup||
   originalSnapshots.IsDefault||originalSnapshots.Length!=4||originalSnapshots.Any(s=>s.Identity.GroupId!=originalGroup)||
   !originalSnapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||
   originalSnapshots.Select(s=>s.Identity.EvaluationId).Distinct(StringComparer.Ordinal).Count()!=4||
   measurement is null||dispatch.Targets.IsDefault||dispatch.Targets.Length!=4||
   !dispatch.Targets.SequenceEqual(measurement.Targets)||
   dispatch.Targets.Any(t=>t.Disposition!="SharedConsumerCompleted"||t.FailureCategory is not null)||
   !dispatch.Targets.Select(t=>t.EvaluationId).Order(StringComparer.Ordinal).SequenceEqual(originalSnapshots.Select(s=>s.Identity.EvaluationId).Order(StringComparer.Ordinal)))
   throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_NORMAL_DISPATCH_RECEIPT_REQUIRED");
 }
}
