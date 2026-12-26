using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
var workerPackage=args.Length>1&&args[0] is "author-worker" or "seal-worker" or "verify-worker" or "verify-profile-binding-worker";
var root=workerPackage?Path.GetFullPath(args[1])+Path.DirectorySeparatorChar:AppContext.BaseDirectory;
if(workerPackage)args=[args[0]=="author-worker"?"author":args[0]=="verify-worker"?"verify":args[0]=="verify-profile-binding-worker"?"binding-only":"seal",..args.Skip(2)];var json=EsDailySnapshotJson.CreateOptions();var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);
WorkerPinnedFile Pin(string p)=>new(Path.GetFullPath(p),new FileInfo(p).Length,WorkerV2Files.Hash(File.ReadAllBytes(p)));
if(args.Length<1)throw new ArgumentException("author <sdk-receipt> | seal | verify <profile> | sdk-install <profile>");
if(args[0]=="author"){
 if(args.Length!=2)throw new ArgumentException("Pinned SDK receipt required");var source=Path.GetFullPath(args[1]);var receipt=Path.Combine(root,"sdk-qualification.json");if(File.Exists(receipt))throw new IOException("Fresh package authoring required");File.Copy(source,receipt);
 var sdk=new SnapshotSdkSelection(Pin(receipt),SnapshotQualifiedSdk.ApprovedPins.Keys.ToImmutableDictionary(n=>n,n=>Pin(Path.Combine(root,n+".dll"))));SnapshotQualifiedSdk.Verify(sdk);
 foreach(var profile in Enum.GetValues<EsDailyProfile>()){
  var directory=Path.Combine(root,"profiles",profile.ToString());if(Directory.Exists(directory))throw new IOException("Fresh profile required");Directory.CreateDirectory(directory);
  var resources=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,"resources.template.json")))!;resources["profileId"]=profile+".Runtime.v1";var resourcesPath=Path.Combine(directory,"resources.json");File.WriteAllText(resourcesPath,resources.ToJsonString());
  var policy=SnapshotProfileEffects.Create(profile,limits);File.WriteAllBytes(Path.Combine(directory,"effect-policy.json"),JsonSerializer.SerializeToUtf8Bytes(policy,json));
  var recipe=SnapshotRuntimeProfiles.Recipe(profile);var transportBytes=profile is EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence or EsDailyProfile.SnapshotWorkflowResearchComparison?1048576:4194304;var profileLimits=new EsDailyCanonicalLimits(128,transportBytes,100000);var manifest=new SnapshotRuntimeProfileManifest(1,profile+".Runtime.v1",profile,Pin(resourcesPath),policy.ContentHash,recipe,new("SinglePreparation.v1",64,16*1024*1024),new(1000,64,256),SnapshotRuntimeProfiles.Owners(profile),recipe.RequiresNats?sdk:null,new(1024,536870912,256,67108864,128,1000,1000,profile is EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence or EsDailyProfile.SnapshotWorkflowResearchComparison?30000:5000),new(128,transportBytes,100000,33554432));
  var path=Path.Combine(directory,"profile.json");File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(manifest,json));_=SnapshotRuntimeProfiles.Resolve(Pin(path),profile,policy,profileLimits);
 }
 Console.WriteLine("Authored five explicit immutable profile/effect/resource recipes; no application started.");return;
}
if(args[0]=="seal"){
 var files=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Where(p=>!Path.GetFileName(p).StartsWith("runtime-package-",StringComparison.Ordinal)).Select(Pin).ToImmutableArray();
 var entry=Pin(Path.Combine(root,workerPackage?"SnapshotWorker.dll":"SnapshotRuntime.QualificationProbe.dll"));var resolver=new System.Runtime.Loader.AssemblyDependencyResolver(entry.Path);var assetSelection=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.OrdinalIgnoreCase);
 foreach(var file in files.Where(f=>f.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))){using var input=File.OpenRead(file.Path);using var pe=new PEReader(input);if(pe.HasMetadata){var metadata=pe.GetMetadataReader();if(metadata.IsAssembly){var name=metadata.GetString(metadata.GetAssemblyDefinition().Name);if(!name.EndsWith(".resources",StringComparison.Ordinal))assetSelection[name]=resolver.ResolveAssemblyToPath(new AssemblyName(name))??throw new InvalidDataException("Explicit host asset selection missing: "+name);}}}
 foreach(var profile in Enum.GetValues<EsDailyProfile>()){var manifest=new SnapshotConsumedPackageManifest(1,"SnapshotSharedCSharp.v1",profile+".Runtime.v1","ComponentOnly",Environment.Version.ToString(),files,entry,assetSelection.ToImmutable(),System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier);var path=Path.Combine(root,"runtime-package-"+profile+".json");if(File.Exists(path))throw new IOException("Fresh seal required");File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(manifest));}
 Console.WriteLine("Sealed component package; BootstrapReady remains false.");return;
}
if(args.Length!=2||!Enum.TryParse<EsDailyProfile>(args[1],out var selected)||!Enum.IsDefined(selected))throw new ArgumentException("Exact profile required");
if(args[0]=="binding-only"){
 var path=Path.Combine(root,"profiles",selected.ToString());var bindingEffect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(path,"effect-policy.json")),json)!;var profileValue=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(File.ReadAllBytes(Path.Combine(path,"profile.json")),json)!;var transport=profileValue.TransportLimits!;var actual=SnapshotRuntimeProfiles.Resolve(Pin(Path.Combine(path,"profile.json")),selected,bindingEffect,new(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount));
 Console.WriteLine(JsonSerializer.Serialize(new{Scope="ConfigurationBindingOnly_NotPackageAdmission",Profile=actual.Manifest.ProfileId,ProfileSha256=actual.ManifestSha256,Audit=actual.Manifest.Audit,CleanupSeconds=actual.Resources.CleanupSeconds,RuntimeSha256=WorkerV2Files.Hash(File.ReadAllBytes(typeof(SnapshotRuntimeProfiles).Assembly.Location)),StrategyInvoked=false}));return;
}
using var package=new SnapshotConsumedPackage(Pin(Path.Combine(root,"runtime-package-"+selected+".json")),selected+".Runtime.v1");package.RequireLoadedOwner(typeof(SnapshotRuntimeProfiles).Assembly);package.RequireLoadedOwner(typeof(AttemptSupervisor).Assembly);
var dir=Path.Combine(root,"profiles",selected.ToString());var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(dir,"effect-policy.json")),json)!;var binding=SnapshotRuntimeProfiles.Resolve(Pin(Path.Combine(dir,"profile.json")),selected,effect,limits);
if(args[0]=="sdk-install"){
 using var owner=SnapshotRuntimeProfiles.CreateOwner(binding,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('a',64),DateTimeOffset.UtcNow,binding.Resources),_=>{});var installed=SnapshotQualifiedSdk.Install(binding,owner);Console.WriteLine(JsonSerializer.Serialize(new{Profile=selected.ToString(),InstalledOwner=installed.Snapshot(),ApplicationStarted=false,FinancialLifecycleExecuted=false}));return;
}
if(args[0]=="control"){await SnapshotControlProbe.Run(root,selected,binding,limits);return;}
if(args[0]!="verify")throw new ArgumentException("Unsupported command");Console.WriteLine(JsonSerializer.Serialize(new{Profile=binding.Manifest.ProfileId,ManifestSha256=binding.ManifestSha256,Capability=binding.Capability,Collector=binding.Manifest.Collector,Selection=binding.Manifest.Selection,PackageFiles=package.Manifest.Files.Length,Qualification=package.Manifest.Qualification,ApplicationStarted=false,FinancialLifecycleExecuted=false}));
