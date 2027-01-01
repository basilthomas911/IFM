using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.CasePreparation;
public sealed record OwnedRuntimeNatsContract(string Operation,string Pattern);
/// <summary>Worker rights only. Administrative preparation and service cleanup policies are deliberately separate.</summary>
public static class OwnedRuntimeAccessPolicyBuilder
{
 public static CaseAccessPolicy Build(ControlAttemptAddress address,CompiledReplayEnvelope envelope,IReadOnlyList<WorkerPinnedFile> packageReads,IReadOnlyList<OwnedRuntimeNatsContract> subjects)
 {
  return BuildFromPins(address,envelope.BindingRequest,envelope.ReadRuntimeInputPins(),packageReads,subjects,envelope.ReadDataset());
 }
 internal static CaseAccessPolicy BuildFromPins(ControlAttemptAddress address,RuntimeBindingRequest b,IReadOnlyList<ReplayRuntimeInputPin> inputPins,IReadOnlyList<WorkerPinnedFile> packageReads,IReadOnlyList<OwnedRuntimeNatsContract> subjects,System.Text.Json.Nodes.JsonObject? dataset=null)
 {
  var t=b.Validate();
  if(address.RunId!=b.RunId||address.Generation!=b.Generation||address.SubmittedRequestSha256!=b.RequestSha256||subjects.Count is <1 or >4096||packageReads.Count is <1 or >4096)throw new InvalidDataException("RUNTIME.POLICY.EXACT_SELECTION_REQUIRED");
  if(subjects.Any(s=>string.IsNullOrWhiteSpace(s.Operation)||string.IsNullOrWhiteSpace(s.Pattern)||s.Pattern.StartsWith("$SYS",StringComparison.Ordinal)||s.Pattern is "*" or ">"))throw new InvalidDataException("RUNTIME.POLICY.COMPILED_SUBJECTS_REQUIRED");
  var rules=new List<CaseAccessRule>();
  foreach(var p in inputPins)rules.Add(new("owned-file","Read",p.Path,false,p.Bytes,p.Sha256));
  foreach(var p in packageReads)rules.Add(new("owned-file","Read",p.Path,false,p.Bytes,p.Sha256));
  foreach(var directory in inputPins.Select(p=>Path.GetDirectoryName(p.Path)!).Concat(packageReads.Select(p=>Path.GetDirectoryName(p.Path)!)).Append(t.MutableDirectory).Append(t.InputDirectory).Distinct(StringComparer.OrdinalIgnoreCase))rules.Add(new("owned-file","Read",directory));
  void NativeArchive(System.Text.Json.Nodes.JsonNode? descriptor)
  {
   if(descriptor is not System.Text.Json.Nodes.JsonObject file||file["Path"] is null)return;
   var path=file["Path"]!.GetValue<string>();var p=inputPins.SingleOrDefault(p=>Path.GetFullPath(p.Path)==Path.GetFullPath(path))??throw new InvalidDataException("RUNTIME.POLICY.ARCHIVE_PIN_REQUIRED");
   if(file["Sha256"]?.GetValue<string>()!=p.Sha256||file["Bytes"]?.GetValue<long>()!=p.Bytes)throw new InvalidDataException("RUNTIME.POLICY.ARCHIVE_IDENTITY_REQUIRED");
   rules.Add(new("native-archive","Read",p.Path,false,p.Bytes,p.Sha256));
  }
  void DatasetArchives(System.Text.Json.Nodes.JsonObject source)
  {
   NativeArchive(source["OriginalDefinitions"]);NativeArchive(source["OriginalWarmup"]);
   if(source["MarketArchives"] is System.Text.Json.Nodes.JsonArray markets)foreach(var archive in markets)NativeArchive(archive);
   if(source["AdditionalWarmup"] is System.Text.Json.Nodes.JsonArray warmups)foreach(var warmup in warmups)NativeArchive(warmup?["Original"]);
   if(source["CompanionFutures"] is System.Text.Json.Nodes.JsonArray companions)foreach(var companion in companions)DatasetArchives(companion!.AsObject());
  }
  if(dataset is not null)DatasetArchives(dataset);
  foreach(var pair in new[]{("NativeLibrary","native-library"),("ReplayExecutable","native-process")})
  {
   if(dataset?[pair.Item1] is not System.Text.Json.Nodes.JsonObject descriptor)continue;
   var path=descriptor["Path"]!.GetValue<string>();var pin=inputPins.SingleOrDefault(p=>Path.GetFullPath(p.Path)==Path.GetFullPath(path))??throw new InvalidDataException("RUNTIME.POLICY.NATIVE_PIN_REQUIRED");
   rules.Add(new(pair.Item2,"Read",pin.Path,false,pin.Bytes,pin.Sha256));if(pair.Item2=="native-process")rules.Add(new(pair.Item2,"Provision",pin.Path));
  }
  var pg=$"postgres://127.0.0.1:15432/{t.PostgresDatabase}/{t.RuntimePrincipal}";var nats=$"nats://127.0.0.1:14222/{t.RuntimePrincipal}";
  foreach(var cap in new[]{"postgres-application","postgres-command"})foreach(var mode in new[]{"Read","Write","Connect"})rules.Add(new(cap,mode,pg));
  rules.Add(new("nats-application","Connect",nats));
  foreach(var mode in new[]{"Write","Provision","Retire"})rules.Add(new("owned-file",mode,t.MutableDirectory,true));
  foreach(var directory in new[]{"logs","Logs","mailboxes","tasks","backups","runtime-temp","capture","raw-capture","recordings",Path.Combine(".artifacts","indicator-health")})rules.Add(new("owned-file","Read",Path.Combine(t.MutableDirectory,directory),true));
  foreach(var file in new[]{"emulator-ledger.json","normal-readiness.json","normal-completion.json","worker-execution.json","status.json"})rules.Add(new("owned-file","Read",Path.Combine(t.MutableDirectory,file)));
  OwnedRuntimeFileReadRoster.Append(rules,t);
  var immutable=new[]{t.InputDirectory,Path.Combine(t.MutableDirectory,"protocol"),Path.Combine(t.MutableDirectory,"target.json"),Path.Combine(t.MutableDirectory,"normal-invocation.json"),Path.Combine(t.MutableDirectory,t.NamespaceKey+".json"),Path.Combine(t.MutableDirectory,".ifm-backtesting-owner.json")};
  var policy=new CaseAccessPolicy(1,new(address.RunId,address.Generation,address.OwnerEpoch,address.SubmittedRequestSha256,address.ResolvedCaseSha256),rules.Distinct().ToArray(),NatsRules:subjects.Select(s=>new CaseAccessNatsRule(nats,s.Operation,s.Pattern)).ToArray(),ReadOnlyRoots:immutable);
  using var validation=new CaseAccessSession(policy,()=>{});return policy;
 }
}
