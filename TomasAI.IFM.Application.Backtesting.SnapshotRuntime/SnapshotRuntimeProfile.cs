using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SnapshotRuntimeProfileManifest(int Version,string ProfileId,EsDailyProfile Profile,WorkerPinnedFile Resources,string EffectPolicySha256,SnapshotResourceRecipe Recipe,SnapshotCollectorLimits Collector,SnapshotSelectionLimits Selection,ImmutableDictionary<string,string> EnforcingOwners,SnapshotSdkSelection? Sdk=null,SnapshotAuditLimits? Audit=null,SnapshotTransportLimits? TransportLimits=null,SnapshotProjectionLimits? Projection=null);
public sealed record SnapshotTransportLimits(int MaximumDepth,int MaximumSnapshotBytes,int MaximumCollectionCount,long MaximumCaseBytes);
public sealed record SnapshotAuditLimits(int MaximumItems,long MaximumBytes,int MaximumEvaluations,long MaximumTrackingBytes,int MaximumDiagnostics,int AppendTimeoutMilliseconds,int AppendJoinTimeoutMilliseconds,int ShutdownTimeoutMilliseconds);
public sealed record SnapshotSelectionLimits(int DeadlineMilliseconds,int MaximumGroups,int MaximumClaims);
public sealed record SnapshotCollectorLimits(string PolicyId,int MaximumItems,long MaximumBytes);
public sealed record SnapshotResourceRecipe(string RecipeId,bool RequiresPostgres,bool RequiresNats,bool RequiresNativeMarketData,string BrokerRoute,ImmutableArray<string> FreshOwners);
/// <summary>Validated immutable controller result. No credentials or executable delegate is retained.</summary>
public sealed record SnapshotRuntimeProfileBinding(SnapshotRuntimeProfileManifest Manifest,SupervisionProfile Resources,EsDailyHandoffCapability Capability,string ManifestSha256);
public static class SnapshotRuntimeProfiles
{
 public static ImmutableDictionary<string,string> RequiredOwners {get;}=new Dictionary<string,string>{
  ["PhysicalAttempt"]="CaseSupervision.AttemptSupervisor.v1",["Queue"]="CaseSupervision.BoundedWorkQueue.v1",["DatabasePool"]="SnapshotRuntime.SourceOwnedPostgres.v1",["Observers"]="CaseSupervision.ObserverReadGate.v1",["MemoryAndDisk"]="CaseSupervision.ResourceWatchdog.v1",["HandoffCollector"]="SinglePreparation.v1",["CancellationAndFence"]="CaseWorkerEpochFence.v2",["Transport"]="SnapshotRuntime.InProcessOnly.v1",["GroupAdmission"]="SingleActiveGroup.NoWaitQueue.v1",["OneShotGroups"]="ProcessLocal.BoundedNoStrategyReplay.v1"}.ToImmutableDictionary(StringComparer.Ordinal);
 public static ImmutableDictionary<string,string> Owners(EsDailyProfile profile)=>Recipe(profile).RequiresNats?RequiredOwners.SetItem("Transport","SnapshotRuntime.PinnedSdkOwner.v1"):RequiredOwners;
 public static SnapshotResourceRecipe Recipe(EsDailyProfile profile)
 {
  _=SnapshotProfileEffects.Allowed(profile);
  return new(profile+".Resources.v1",true,profile is EsDailyProfile.ApplicationLifecycle or EsDailyProfile.FeedIntegration,profile==EsDailyProfile.FeedIntegration,profile==EsDailyProfile.ApplicationLifecycle?"OwnedEmulatorOnly":"NonExecuting",profile==EsDailyProfile.ApplicationLifecycle?["StrategyConsumption","AuditProjection","FinancialLedger","SingleActor","Emulator"]:["StrategyConsumption","AuditProjection"]);
 }
 public static SnapshotRuntimeProfileBinding Resolve(WorkerPinnedFile manifestPin,EsDailyProfile expectedProfile,EsDailyEffectPolicy policy,EsDailyCanonicalLimits limits)
 {
  WorkerV2Files.Verify(manifestPin);var bytes=WorkerV2Files.Read(manifestPin.Path,1024*1024);WorkerV2Files.RejectDuplicateProperties(bytes);
  var options=EsDailySnapshotJson.CreateOptions();var manifest=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(bytes,options)??throw new InvalidDataException("SNAPSHOT.PROFILE.NULL");
  if(manifest.Version!=1||manifest.Profile!=expectedProfile||manifest.ProfileId!=expectedProfile+".Runtime.v1"||manifest.EnforcingOwners is null||manifest.EnforcingOwners.Count!=Owners(expectedProfile).Count||Owners(expectedProfile).Any(p=>!manifest.EnforcingOwners.TryGetValue(p.Key,out var owner)||owner!=p.Value))throw new InvalidDataException("SNAPSHOT.PROFILE.OWNER_OR_IDENTITY");
  var expected=Recipe(expectedProfile);var recipe=manifest.Recipe;
  if(recipe is null||recipe.RecipeId!=expected.RecipeId||recipe.RequiresPostgres!=expected.RequiresPostgres||recipe.RequiresNats!=expected.RequiresNats||recipe.RequiresNativeMarketData!=expected.RequiresNativeMarketData||recipe.BrokerRoute!=expected.BrokerRoute||!recipe.FreshOwners.SequenceEqual(expected.FreshOwners))throw new InvalidDataException("SNAPSHOT.PROFILE.RESOURCE_RECIPE");
  if(manifest.Collector is not{PolicyId:"SinglePreparation.v1",MaximumItems:>0 and <=4096,MaximumBytes:>0 and <=67108864})throw new InvalidDataException("SNAPSHOT.PROFILE.COLLECTOR_BUDGET");
  WorkerV2Files.Within(Path.GetDirectoryName(Path.GetFullPath(manifestPin.Path))!,manifest.Resources.Path);WorkerV2Files.Verify(manifest.Resources);
  var resources=SupervisionProfile.Read(WorkerV2Files.Read(manifest.Resources.Path,1024*1024),manifest.Resources.Sha256);
  if(resources.ProfileId!=manifest.ProfileId||resources.InFlight<4||resources.QueueItems<4||resources.QueueBytes<manifest.Collector.MaximumBytes||resources.DatabaseConnections<=resources.Chart.Connections)throw new InvalidDataException("SNAPSHOT.PROFILE.CAPACITY_OR_GROUP_FANOUT");
  if(manifest.Selection is not{DeadlineMilliseconds:>0,MaximumGroups:>0 and <=4096,MaximumClaims:>0 and <=16384}||manifest.Selection.DeadlineMilliseconds>resources.IoSeconds*1000)throw new InvalidDataException("SNAPSHOT.PROFILE.SELECTION_LEASE");
  if(recipe.RequiresNats){if(manifest.Sdk is null)throw new InvalidDataException("SNAPSHOT.PROFILE.QUALIFIED_SDK_REQUIRED");SnapshotQualifiedSdk.Verify(manifest.Sdk);}else if(manifest.Sdk is not null)throw new InvalidDataException("SNAPSHOT.PROFILE.UNDECLARED_TRANSPORT");
  if(manifest.TransportLimits is not{MaximumDepth:>0 and <=128,MaximumSnapshotBytes:>0 and <=4194304,MaximumCollectionCount:>0 and <=100000,MaximumCaseBytes:>0 and <=33554432}||manifest.TransportLimits.MaximumDepth!=limits.MaxDepth||manifest.TransportLimits.MaximumSnapshotBytes!=limits.MaxBytes||manifest.TransportLimits.MaximumCollectionCount!=limits.MaxCollectionCount)throw new InvalidDataException("SNAPSHOT.PROFILE.TRANSPORT_LIMITS");
  if(manifest.Audit is not{MaximumItems:>0 and <=10000,MaximumBytes:>0,MaximumEvaluations:>0,MaximumTrackingBytes:>0,MaximumDiagnostics:>0 and <=10000,AppendTimeoutMilliseconds:>0,AppendJoinTimeoutMilliseconds:>0,ShutdownTimeoutMilliseconds:>0}||manifest.Audit.MaximumBytes>resources.ProcessMemoryBytes/2||manifest.Audit.MaximumTrackingBytes>manifest.Audit.MaximumBytes||manifest.Audit.MaximumEvaluations>manifest.Selection.MaximumGroups*4||manifest.Audit.AppendTimeoutMilliseconds>resources.IoSeconds*1000||manifest.Audit.AppendJoinTimeoutMilliseconds>resources.JoinSeconds*1000||manifest.Audit.ShutdownTimeoutMilliseconds<=manifest.Audit.AppendJoinTimeoutMilliseconds||manifest.Audit.ShutdownTimeoutMilliseconds>resources.CleanupSeconds*1000)throw new InvalidDataException("SNAPSHOT.PROFILE.AUDIT_LIMITS");
  if(manifest.Projection is {} projection&&(projection.MaximumItems is <1 or >10000||projection.MaximumBytes<1||projection.MaximumEventBytes!=limits.MaxBytes||projection.ShutdownTimeoutMilliseconds<1||projection.ShutdownTimeoutMilliseconds>resources.CleanupSeconds*1000||projection.ShutdownTimeoutMilliseconds>resources.IoSeconds*1000||manifest.Audit!.MaximumBytes>resources.ProcessMemoryBytes/2-projection.MaximumBytes))throw new InvalidDataException("SNAPSHOT.PROFILE.PROJECTION_LIMITS");
  var capability=SnapshotProfileEffects.Resolve(expectedProfile,policy,manifest.EffectPolicySha256,limits);
  return new(manifest,resources,capability,manifestPin.Sha256);
 }
 public static void RequireRuntimeReadiness(SnapshotRuntimeProfileBinding binding)
 {
  if(binding.Capability.AllowFinancialCommit)throw new NotSupportedException("SNAPSHOT.FINANCIAL_TIMER_AND_FRAME_CLOCK_NOT_QUALIFIED");
  if(binding.Manifest.Projection is null)throw new NotSupportedException("SNAPSHOT.PROJECTION.EXPLICIT_LIMITS_REQUIRED");
 }
 public static SnapshotScenarioClock BindClock(SnapshotRuntimeProfileBinding binding,EsDailyClockMapping mapping)
 {
  var clock=new SnapshotScenarioClock(mapping);
  if(binding.Capability.AllowFinancialCommit){clock.RequireFinancialIdentity();RequireRuntimeReadiness(binding);}
  return clock;
 }
 public static AttemptSupervisor CreateOwner(SnapshotRuntimeProfileBinding binding,AttemptBudgetIdentity original,Action<SupervisionFailure> close,TimeProvider? physicalTime=null)
  =>new(binding.Resources,original,close,physicalTime);
}
