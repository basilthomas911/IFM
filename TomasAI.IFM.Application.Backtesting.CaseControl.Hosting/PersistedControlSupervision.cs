using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
public sealed record ControlResourceSelection(string CaseSha256,ControlPinnedFile ResourceProfile);
public sealed record ControlBudgetFiles(WorkerPinnedFile Profile,WorkerPinnedFile Identity);
public sealed record ControlBudgetAnchor(int Version,Guid OperationId,string SubmittedSha256,string CaseSha256,AttemptBudgetIdentity Identity);
/// <summary>Immutable physical validation-entry anchors survive retries and controller recovery.</summary>
public sealed class PersistedControlSupervision:IControlSupervision,IDisposable
{
 readonly string root;
 readonly Action fence;
 readonly TimeProvider physical;
 readonly Dictionary<string,(SupervisionProfile Profile,byte[] Bytes)> profiles=[];
 readonly HashSet<Guid> failureRetained=[];
 readonly Dictionary<Guid,ControlBudget> operations=[];
 readonly Dictionary<Guid,ControlBudget> administrative=[];
 readonly Dictionary<(Guid,long),ControlBudget> runs=[];
 readonly object gate=new();
 static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
 public PersistedControlSupervision(string namespaceRoot,IEnumerable<ControlResourceSelection> selections,Action requireCurrent,TimeProvider? physicalTime=null)
 {
  root=Path.Combine(Path.GetFullPath(namespaceRoot),"supervision");
  fence=requireCurrent;physical=physicalTime??TimeProvider.System;
  foreach(var row in selections)
   if(!Hash(row.CaseSha256)||!Hash(row.ResourceProfile.Sha256)||!profiles.TryAdd(row.CaseSha256,ReadProfile(row.ResourceProfile)))
    throw new SupervisionException("SUPERVISION.CASE_PROFILE_ROSTER");
  if(profiles.Count is <1 or >128)throw new SupervisionException("SUPERVISION.CASE_PROFILE_ROSTER");
 }
 static bool Hash(string? s)=>s is{Length:64}&&s.All(char.IsAsciiHexDigitLower);
 static (SupervisionProfile Profile,byte[] Bytes) ReadProfile(ControlPinnedFile pin)
 {
  if(!Path.IsPathFullyQualified(pin.Path))throw new SupervisionException("SUPERVISION.PROFILE_PATH");
  QualifiedCaseCatalog.RequireNoLinks(pin.Path);
  if(new FileInfo(pin.Path).Length is <2 or >1048576)throw new SupervisionException("SUPERVISION.PROFILE_BOUND");
  var bytes=File.ReadAllBytes(pin.Path);return(SupervisionProfile.Read(bytes,pin.Sha256),bytes);
 }
 public ControlBudget BeginValidation(Guid operationId,string submittedSha256,JsonObject input,DateTimeOffset validationEntryUtc)
 {
  lock(gate)
  {
   fence();
   if(input.Count!=2||input["schemaVersion"]?.GetValue<int>()!=2||input["caseSha256"]?.GetValue<string>() is not{} caseSha||!profiles.TryGetValue(caseSha,out var selected))throw new SupervisionException("SUPERVISION.CASE_NOT_SELECTED");
   var profile=selected.Profile;
   if(operationId==Guid.Empty||!Hash(submittedSha256))throw new SupervisionException("SUPERVISION.VALIDATION_IDENTITY");
   if(operations.TryGetValue(operationId,out var retained))
   {
    if(retained.Identity.SubmittedRequestSha256!=submittedSha256||retained.Identity.ProfileSha256!=profile.Sha256)throw new SupervisionException("SUPERVISION.RETRY_CONFLICT");
    retained.Owner.RequireAdmission();return retained;
   }
   if(operations.Count>=4096)throw new SupervisionException("SUPERVISION.VALIDATION_CAPACITY");
   if(operations.Values.Concat(administrative.Values).Any(b=>b.Snapshot().UnjoinedEffects>0))throw new SupervisionException("SUPERVISION.PREVIOUS_VALIDATION_UNJOINED");
   var path=Path.Combine(root,operationId.ToString("N")+".anchor.json");
   ControlBudgetAnchor anchor;ControlBudget? initialized=null;
   if(!File.Exists(path)&&File.Exists(Path.Combine(root,operationId.ToString("N")+".run-binding.json")))throw new SupervisionException("SUPERVISION.ORIGINAL_ANCHOR_MISSING");
   if(File.Exists(path))
   {
    anchor=Read<ControlBudgetAnchor>(path);
    if(anchor.Version!=1||anchor.OperationId!=operationId||anchor.SubmittedSha256!=submittedSha256||anchor.CaseSha256!=caseSha||anchor.Identity.ProfileSha256!=profile.Sha256)throw new SupervisionException("SUPERVISION.ANCHOR_CONFLICT");
   }
   else
   {
    anchor=new(1,operationId,submittedSha256,caseSha,AttemptBudgetIdentity.Create(operationId,submittedSha256,validationEntryUtc,profile,physical));
    var liveOwner=new AttemptSupervisor(profile,anchor.Identity,_=>{},physical);initialized=new ControlBudget(liveOwner,s=>Retain(s));operations.Add(operationId,initialized);
    liveOwner.RunIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();Write(path,anchor);return true;},CancellationToken.None)).GetAwaiter().GetResult();
   }
   var operationBinding=Path.Combine(root,operationId.ToString("N")+".run-binding.json");
   var identity=File.Exists(operationBinding)?Read<AttemptBudgetIdentity>(operationBinding):anchor.Identity;
   if(identity.StartOperationId!=anchor.OperationId||identity.SubmittedRequestSha256!=anchor.SubmittedSha256||identity.ProfileSha256!=anchor.Identity.ProfileSha256||identity.ValidationEnteredAtUtc!=anchor.Identity.ValidationEnteredAtUtc||identity.HardDeadlineUtc!=anchor.Identity.HardDeadlineUtc||identity.MonotonicOrigin!=anchor.Identity.MonotonicOrigin||identity.MonotonicFrequency!=anchor.Identity.MonotonicFrequency)throw new SupervisionException("SUPERVISION.ORIGINAL_ORIGIN_CHANGED");
   var owner=initialized?.Owner??new AttemptSupervisor(profile,identity,_=>{},physical);
   var budget=initialized??new ControlBudget(owner,s=>Retain(s));if(initialized is null)operations.Add(operationId,budget);
   owner.RequireAdmission();return budget;
  }
 }
 public void BindRun(ControlBudget budget,Guid runId,long generation)
 {
  lock(gate)
  {
   fence();budget.Owner.RequireAdmission();budget.Bind(runId,generation);
   Write(Path.Combine(root,budget.Identity.StartOperationId.ToString("N")+".run-binding.json"),budget.Identity);
   var path=Path.Combine(root,$"{runId:N}-{generation}.binding.json");
   if(File.Exists(path)){if(Read<AttemptBudgetIdentity>(path)!=budget.Identity)throw new SupervisionException("SUPERVISION.RUN_CONFLICT");}
   else Write(path,budget.Identity);
   if(runs.TryGetValue((runId,generation),out var other)&&!ReferenceEquals(other,budget))throw new SupervisionException("SUPERVISION.RUN_CONFLICT");
   runs[(runId,generation)]=budget;
  }
 }
 public ControlBudget? Find(Guid runId,long generation)
 {
  lock(gate)
  {
   fence();if(runs.TryGetValue((runId,generation),out var known))return known;
   var path=Path.Combine(root,$"{runId:N}-{generation}.binding.json");if(!File.Exists(path))return null;
   var id=Read<AttemptBudgetIdentity>(path);
   if(id.RunId!=runId||id.Generation!=generation)throw new SupervisionException("SUPERVISION.RUN_CONFLICT");
   var anchor=Read<ControlBudgetAnchor>(Path.Combine(root,id.StartOperationId.ToString("N")+".anchor.json"));
   if(anchor.OperationId!=id.StartOperationId||anchor.SubmittedSha256!=id.SubmittedRequestSha256||anchor.Identity.ProfileSha256!=id.ProfileSha256||anchor.Identity.ValidationEnteredAtUtc!=id.ValidationEnteredAtUtc||anchor.Identity.HardDeadlineUtc!=id.HardDeadlineUtc||anchor.Identity.MonotonicOrigin!=id.MonotonicOrigin||anchor.Identity.MonotonicFrequency!=id.MonotonicFrequency)throw new SupervisionException("SUPERVISION.ORIGINAL_ORIGIN_CHANGED");
   var profile=profiles.Values.Select(p=>p.Profile).FirstOrDefault(p=>p.Sha256==id.ProfileSha256)??throw new SupervisionException("SUPERVISION.PROFILE_NOT_SELECTED");
   var owner=new AttemptSupervisor(profile,id,_=>{},physical);var budget=new ControlBudget(owner,s=>Retain(s));
   if(operations.TryGetValue(id.StartOperationId,out var retained)){retained.Bind(runId,generation);runs[(runId,generation)]=retained;owner.Dispose();return retained;}
   operations[id.StartOperationId]=budget;runs[(runId,generation)]=budget;return budget;
  }
 }
 public IReadOnlyList<ControlBudget> SnapshotBudgets(){lock(gate)return operations.Values.Concat(runs.Values).Concat(administrative.Values).Distinct().ToArray();}
 public void RetainFailures()
 {
  foreach(var budget in SnapshotBudgets())if(budget.Snapshot().Failure is not null){lock(gate){if(failureRetained.Contains(budget.Identity.StartOperationId))continue;budget.Retain();failureRetained.Add(budget.Identity.StartOperationId);}}
 }
 public ControlBudget BeginAdministrativeReset(Guid operationId,string mutationSha256,Guid runId,long generation)
 {
  lock(gate){fence();if(operationId==Guid.Empty||!Hash(mutationSha256))throw new SupervisionException("SUPERVISION.ADMIN_IDENTITY");var application=Find(runId,generation)??throw new SupervisionException("SUPERVISION.RUN_NOT_BOUND");
   if(administrative.TryGetValue(operationId,out var known)){if(known.Identity.SubmittedRequestSha256!=mutationSha256||known.Identity.RunId!=runId||known.Identity.Generation!=generation)throw new SupervisionException("SUPERVISION.ADMIN_CONFLICT");return known;}
   if(administrative.Count>=4096)throw new SupervisionException("SUPERVISION.ADMIN_CAPACITY");
   var original=application.Owner.Profile;var policy=JsonSerializer.SerializeToUtf8Bytes(new{Schema="AdministrativeResetBudget.v1",SourceProfileSha256=original.Sha256,TotalSeconds=60,CleanupSeconds=Math.Min(30,original.CleanupSeconds),JoinSeconds=Math.Min(15,original.JoinSeconds)});var policySha=Convert.ToHexStringLower(SHA256.HashData(policy));
   var profile=original with{Sha256=policySha,ProfileId="AdministrativeReset.v1",TotalSeconds=60,CleanupReserveSeconds=45,PhaseSeconds=15,IoSeconds=15,NoProgressSeconds=15,CleanupSeconds=Math.Min(30,original.CleanupSeconds),JoinSeconds=Math.Min(15,original.JoinSeconds)};
   var path=Path.Combine(root,operationId.ToString("N")+".admin-reset.json");var identity=File.Exists(path)?Read<AttemptBudgetIdentity>(path):AttemptBudgetIdentity.Create(operationId,mutationSha256,physical.GetUtcNow(),profile,physical) with{RunId=runId,Generation=generation};
   if(identity.StartOperationId!=operationId||identity.SubmittedRequestSha256!=mutationSha256||identity.RunId!=runId||identity.Generation!=generation||identity.ProfileSha256!=policySha)throw new SupervisionException("SUPERVISION.ADMIN_CONFLICT");
   var owner=new AttemptSupervisor(profile,identity,_=>{},physical);var budget=new ControlBudget(owner,s=>Retain(s));administrative.Add(operationId,budget);owner.RunIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();Write(path,identity);WriteBytes(Path.Combine(root,operationId.ToString("N")+".admin-policy.json"),policy);return true;},CancellationToken.None)).GetAwaiter().GetResult();owner.EnterPhase("Reset");return budget;
  }
 }
 public ControlBudget? FindAdministrativeReset(Guid operationId){lock(gate){fence();return administrative.GetValueOrDefault(operationId);}}
 public ControlBudgetFiles WriteWorkerPins(Guid runId,long generation)
 {
  lock(gate)
  {
   fence();var budget=Find(runId,generation)??throw new SupervisionException("SUPERVISION.RUN_NOT_BOUND");budget.Owner.RequireAdmission();
   var selected=profiles.Values.First(p=>p.Profile.Sha256==budget.Identity.ProfileSha256);var directory=Path.Combine(root,$"{runId:N}-{generation}");
   var profilePath=Path.Combine(directory,"profile.json");var identityPath=Path.Combine(directory,"identity.json");WriteBytes(profilePath,selected.Bytes);Write(identityPath,budget.Identity);
   WorkerPinnedFile Pin(string path)=>new(path,new FileInfo(path).Length,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
   return new(Pin(profilePath),Pin(identityPath));
  }
 }
 public WorkerPinnedFile WriteCaseArtifact(Guid run,long generation,string name,byte[] bytes,string expectedSha256)
 {
  lock(gate){fence();var budget=Find(run,generation)??throw new SupervisionException("SUPERVISION.RUN_NOT_BOUND");budget.Owner.RequireAdmission();if(name is not("ordering-profile.json" or "supervision-plan.json")||bytes.Length is <2 or >1048576||Convert.ToHexStringLower(SHA256.HashData(bytes))!=expectedSha256)throw new SupervisionException("SUPERVISION.CASE_ARTIFACT_PIN");var path=Path.Combine(root,$"{run:N}-{generation}",name);WriteBytes(path,bytes);return new(path,bytes.LongLength,expectedSha256);}
 }
 void Retain(SupervisionSnapshot snapshot)
 {
  lock(gate)
  {
   fence();var bytes=JsonSerializer.SerializeToUtf8Bytes(snapshot,Json);
   var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
   Write(Path.Combine(root,$"{snapshot.Identity.StartOperationId:N}-{hash}.observation.json"),snapshot);
  }
 }
 T Read<T>(string path)
 {
  QualifiedCaseCatalog.RequireNoLinks(path);
  if(new FileInfo(path).Length is <2 or >65536)throw new SupervisionException("SUPERVISION.ANCHOR_BOUND");
  return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),Json)??throw new SupervisionException("SUPERVISION.ANCHOR_INVALID");
 }
 void Write<T>(string path,T value)=>WriteBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,Json));
 void WriteBytes(string path,byte[] bytes)
 {
  fence();QualifiedCaseCatalog.RequireNoLinks(root);Directory.CreateDirectory(Path.GetDirectoryName(path)!);QualifiedCaseCatalog.RequireNoLinks(path);
  if(File.Exists(path)){if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))throw new SupervisionException("SUPERVISION.IMMUTABLE_ORIGIN_CONFLICT");return;}
  var temporary=Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid().ToString("N")+".pending");
  try{using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.WriteThrough)){output.Write(bytes);output.Flush(true);}fence();File.Move(temporary,path,false);}
  finally{if(File.Exists(temporary))File.Delete(temporary);}
 }
 public void Dispose()
 {
  lock(gate){foreach(var budget in operations.Values.Concat(runs.Values).Concat(administrative.Values).Distinct())budget.Dispose();operations.Clear();runs.Clear();}
 }
}
