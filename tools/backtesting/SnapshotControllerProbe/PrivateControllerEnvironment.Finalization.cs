using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe;
internal sealed partial class PrivateControllerEnvironment
{
 readonly Dictionary<(Guid,long),CaseResourceRetirementEvidence> preservation=[];
 public async Task<bool> DecisionRecordingCompleteAsync(Guid run,long generation,CancellationToken token)
 {
  Store.RequireCurrent(Lease);var actual=await PrivateSnapshotObservation.InspectAsync(Connection(receipts[(run,generation)]),authored,limits,ObservationBounds,token);
  return actual.State=="Complete"&&actual.AuditSourceComplete&&actual.ReadModelsComplete&&actual.NoFinancialMutation&&!actual.HasFinancialEffects&&!actual.HasUnclassifiedRows&&before[(run,generation)].FinancialStateSha256==actual.FinancialStateSha256;
 }
 public async Task<SnapshotFinalizationProof> VerifyFinalizationAsync(SnapshotWorkerLaunchPlan launch,CancellationToken token)
 {
  var invocation=WorkerV2Files.ReadJson<SnapshotWorkerInvocation>(launch.Invocation.Path,1048576);var key=(invocation.Subject.RunId,invocation.Subject.Generation);var plan=plans[key];var receipt=receipts[key];
  new ControllerEffectFence(Store,Lease).Require(plan.Attempt,"DrainAndJoin");
  var exitPath=Path.Combine(invocation.ProtocolDirectory,"snapshot-worker-exit.json");var exit=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(exitPath,binding.Resources.ResponseBytes);
  if(exit.RunId!=plan.Attempt.RunId||exit.Generation!=plan.Attempt.Generation||exit.WorkerToken!=invocation.WorkerToken||exit.ProfileSha256!=invocation.ProfileManifest.Sha256||exit.PackageSha256!=invocation.Package.Sha256||exit.FinancialPermission)throw new InvalidDataException("SNAPSHOT.CONTROLLER.EXIT_IDENTITY");
  var actual=await PrivateSnapshotObservation.InspectAsync(Connection(receipt),authored,limits,ObservationBounds,token);var initial=before[key];
  var noFinancialMutation=initial.NoFinancialMutation&&actual.NoFinancialMutation&&!actual.HasFinancialEffects&&!actual.HasUnclassifiedRows&&initial.FinancialStateSha256==actual.FinancialStateSha256;
  var physicalPath=Path.Combine(invocation.ProtocolDirectory,"snapshot-physical-observations.json");var physical=WorkerV2Files.ReadJson<JsonObject>(physicalPath,binding.Resources.ResponseBytes);
  ControllerEvidenceGuards.RequirePhysicalIdentity(physical,invocation.ProfileManifest.Sha256,invocation.Package.Sha256);
  var audit=physical["Audit"]?.AsObject();var auditJoined=exit.SnapshotWorkflowJoined&&audit is not null&&audit["UnjoinedAppends"]?.GetValue<long>()==0&&audit["AppendUnconfirmed"]?.GetValue<long>()==0;
  var material=await PreserveAsync(plan,actual,initial,exit,exitPath,physicalPath,SnapshotProcessExitEvidence.PathFor(invocation),token);
  preservation.Add(key,material);evidence.Add(new{Kind="ActualWorkerFinalization",plan.Attempt.RunId,plan.Attempt.Generation,actual.State,actual.EvidenceSha256,NoFinancialMutation=noFinancialMutation,AuditWritersJoined=auditJoined,Manifest=material});
  return new(noFinancialMutation,true,auditJoined,material.ManifestSha256);
 }
}
