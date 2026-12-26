using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier;
public static partial class MatrixVerifier
{
 public static void VerifyDeliveries(EsDailySnapshotCase c,MatrixExpected expected,JsonObject physical,JsonObject deliveries,Action<bool,string> require)
 {
  var ids=c.Scenario.Select(i=>(i.Input as EsDailyCanonicalValue.String)?.Value).ToArray();require(c.Scenario.All(i=>i.Kind=="EvaluateSnapshotGroup"&&i.ReleaseAfterBarrier is null)&&ids.All(i=>i is not null),"DELIVERY.SUPPLIED_ITEMS_ONLY");
  var unique=ids.Distinct().Count();var duplicates=ids.Length-unique;require(unique==expected.Groups.Length,"DELIVERY.UNIQUE_EXPECTED_GROUPS");
  require(deliveries["Version"]?.GetValue<int>()==1&&deliveries["EvaluatedGroups"]?.GetValue<long>()==unique&&deliveries["DuplicateGroupsSuppressed"]?.GetValue<long>()==duplicates&&deliveries["DuplicateCreatesNoNewWorkflow"]?.GetValue<bool>()==true,"DELIVERY.ACTUAL_EVALUATED_VS_SUPPRESSED");
  require(physical["WorkflowGroupsCompleted"]?.GetValue<long>()==unique&&physical["DuplicateGroupsSuppressed"]?.GetValue<long>()==duplicates,"DELIVERY.PHYSICAL_COUNTS");
 }
}
