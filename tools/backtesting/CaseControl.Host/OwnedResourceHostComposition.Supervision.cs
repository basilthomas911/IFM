using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed record AuthoredCaseSupervisionPlan(string Schema,int Version,string ResourceProfileSha256,DiskEstimate DiskEstimate)
{
 public static AuthoredCaseSupervisionPlan Read(byte[] bytes,string profileSha,long minimumStagingBytes)
 {
  _=StrictControlJson.Parse(bytes);var plan=JsonSerializer.Deserialize<AuthoredCaseSupervisionPlan>(bytes,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new SupervisionException("SUPERVISION.AUTHORED_PLAN_REQUIRED");
  if(plan.Schema!="CaseSupervisionPlan.v1"||plan.Version!=1||plan.ResourceProfileSha256!=profileSha||plan.DiskEstimate is null||plan.DiskEstimate.StagingBytes<minimumStagingBytes||new[]{plan.DiskEstimate.StagingBytes,plan.DiskEstimate.MutableBytes,plan.DiskEstimate.OriginalBytes,plan.DiskEstimate.TemporaryBytes,plan.DiskEstimate.IndexAndCompressionScratchBytes}.Any(x=>x<0))throw new SupervisionException("SUPERVISION.AUTHORED_DISK_ESTIMATE");_=plan.DiskEstimate.Total;return plan;
 }
}
public sealed partial class OwnedResourceHostComposition
{
 ControlBudget RequiredBudget(ControlAttemptAddress a)=>(a.EffectOperationId is{} reset?supervision.FindAdministrativeReset(reset):supervision.Find(a.RunId,a.Generation))??throw new SupervisionException("SUPERVISION.RUN_NOT_BOUND");
 async Task<OwnedWorkerSupervisionPins> PrepareSupervisionAsync(ControlAttempt attempt,RuntimeBindingRequest binding,OwnedNormalCaseSnapshot snapshot,CompiledReplayEnvelope envelope,CancellationToken token)
 {
  var address=new ControlAttemptAddress(attempt.RunId,attempt.Generation,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,owner.Epoch);var budget=RequiredBudget(address);budget.Owner.RequireAdmission();var source=snapshot.Package.ReadCase();
  if(source["resourceProfile"]?["sha256"]?.GetValue<string>()!=budget.Owner.Profile.Sha256)throw new SupervisionException("SUPERVISION.CASE_RESOURCE_PROFILE_CHANGED");
  var profiles=source["harnessProfiles"] as JsonObject??throw new SupervisionException("SUPERVISION.CASE_HARNESS_PROFILES_REQUIRED");
  var ordering=snapshot.Package.Resolve(profiles["ordering"]?.AsObject()??throw new SupervisionException("ORDER.CASE_PROFILE_REQUIRED"));
  var plan=snapshot.Package.Resolve(profiles["supervisionPlan"]?.AsObject()??throw new SupervisionException("SUPERVISION.CASE_PLAN_REQUIRED"));
  if(ordering.SchemaId!="Json.ReplayOrderingProfile.v1"||plan.SchemaId!="Json.CaseSupervisionPlan.v1")throw new SupervisionException("SUPERVISION.PROFILE_CODEC");
  var sources=source["sources"]!.AsArray()[0]!.AsObject();var sourceSha=snapshot.Package.Resolve(sources).Sha256;
  const string timerSha="90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c";
  if(!snapshot.Package.Artifacts.Any(a=>a.SchemaId=="Json.NormalCapabilityProfile.v1"&&a.Sha256==timerSha))throw new SupervisionException("ORDER.TIMER_PROFILE_NOT_ACCEPTED");
  var orderingBytes=ordering.ReadBytes();_=ReplayOrderingProfile.Read(orderingBytes,sourceSha,timerSha);var planBytes=plan.ReadBytes();
  return await budget.Owner.RunIoAsync(ct=>Task.Run(()=>
  {
   ct.ThrowIfCancellationRequested();var minimum=envelope.ReadRuntimeInputPins().Aggregate(0L,(sum,p)=>checked(sum+p.Bytes));var authored=AuthoredCaseSupervisionPlan.Read(planBytes,budget.Owner.Profile.Sha256,minimum);
   new ResourceWatchdog(budget.Owner).Preflight(authored.DiskEstimate,envelope.Targets.MutableDirectory);diskEstimates[(attempt.RunId,attempt.Generation)]=authored.DiskEstimate;ct.ThrowIfCancellationRequested();
   var physical=supervision.WriteWorkerPins(attempt.RunId,attempt.Generation);var orderingPin=supervision.WriteCaseArtifact(attempt.RunId,attempt.Generation,"ordering-profile.json",orderingBytes,ordering.Sha256);var planPin=supervision.WriteCaseArtifact(attempt.RunId,attempt.Generation,"supervision-plan.json",planBytes,plan.Sha256);
   var result=new OwnedWorkerSupervisionPins(physical.Profile,physical.Identity,new(orderingPin,sourceSha,timerSha),planPin);supervisionPins[(attempt.RunId,attempt.Generation)]=result;return result;
  },CancellationToken.None),token);
 }
 readonly Dictionary<(Guid,long,Guid?),IDisposable> resourceMonitors=[];
 readonly Dictionary<(Guid,long),DiskEstimate> diskEstimates=[];
 async Task ObserveResourcesAsync(CaseResourcePlan plan,CaseOwnedResourceBackend resourceBackend,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();var budget=RequiredBudget(plan.Attempt);
  void Fence(){store.RequireCurrent(owner);var current=CurrentAddress();if(current.RunId!=plan.Attempt.RunId||current.Generation!=plan.Attempt.Generation)throw new SupervisionException("SUPERVISION.RESOURCE_OWNER_CHANGED");}
  (IReadOnlyList<OwnedProcessIdentity>,IReadOnlyList<OwnedDiskScope>,long) Scope(){var scope=resourceBackend.GetOwnedObservationScope(plan,Fence);return(ReadCombinedProcessScope(plan,scope.Processes.Select(p=>new OwnedProcessIdentity(p.ProcessId,p.StartedUtcTicks,p.RequiredAlive))),scope.DiskScopes,scope.RemainingMandatoryOriginalBytes);}
  var watchdog=new ResourceWatchdog(budget.Owner);if(plan.Attempt.EffectOperationId is not null)await budget.Owner.RunCleanupAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();var initial=Scope();return watchdog.SampleResources(initial.Item1,initial.Item2,initial.Item3);},CancellationToken.None),token);else await budget.Owner.RunIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();var initial=Scope();return watchdog.SampleResources(initial.Item1,initial.Item2,initial.Item3);},CancellationToken.None),token);
  lock(resourceMonitors){if(resourceMonitors.ContainsKey((plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.EffectOperationId)))return;var monitor=new RetainedResourceMonitor(watchdog.BeginMonitoringResources(Scope),watchdog,budget,Path.Combine(supervisionEvidenceRoot,budget.Identity.StartOperationId.ToString("N")+"-backend-resource-observations.json"),combinedProcessScope.Snapshot);resourceMonitors.Add((plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.EffectOperationId),monitor);budget.RegisterMonitor(monitor);}
 }
 sealed class RetainedResourceMonitor(IDisposable monitor,ResourceWatchdog watch,ControlBudget budget,string path,Func<IReadOnlyList<AuthenticatedOwnedProcessScope.ProcessObservation>> processScope):IDisposable
 {
  int stopped;
  public void Dispose(){if(Interlocked.Exchange(ref stopped,1)!=0)return;monitor.Dispose();_=budget.Owner.RunCleanupAsync(async ct=>{await TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge.WorkerBridgeFiles.WriteImmutableAsync(path,new{Version=1,budget.Identity,Scope="AuthenticatedControllerWorkerNativeAndBackendProcessesAndOwnedDisk_Sampled1Hz",watch.LastSample,watch.SampleFailures,AuthenticatedWorkerAndNativeProcesses=processScope(),SamplingCadencePhysicalSeconds=1,InstantaneousOsCap=false},ct);return true;});}
 }
 void StopResourceMonitors(){lock(resourceMonitors){foreach(var monitor in resourceMonitors.Values)monitor.Dispose();resourceMonitors.Clear();}}

}
