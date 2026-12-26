using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.CasePreparation;

/// <summary>Backend-held accepted immutable bytes plus genuine in-process semantic qualification; no public receipt rehydration.</summary>
public sealed record OwnedWorkerSupervisionPins(WorkerPinnedFile Profile,WorkerPinnedFile Identity,WorkerOrderingBinding Ordering,WorkerPinnedFile? Plan=null);
public sealed record OwnedNormalCaseSnapshot(AcceptedCasePackage Package,ResolvedCasePackage Resolved,PortableCoverageReceipt Coverage);

/// <summary>Actual W04 owner: fresh SQL/account proof precedes input materialization; no application is launched here.</summary>
public sealed class OwnedNormalWorkerLaunchFactory : IWorkerV2LaunchFactory
{
 readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly string controlNamespace;readonly NormalWorkerBackendConfiguration config;
 readonly IReadOnlyDictionary<string,ControlCaseCatalogEntry> cases;readonly RetainedNormalWorkerLaunchFactory retained;
 readonly Func<ControlAttempt,CancellationToken,Task<OwnedNormalCaseSnapshot>> qualify;
 readonly Func<CaseResourcePlan,CaseOwnedResourceBackend> resources;
 readonly Func<ControlAttempt,CaseResourcePlan,CancellationToken,Task<CaseResourceRetirementEvidence>> preserve;
 readonly Action<ControlAttemptAddress,string,string,string> access;
 readonly Func<ControlAttemptAddress,RuntimeBindingRequest,JsonObject> accessPolicy;
 readonly IControlSupervision? physicalSupervision;
 readonly Func<CaseResourcePlan,CaseOwnedResourceBackend,CancellationToken,Task>? observeResources;
 readonly Func<ControlAttempt,RuntimeBindingRequest,OwnedNormalCaseSnapshot,CompiledReplayEnvelope,CancellationToken,Task<OwnedWorkerSupervisionPins>>? beforeResources;
 public OwnedNormalWorkerLaunchFactory(VersionedControlStore store,ControlStoreOwnerLease owner,string controlNamespace,NormalWorkerBackendConfiguration configuration,
  IReadOnlyList<ControlCaseCatalogEntry> cases,Func<ControlAttempt,CancellationToken,Task<OwnedNormalCaseSnapshot>> qualifyCase,
  Func<CaseResourcePlan,CaseOwnedResourceBackend> resources,Func<ControlAttempt,CaseResourcePlan,CancellationToken,Task<CaseResourceRetirementEvidence>> preserveOriginals,
  Action<ControlAttemptAddress,string,string,string> authorizeAccess,Func<ControlAttemptAddress,RuntimeBindingRequest,JsonObject> accessPolicy,IControlSupervision? physicalSupervision=null,Func<ControlAttempt,RuntimeBindingRequest,OwnedNormalCaseSnapshot,CompiledReplayEnvelope,CancellationToken,Task<OwnedWorkerSupervisionPins>>? beforeResources=null,Func<CaseResourcePlan,CaseOwnedResourceBackend,CancellationToken,Task>? observeResources=null)
 {
  this.store=store;this.owner=owner;this.controlNamespace=Path.GetFullPath(controlNamespace);config=configuration;this.cases=cases.ToDictionary(x=>x.CaseSha256,StringComparer.Ordinal);
  qualify=qualifyCase??throw new ArgumentNullException(nameof(qualifyCase));this.resources=resources??throw new ArgumentNullException(nameof(resources));preserve=preserveOriginals??throw new ArgumentNullException(nameof(preserveOriginals));access=authorizeAccess??throw new ArgumentNullException(nameof(authorizeAccess));this.accessPolicy=accessPolicy??throw new ArgumentNullException(nameof(accessPolicy));
  this.physicalSupervision=physicalSupervision;this.beforeResources=beforeResources;this.observeResources=observeResources;
  retained=new(store,owner,controlNamespace,configuration,cases);
 }
 ControlAttempt Current(ControlAttemptAddress a){store.RequireCurrent(owner);var x=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;if(x is null||x.RunId!=a.RunId||x.Generation!=a.Generation||x.SubmittedRequestSha256!=a.SubmittedRequestSha256||x.ResolvedCaseSha256!=a.ResolvedCaseSha256)throw new InvalidDataException("PREPARATION.ATTEMPT_FENCED");return x;}
 void Fence(ControlAttemptAddress a,string kind)=>new ControllerEffectFence(store,owner).Require(a,kind);
 void Access(ControlAttemptAddress a,string kind,string path,string mode){Fence(a,kind);access(a,"owned-file",path,mode);Fence(a,kind);WorkerBridgeFiles.RequireNoLinks(path);}
 RuntimeBindingRequest Binding(ControlAttempt a,string role)=>new(a.RunId,a.Generation,a.SubmittedRequestSha256,config.InfrastructureInstance,config.RuntimeStateRoot,"127.0.0.1",15432,"nats://127.0.0.1:14222","postgres-runtime","nats-runtime",role);
 static string Role(OwnedNormalCaseSnapshot s)=>s.Resolved.ReadDocument()["startingState"]!["accountRole"]!.GetValue<string>();
 public async Task<WorkerV2LaunchPlan> PrepareAsync(ControlAttemptAddress address,JsonObject submittedInputs,CancellationToken token)
 {
  Fence(address,"Prepare");var attempt=Current(address);
  if(CanonicalJson.Hash(submittedInputs)!=CanonicalJson.Hash(attempt.SubmittedInputs))throw new InvalidDataException("PREPARATION.SUBMITTED_INPUT_CHANGED");
  // This gate intentionally precedes any resource allocation or mutable directory creation.
  _=WorkerRuntimePackageInventory.ReadAndVerify(config.PackageManifest,requireBootstrapReady:true,cancellation:token);Fence(address,"Prepare");
  if(config.ConfigurationFiles is not{} configuration)throw new InvalidDataException("PREPARATION.PINNED_CONFIGURATION_REQUIRED");foreach(var pin in new[]{config.Executable,config.Assembly,configuration.Application,configuration.Development}){await WorkerBridgeFiles.VerifyPinAsync(pin,token);Fence(address,"Prepare");}
  var preparedPath=Path.Combine(config.PreparedPlansDirectory,address.RunId.ToString("N")+"-"+address.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)+".json");
  if(File.Exists(preparedPath))return await retained.PrepareAsync(address,submittedInputs,token);
  var snapshot=await qualify(attempt,token);Fence(address,"Prepare");var caseSha=attempt.SubmittedInputs["caseSha256"]!.GetValue<string>();
  if(!cases.TryGetValue(caseSha,out var selected)||snapshot.Package.RootSha256!=caseSha||snapshot.Resolved.Sha256!=selected.SchemaResolved.Sha256||selected.QualifiedResolved.Sha256!=attempt.ResolvedCaseSha256)throw new InvalidDataException("PREPARATION.QUALIFIED_CASE_CHANGED");
  var trustedBytes=await WorkerBridgeFiles.ReadAsync(selected.CoverageReceipt.Path,token);Fence(address,"Prepare");var trusted=StrictControlJson.Parse(trustedBytes);
  if(WorkerBridgeFiles.Hash(trustedBytes)!=selected.CoverageReceipt.Sha256||CanonicalJson.Hash(trusted)!=CanonicalJson.Hash(snapshot.Coverage.ReadDocument()))throw new InvalidDataException("PREPARATION.COVERAGE_RECEIPT_CHANGED");Fence(address,"Prepare");
  var binding=Binding(attempt,Role(snapshot));var envelope=new ReplayRuntimeBindingCompiler().Compile(snapshot.Package,snapshot.Resolved,snapshot.Coverage,binding);
  var supervisionPins=beforeResources is null?null:await beforeResources(attempt,binding,snapshot,envelope,token);Fence(address,"Prepare");
  var policy=accessPolicy(address,binding);ValidateAccessPolicySubject(policy,address);
  var target=OwnedNormalWire.TargetEnvelope(binding);var resourcePlan=new CaseResourcePlan(2,address,binding,CanonicalJson.Hash(target));
  var backend=resources(resourcePlan);var observed=await ResourceIo(address,ct=>backend.PrepareAsync(resourcePlan,ct),token);Fence(address,"Prepare");var authenticated=await ResourceIo(address,ct=>backend.AuthenticateAsync(resourcePlan,ct),token);Fence(address,"Prepare");if(authenticated.Claim!=observed.Claim||authenticated.PostgresSystemIdentifier!=observed.PostgresSystemIdentifier||authenticated.NatsProcessIdentity.ServerId!=observed.NatsProcessIdentity.ServerId)throw new InvalidDataException("PREPARATION.RESOURCE_AUTHENTICATION_CHANGED");
  if(observeResources is not null){await observeResources(resourcePlan,backend,token);Fence(address,"Prepare");}
  if(observed.Claim.RunId!=address.RunId||observed.Claim.Generation!=address.Generation||observed.Claim.TargetRegistrySha256!=resourcePlan.TargetRegistrySha256||observed.Claim.MutableDirectory!=envelope.Targets.MutableDirectory)throw new InvalidDataException("PREPARATION.RESOURCE_RECEIPT_MISMATCH");
  var mutable=envelope.Targets.MutableDirectory;Access(address,"Prepare",mutable,"Provision");CaseOwnedResourceBackend.EnsurePrivateDirectory(mutable);Fence(address,"Prepare");
  // Materializer refuses a pre-existing input directory. A partial attempt is never resumed or silently cleared.
  Access(address,"Prepare",envelope.Targets.InputDirectory,"Provision");await envelope.MaterializeAsync(new ReplayMaterializationAccess((cap,destination,mode)=>{Fence(address,"Prepare");access(address,cap,destination,mode);Fence(address,"Prepare");}),token);Fence(address,"Prepare");
  var protocol=Path.Combine(mutable,"protocol");Access(address,"Prepare",protocol,"Provision");CaseOwnedResourceBackend.EnsurePrivateDirectory(protocol);Fence(address,"Prepare");
  async Task Write(string path,byte[] bytes){Access(address,"Prepare",path,"Write");await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.WriteThrough);await output.WriteAsync(bytes,token);await output.FlushAsync(token);output.Flush(true);Fence(address,"Prepare");}
  await Write(Path.Combine(mutable,"target.json"),CanonicalJson.Serialize(target));
  Fence(address,"Prepare");access(address,"prepared-resource-metadata",observed.GenerationMetadataFile,"Read");Fence(address,"Prepare");var metadata=await WorkerBridgeFiles.ReadAsync<JsonObject>(observed.GenerationMetadataFile,token);Fence(address,"Prepare");ValidateMetadata(metadata,resourcePlan);if(supervisionPins is not null){metadata["SupervisionProfile"]=JsonSerializer.SerializeToNode(supervisionPins.Profile);metadata["SupervisionIdentity"]=JsonSerializer.SerializeToNode(supervisionPins.Identity);metadata["Ordering"]=JsonSerializer.SerializeToNode(supervisionPins.Ordering);metadata["SupervisionPlan"]=JsonSerializer.SerializeToNode(supervisionPins.Plan);}
  metadata["TransportIdentity"]=new JsonObject{["NatsServerId"]=observed.NatsProcessIdentity.ServerId,["RuntimePrincipal"]=observed.RuntimePrincipal,["NatsAccount"]=observed.NatsAccount};
  var policyPath=Path.Combine(protocol,"access-policy.json");var policyBytes=CanonicalJson.Serialize(policy);await Write(policyPath,policyBytes);metadata["AccessPolicy"]=new JsonObject{["Path"]=policyPath,["Bytes"]=policyBytes.LongLength,["Sha256"]=WorkerBridgeFiles.Hash(policyBytes)};
  var generation=Path.Combine(mutable,envelope.Targets.NamespaceKey+".json");await Write(generation,CanonicalJson.Serialize(metadata));
  await Write(Path.Combine(mutable,".ifm-backtesting-owner.json"),CanonicalJson.Serialize(JsonNode.Parse(metadata["Owner"]!.GetValue<string>())));
  var layout=await retained.ResolveAsync(address,token);Fence(address,"Prepare");
  var effective=snapshot.Resolved.ReadDocument();var time=effective["time"]!;var start=DateOnly.Parse(time["firstExchangeDate"]!.GetValue<string>(),System.Globalization.CultureInfo.InvariantCulture);var end=DateOnly.Parse(time["lastExchangeDate"]!.GetValue<string>(),System.Globalization.CultureInfo.InvariantCulture);
  var capital=envelope.ReadPreset()["CaseData"]!["Funding"]!["InitialCapitalUsd"]!.GetValue<decimal>();
  var normal=OwnedNormalWire.Invocation(attempt,binding,envelope,layout.Invocation.Controller,generation,start,end,capital);
  await Write(Path.Combine(protocol,"normal-input-original.json"),CanonicalJson.Serialize(new JsonObject{["Version"]=2,["NormalInput"]=normal["Input"]!.DeepClone(),["SubmittedRequestSha256"]=address.SubmittedRequestSha256,["Authority"]="CaseControllerEpoch.v2"}));
  await Write(Path.Combine(protocol,"version2-authority.json"),CanonicalJson.Serialize(new JsonObject{["Version"]=2,["RunId"]=address.RunId,["Generation"]=address.Generation,["ControllerId"]=owner.ControllerId,["ControllerEpoch"]=owner.Epoch}));
  await Write(Path.Combine(mutable,"normal-invocation.json"),CanonicalJson.Serialize(normal));
  Access(address,"Prepare",layout.Invocation.CapabilityFile,"Provision");WorkerBridgeFiles.CreatePrivateCapability(layout.Invocation.CapabilityFile);Fence(address,"Prepare");
  async Task<WorkerPinnedFile> Pin(string path){Access(address,"Prepare",path,"Read");var bytes=await File.ReadAllBytesAsync(path,token);Fence(address,"Prepare");return new(path,bytes.LongLength,WorkerBridgeFiles.Hash(bytes));}
  var invocation=layout.Invocation with{SupervisionProfile=supervisionPins?.Profile,SupervisionIdentity=supervisionPins?.Identity,Ordering=supervisionPins?.Ordering,NormalInvocation=await Pin(Path.Combine(mutable,"normal-invocation.json")),SourceManifest=await Pin(Path.Combine(mutable,"inputs","source.json")),StrategyPreset=await Pin(Path.Combine(mutable,"inputs","preset.json")),TargetManifest=await Pin(Path.Combine(mutable,"target.json")),GenerationMetadata=await Pin(generation),PreparedHistoryPathBindings=await Pin(Path.Combine(mutable,"inputs","prepared-history-path-bindings.json"))};
  var finalAuthentication=await ResourceIo(address,ct=>backend.AuthenticateAsync(resourcePlan,ct),token);Fence(address,"Prepare");if(finalAuthentication.Claim!=observed.Claim||finalAuthentication.PostgresSystemIdentifier!=observed.PostgresSystemIdentifier||finalAuthentication.NatsProcessIdentity.ServerId!=observed.NatsProcessIdentity.ServerId)throw new InvalidDataException("PREPARATION.RESOURCE_CHANGED_DURING_MATERIALIZATION");
  var plan=layout with{Invocation=invocation};var planPath=Path.Combine(config.PreparedPlansDirectory,address.RunId.ToString("N")+"-"+address.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)+".json");Access(address,"Prepare",planPath,"Write");Directory.CreateDirectory(Path.GetDirectoryName(planPath)!);await WorkerBridgeFiles.WriteImmutableAsync(planPath,plan,token);Fence(address,"Prepare");
  return await retained.PrepareAsync(address,submittedInputs,token);
 }
 public Task<WorkerV2LaunchPlan> ResolveAsync(ControlAttemptAddress address,CancellationToken token)=>retained.ResolveAsync(address,token);
 public async Task ResetOwnedAsync(ControlAttemptAddress address,CancellationToken token)
 {
  Fence(address,"ResetFresh");var attempt=Current(address);
  // Retirement derives resource names solely from the durable attempt. It never needs source availability, parameter data or a new strategy qualification. The role is not used to read/change a ledger.
  var binding=Binding(attempt,"resource-retirement");var plan=new CaseResourcePlan(2,address,binding,CanonicalJson.Hash(OwnedNormalWire.TargetEnvelope(binding)));
  var evidence=await preserve(attempt,plan,token);Fence(address,"ResetFresh");var backend=resources(plan);
  if(physicalSupervision is not null){var scope=await ResourceIo(address,ct=>backend.AuthenticateRetirementObservationScopeAsync(plan,evidence,()=>Fence(address,"ResetFresh"),ct),token,true);if(!scope.NatsAdministrationAvailable)throw new InvalidDataException("SUPERVISION.RETIREMENT_NATS_ADMINISTRATION_UNAVAILABLE");if(observeResources is not null)await observeResources(plan,backend,token);}
  await ResourceIo(address,ct=>backend.RetireAsync(plan,evidence,ct),token,true);Fence(address,"ResetFresh");
 }
 async Task<T> ResourceIo<T>(ControlAttemptAddress address,Func<CancellationToken,Task<T>> operation,CancellationToken token,bool cleanup=false)
 {var budget=address.EffectOperationId is{} reset?physicalSupervision?.FindAdministrativeReset(reset):physicalSupervision?.Find(address.RunId,address.Generation);if(budget is null)return await operation(token);return cleanup?await budget.Owner.RunCleanupAsync(operation,token):await budget.Owner.RunIoAsync(operation,token);}
 public static void ValidateAccessPolicySubject(JsonObject policy,ControlAttemptAddress a)
 {
  var s=policy["Subject"];if(policy["Version"]?.GetValue<int>()!=1||s?["RunId"]?.GetValue<Guid>()!=a.RunId||s?["Generation"]?.GetValue<long>()!=a.Generation||s?["ControllerEpoch"]?.GetValue<long>()!=a.OwnerEpoch||s?["SubmittedRequestSha256"]?.GetValue<string>()!=a.SubmittedRequestSha256||s?["ResolvedCaseSha256"]?.GetValue<string>()!=a.ResolvedCaseSha256||policy["Rules"] is not JsonArray{Count:>0})throw new InvalidDataException("PREPARATION.ACCESS_POLICY_SUBJECT_INVALID");
 }
 public static void ValidateMetadata(JsonObject metadata,CaseResourcePlan plan)
 {
  if(metadata["Version"]?.GetValue<int>()!=1||metadata["State"]?.GetValue<string>()!="Prepared"||metadata["Owner"] is not JsonValue text||!text.TryGetValue<string>(out var ownerText))throw new InvalidDataException("PREPARATION.RESOURCE_METADATA_INVALID");
  var owner=StrictControlJson.Parse(System.Text.Encoding.UTF8.GetBytes(ownerText));if(owner["Instance"]?.GetValue<string>()!=plan.Bindings.InfrastructureInstance||owner["RunId"]?.GetValue<Guid>()!=plan.Attempt.RunId||owner["Generation"]?.GetValue<long>()!=plan.Attempt.Generation||owner["TargetSha256"]?.GetValue<string>()!=plan.TargetRegistrySha256)throw new InvalidDataException("PREPARATION.RESOURCE_OWNER_CHANGED");
  if(metadata["SelectedResources"]?["Scylla"]?.GetValue<string>()!="NotSelected.FileReplay"||metadata["Secrets"] is not JsonObject secrets||secrets.Count!=2||new[]{"pg","nats"}.Any(k=>secrets[k]?.GetValue<string>() is not{Length:64} value||!value.All(char.IsAsciiHexDigitLower)))throw new InvalidDataException("PREPARATION.RESOURCE_SELECTION_INVALID");
 }
}
