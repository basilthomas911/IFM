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
 async Task<CaseResourceRetirementEvidence> PreserveAsync(CaseResourcePlan plan,PrivateSnapshotObservationResult actual,PrivateSnapshotObservationResult initial,SnapshotWorkerControlReply exit,string exitPath,string physicalPath,string osExitPath,CancellationToken token)
 {
  var directory=Path.Combine(runtime,"preserved",plan.Attempt.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);var originals=new List<CaseResourceOriginalPin>();var originalBudget=new ControllerOriginalBudget(evidencePolicy.MaximumOriginalAggregateBytes);
  Task Save(string role,string name,object value){token.ThrowIfCancellationRequested();var path=Path.Combine(directory,name);var bytes=ControllerEvidenceGuards.SerializeOriginal(role,value,evidencePolicy.MaximumOriginalBytes);originalBudget.Reserve(bytes.Length);WorkerV2Files.WriteImmutableBytes(path,bytes);originals.Add(new(role,path,bytes.Length,WorkerV2Files.Hash(bytes)));return Task.CompletedTask;}
  Task CopyOriginal(string name,string original){token.ThrowIfCancellationRequested();ControllerEvidenceGuards.RequireOriginalRole("WorkerFinalization");WorkerBridgeFiles.RequireNoLinks(original);var bytes=WorkerV2Files.Read(original,binding.Resources.ResponseBytes);originalBudget.Reserve(bytes.Length);var path=Path.Combine(directory,name);WorkerV2Files.WriteImmutableBytes(path,bytes);originals.Add(new("WorkerFinalization",path,bytes.Length,WorkerV2Files.Hash(bytes)));return Task.CompletedTask;}
  await Save("StrategyAuditSource","actual-source.json",new{Actual=actual.SourceEvents,actual.Tables,actual.SchemaSha256,actual.SequencesSha256,actual.EvidenceSha256,actual.Diagnostics});
  await Save("StrategyReadModels","actual-readmodels.json",new{Actual=actual.Evaluations,actual.State,actual.ReadModelsComplete,actual.AuditSourceComplete});
  await Save("EffectAudit","actual-effect-proof.json",new CaseNonFinancialEffectProof(1,plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.SubmittedRequestSha256,plan.TargetRegistrySha256,binding.ManifestSha256,false,false,0,actual.HasFinancialEffects?1:0,initial.FinancialStateSha256,actual.FinancialStateSha256));
  await CopyOriginal("actual-worker-exit.json",exitPath);
  await CopyOriginal("actual-worker-physical.json",physicalPath);
  await CopyOriginal("actual-controller-process-exit.json",osExitPath);
  var protocol=Path.GetDirectoryName(exitPath)!;
  foreach(var name in new[]{"snapshot-scenario-result.json","snapshot-scenario-deliveries.json","snapshot-failure.json"}){
   var original=Path.Combine(protocol,name);if(File.Exists(original))await CopyOriginal("actual-"+name,original);
  }
  foreach(var research in ControllerResearchAuditEvidence.Read(protocol,authored,
   new(plan.Attempt.RunId,plan.Attempt.Generation,binding.ManifestSha256,artifacts.Package.Sha256),
   binding.Manifest.Selection.MaximumGroups,Math.Min(binding.Resources.ResponseBytes,evidencePolicy.MaximumOriginalBytes),
   evidencePolicy.MaximumOriginalAggregateBytes,token)){
   ControllerEvidenceGuards.RequireOriginalRole("WorkerFinalization");originalBudget.Reserve(research.Bytes.Length);
   var researchPath=Path.Combine(directory,"actual-"+research.Name);WorkerV2Files.WriteImmutableBytes(researchPath,research.Bytes);
   originals.Add(new("WorkerFinalization",researchPath,research.Bytes.Length,research.Sha256));
  }
  long preparedBytes=0;var preparedCount=0;
  foreach(var original in Directory.EnumerateFiles(protocol,"prepared-*",SearchOption.TopDirectoryOnly)){
   token.ThrowIfCancellationRequested();if(++preparedCount>binding.Manifest.Collector.MaximumItems)throw new InvalidDataException("SNAPSHOT.CONTROLLER.PREPARED_ORIGINAL_COUNT");
   var bytes=ControllerEvidenceGuards.ReadPreparedOriginal(original,binding.Manifest.Collector.MaximumBytes-preparedBytes);preparedBytes+=bytes.Length;originalBudget.Reserve(bytes.Length);
   var preparedPath=Path.Combine(directory,Path.GetFileName(original));WorkerV2Files.WriteImmutableBytes(preparedPath,bytes);originals.Add(new("WorkerFinalization",preparedPath,bytes.Length,WorkerV2Files.Hash(bytes)));
  }
  await Save("StrategyAuditSource","actual-database-observation.json",actual);
  await Save("StrategyAuditSource","actual-database-baseline.json",initial);
  var manifest=new CaseResourcePreservationManifest(2,plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.SubmittedRequestSha256,plan.TargetRegistrySha256,true,exit.SnapshotWorkflowJoined,false,[],originals.ToArray());
  var path=Path.Combine(directory,"preservation-manifest.json");await WorkerBridgeFiles.WriteImmutableAsync(path,manifest,token);return new(path,Pin(path).Sha256);
 }
 public async Task ResetAsync(ControlAttemptAddress address,CancellationToken token)
 {
  var plan=Plan(address);using var scope=Enter(plan,"ResetFresh");var material=preservation[(address.RunId,address.Generation)];
  await backend.AuthenticateRetirementObservationScopeAsync(plan,material,()=>new ControllerEffectFence(Store,Lease).Require(address,"ResetFresh"),token);
  using var cleanupMonitor=BeginCleanupMonitoring(plan);
  var retired=await backend.RetireAsync(plan,material,token);evidence.Add(new{Kind="ActualOwnedResourceRetired",Observation=retired});
 }
}
