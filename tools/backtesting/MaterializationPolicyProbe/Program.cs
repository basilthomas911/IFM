using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length is <2 or >4)throw new ArgumentException("<repository root> <new evidence.json> [configuration.json] [--verify-existing-file-component]");
var root=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);if(File.Exists(output))throw new IOException("New evidence required");
var explicitConfig=args.Length>=3&&args[2]!="--verify-existing-file-component"?StrictControlJson.Parse(await File.ReadAllBytesAsync(args[2])):null;
var scratch=explicitConfig?["ScratchDirectory"]?.GetValue<string>()??Path.Combine(root,".artifacts/w04/private/materialization-policy-v1");var verifyingExisting=args.Contains("--verify-existing-file-component");if(Directory.Exists(scratch)&&!verifyingExisting)throw new IOException("Never-used materialization root required");
var config=explicitConfig??StrictControlJson.Parse(await File.ReadAllBytesAsync(Path.Combine(root,".artifacts/w03/evidence/control-host-inspection-config-v1.json")));var row=config["Cases"]![0]!.Deserialize<ControlCaseCatalogEntry>()!;
var decoder=Path.Combine(root,".artifacts/w02-source-decode-target/debug/ifm-offline-source-decode.exe");
using var catalog=new OwnedNormalCaseCatalog([new(row,explicitConfig?["PackageRoot"]?.GetValue<string>()??Path.Combine(root,".artifacts/w02-contracts/morning-bull-profit-v3"),"case.json",Path.Combine(root,".artifacts/w02-contracts/content"),new(decoder,Hash(await File.ReadAllBytesAsync(decoder)),TimeSpan.FromMinutes(10),scratch+"-qualification-"+Guid.NewGuid().ToString("N"),explicitConfig?["SourceComponentOwnerProofSha256"]?.GetValue<string>()))]);
var at=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");var a=new ControlAttempt(Guid.NewGuid(),1,Guid.NewGuid(),new('a',64),row.QualifiedResolved.Sha256,new('b',64),1,1,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,at,at,at.AddMinutes(10),new(){["schemaVersion"]=2,["caseSha256"]=row.CaseSha256});
if(verifyingExisting){var markers=Directory.GetFiles(scratch,".case-package-owner.json",SearchOption.AllDirectories);if(markers.Length!=1)throw new InvalidDataException("Exact one retained file-component marker required");var marker=JsonNode.Parse(await File.ReadAllBytesAsync(markers[0]))!;if(marker["PackageSha256"]!.GetValue<string>()!=row.CaseSha256||marker["TradingAuthorized"]!.GetValue<bool>())throw new InvalidDataException("Retained component identity mismatch");a=a with{RunId=Guid.Parse(marker["RunId"]!.GetValue<string>())};}
var snapshot=await catalog.GetAsync(a,default);var binding=new RuntimeBindingRequest(a.RunId,1,a.SubmittedRequestSha256,new('c',32),scratch,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role",snapshot.Resolved.ReadDocument()["startingState"]!["accountRole"]!.GetValue<string>());
var envelope=new ReplayRuntimeBindingCompiler().Compile(snapshot.Package,snapshot.Resolved,snapshot.Coverage,binding);var planned=envelope.ReadRuntimeInputPins();var address=new ControlAttemptAddress(a.RunId,1,a.SubmittedRequestSha256,a.ResolvedCaseSha256,1);
var rules=new List<CaseAccessRule>();foreach(var mode in new[]{"read","write","provision"})rules.Add(new("owned-file",mode,envelope.Targets.InputDirectory,true));foreach(var item in snapshot.Package.Artifacts)rules.Add(new("accepted-content","read",$"sha256:{item.Sha256}:{item.Bytes}"));
if(!verifyingExisting)using(var preparation=new CaseAccessSession(new(1,new(a.RunId,1,1,a.SubmittedRequestSha256,a.ResolvedCaseSha256),rules.ToArray()),()=>{}))await envelope.MaterializeAsync(new ReplayMaterializationAccess(preparation.Require));
var actual=Directory.GetFiles(envelope.Targets.InputDirectory,"*",SearchOption.AllDirectories);if(actual.Length!=planned.Count||!actual.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(planned.Select(p=>p.Path)))throw new InvalidDataException("Actual materialization roster differs from planned exact pins");
foreach(var p in planned)if(new FileInfo(p.Path).Length!=p.Bytes||await HashFile(p.Path)!=p.Sha256)throw new InvalidDataException("Materialized byte/hash mismatch: "+Path.GetFileName(p.Path));
var byteProof=Path.ChangeExtension(output,"bytes.json");await using(var verifiedFile=new FileStream(byteProof,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(verifiedFile,new{Version=1,HistoricalCaseSha256=snapshot.Package.RootSha256,InputDirectory=envelope.Targets.InputDirectory,PlannedFiles=planned.Count,ActualFiles=actual.Length,AllExactBytesAndHashesVerified=true,ExistingReadOnlyFileComponentVerification=verifyingExisting,NormalApplicationStarted=false,FinancialLifecycleExecuted=false});}
var packageManifestPath=explicitConfig?["RuntimePackageManifest"]?.GetValue<string>()??Path.Combine(root,".artifacts/w13/packages/w03-worker-integration-v3/runtime-package-manifest.json");var packageManifest=new WorkerPinnedFile(packageManifestPath,new FileInfo(packageManifestPath).Length,await HashFile(packageManifestPath));var package=WorkerRuntimePackageInventory.ReadAndVerify(packageManifest);
var policy=OwnedRuntimeAccessPolicyBuilder.Build(address,envelope,package,[new("publish","command.fixture.>")]);
var nativeCount=0;var forbidden=0;using(var access=new CaseAccessSession(policy,()=>{}))
{
 foreach(var p in planned)access.Require("owned-file",p.Path,"Read");
 foreach(var r in policy.Rules.Where(r=>r.Capability is "native-library" or "native-process" or "native-archive")){access.Require(r.Capability,r.Destination,r.Mode);nativeCount++;}
 foreach(var path in new[]{planned[0].Path,Path.Combine(envelope.Targets.MutableDirectory,"protocol","capability"),Path.Combine(envelope.Targets.MutableDirectory,"target.json")}){using var rejection=new CaseAccessSession(policy,()=>{});try{rejection.Require("owned-file",path,"Write");throw new InvalidDataException("Immutable write granted");}catch(CaseAccessException){if(!rejection.Snapshot().Faulted)throw new InvalidDataException("Denied mutation did not latch failed qualification");forbidden++;}}
 foreach(var path in new[]{Path.Combine(envelope.Targets.MutableDirectory,"logs","status.log"),Path.Combine(envelope.Targets.MutableDirectory,"emulator-ledger.json.owner")})access.Require("owned-file",path,"Read");
}
var report=new{Version=1,Status="Passed",Scope=explicitConfig is null?"GenuineHistoricalV3CaseFileMaterializationAndNewPolicyLayoutOnly_NotNewReferenceQualification":"SelectedNewCaseFileMaterializationAndAccessPolicy_ComponentOnly",CaseSha256=snapshot.Package.RootSha256,GenuineCoverageGateCount=snapshot.Coverage.ReadDocument()["gates"]!.AsArray().Count,PlannedInputFiles=planned.Count,ActualInputFiles=actual.Length,EveryOriginalByteHashMatched=true,NativeRightsExercised=nativeCount,ImmutableWritesDenied=forbidden,WorkerAdminRights=false,InputDirectory=envelope.Targets.InputDirectory,NormalApplicationStarted=false,DatabaseStarted=false,FullLifecycleExecuted=false};
await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,report,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}Console.WriteLine(JsonSerializer.Serialize(report));
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
static async Task<string> HashFile(string path){await using var file=File.OpenRead(path);return Convert.ToHexStringLower(await SHA256.HashDataAsync(file));}
