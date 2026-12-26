using System.Text.Json.Nodes;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier;
public static partial class MatrixVerifier
{
 static void VerifyPhysical(MatrixVerificationInput input,Action<bool,string> require)
 {
  var a=input.Actual;var b=input.Baseline;var c=input.Case;var effect=input.Effect;
  require(a.State=="Complete"&&a.ObservedAllTables&&a.AuditSourceComplete&&a.ReadModelsComplete,"ACTUAL.COMPLETE");
  require(a.CaseId==c.CaseId&&b.CaseId==c.CaseId&&a.Database==b.Database&&a.DatabaseOwner==b.DatabaseOwner&&a.OwnershipMarker==b.OwnershipMarker,"OBSERVATION.SCOPE");
  require(b.ObservedAllTables&&b.NoFinancialMutation&&a.NoFinancialMutation&&!b.HasFinancialEffects&&!a.HasFinancialEffects&&!b.HasUnclassifiedRows&&!a.HasUnclassifiedRows&&a.FinancialStateSha256==b.FinancialStateSha256,"FINANCIAL.INDEPENDENT_ABSENCE");
  require(!effect.ExecutableFinancialCredentialsBound&&!effect.FinancialAdapterBound&&effect.FinancialEffectAttempts==0&&effect.FinancialMutationsObserved==0&&effect.FinancialStateBeforeSha256==b.FinancialStateSha256&&effect.FinancialStateAfterSha256==a.FinancialStateSha256&&effect.RunId.ToString("D")==input.WorkerExit["RunId"]?.GetValue<string>()&&effect.Generation==input.WorkerExit["Generation"]?.GetValue<long>()&&effect.ProfileManifestSha256==input.WorkerExit["ProfileSha256"]?.GetValue<string>(),"FINANCIAL.EFFECT_SUBJECT_AND_ABSENCE");
  OpeningVerifier.VerifyProcessExit(input.ProcessExit,input.WorkerExit,require);OpeningVerifier.VerifySourceCoverage(c,a.SourceEvents,require);
  require(input.WorkerExit["SnapshotWorkflowJoined"]?.GetValue<bool>()==true&&input.WorkerExit["FinancialPermission"]?.GetValue<bool>()==false&&input.WorkerExit["InterruptedEvaluation"]?.GetValue<bool>()==false,"WORKER.CANONICAL_JOIN");
  OpeningVerifier.VerifyControllerEvidence(input.Controller,require);
  require(input.Scenario["ExecutionCompleted"]?.GetValue<bool>()==true&&input.Scenario["FinancialPermission"]?.GetValue<bool>()==false,"CONTROLLER.SCENARIO_EXECUTION");
  require(input.Physical["ProfileSha256"]?.GetValue<string>()==input.WorkerExit["ProfileSha256"]?.GetValue<string>()&&input.Physical["PackageSha256"]?.GetValue<string>()==input.WorkerExit["PackageSha256"]?.GetValue<string>(),"PHYSICAL.IDENTITY");
  var audit=input.Physical["Audit"]?.AsObject();require(audit is not null&&audit["Dropped"]?.GetValue<long>()==0&&audit["AppendUnconfirmed"]?.GetValue<long>()==0&&audit["UnjoinedAppends"]?.GetValue<long>()==0,"AUDIT.COMPLETE_DRAIN");
 }
}
