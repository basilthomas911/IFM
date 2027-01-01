using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SnapshotConsumedPackageManifest(int Version,string Contract,string ProfileId,string Qualification,string RuntimeVersion,ImmutableArray<WorkerPinnedFile> Files,WorkerPinnedFile EntryAssembly,ImmutableDictionary<string,string> AssemblySelection,string RuntimeIdentifier);
/// <summary>Held immutable package closure; missing transitive dependencies are rejected before invocation.</summary>
public sealed class SnapshotConsumedPackage:IDisposable
{
 readonly List<FileStream> leases=[];readonly Dictionary<string,WorkerPinnedFile> assemblies=new(StringComparer.OrdinalIgnoreCase);
 public SnapshotConsumedPackageManifest Manifest{get;}
 public SnapshotConsumedPackage(WorkerPinnedFile manifest,string expectedProfileId,string expectedQualification="ComponentOnly")
 {
  try{
   WorkerV2Files.Verify(manifest);Hold(manifest,16*1024*1024);var bytes=WorkerV2Files.Read(manifest.Path,16*1024*1024);WorkerV2Files.RejectDuplicateProperties(bytes);
   Manifest=JsonSerializer.Deserialize<SnapshotConsumedPackageManifest>(bytes,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("SNAPSHOT.PACKAGE.NULL");
   if(Manifest.Version!=1||Manifest.Contract!="SnapshotSharedCSharp.v1"||Manifest.ProfileId!=expectedProfileId||expectedQualification is not("ComponentOnly" or "BootstrapReady")||Manifest.Qualification!=expectedQualification||Manifest.RuntimeVersion!=Environment.Version.ToString()||Manifest.Files.IsDefault||Manifest.Files.Length is <1 or >4096)throw new InvalidDataException("SNAPSHOT.PACKAGE.CONTRACT_OR_PROFILE");
   var root=Path.GetDirectoryName(Path.GetFullPath(manifest.Path))!;var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var candidates=new Dictionary<string,List<WorkerPinnedFile>>(StringComparer.OrdinalIgnoreCase);long total=0;
   foreach(var pin in Manifest.Files){WorkerV2Files.Within(root,pin.Path);if(!names.Add(Path.GetFullPath(pin.Path))||(total=checked(total+pin.Bytes))>4L*1024*1024*1024)throw new InvalidDataException("SNAPSHOT.PACKAGE.DUPLICATE_OR_TOTAL");Hold(pin,512L*1024*1024);
    if(Path.GetExtension(pin.Path).Equals(".dll",StringComparison.OrdinalIgnoreCase)){using var input=File.OpenRead(pin.Path);using var pe=new PEReader(input);if(pe.HasMetadata){var m=pe.GetMetadataReader();if(m.IsAssembly){var n=m.GetString(m.GetAssemblyDefinition().Name);if(!n.EndsWith(".resources",StringComparison.Ordinal)){if(!candidates.TryGetValue(n,out var list))candidates[n]=list=[];list.Add(pin);}}}}
   }
   if(Manifest.RuntimeIdentifier!=System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier||Manifest.AssemblySelection.Count!=candidates.Count||!Manifest.Files.Contains(Manifest.EntryAssembly))throw new InvalidDataException("SNAPSHOT.PACKAGE.RID_OR_SELECTION_SCOPE");
   var resolver=new System.Runtime.Loader.AssemblyDependencyResolver(Manifest.EntryAssembly.Path);
   foreach(var candidate in candidates){if(!Manifest.AssemblySelection.TryGetValue(candidate.Key,out var selected))throw new InvalidDataException("SNAPSHOT.PACKAGE.MISSING_EXPLICIT_SELECTION");var exact=candidate.Value.SingleOrDefault(p=>Path.GetFullPath(p.Path).Equals(Path.GetFullPath(selected),StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException("SNAPSHOT.PACKAGE.SELECTION_OUTSIDE_PINNED_FILES");var actual=resolver.ResolveAssemblyToPath(new AssemblyName(candidate.Key));if(actual is null||!Path.GetFullPath(actual).Equals(Path.GetFullPath(exact.Path),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SNAPSHOT.PACKAGE.HOST_SELECTION_CHANGED:"+candidate.Key);assemblies.Add(candidate.Key,exact);}
   var framework=((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")??"").Split(Path.PathSeparator).Where(p=>p.Contains(Path.DirectorySeparatorChar+"shared"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).ToDictionary(p=>Path.GetFileNameWithoutExtension(p),p=>p,StringComparer.OrdinalIgnoreCase);
   foreach(var own in assemblies.Values){using var input=File.OpenRead(own.Path);using var pe=new PEReader(input);var metadata=pe.GetMetadataReader();foreach(var handle in metadata.AssemblyReferences){var reference=metadata.GetAssemblyReference(handle);var name=metadata.GetString(reference.Name);var actual=assemblies.TryGetValue(name,out var pin)?pin.Path:framework.GetValueOrDefault(name);if(actual is null)throw new InvalidDataException("SNAPSHOT.PACKAGE.MISSING_TRANSITIVE:"+name);
    var resolved=AssemblyName.GetAssemblyName(actual);if(resolved.Version<reference.Version)throw new InvalidDataException("SNAPSHOT.PACKAGE.OLDER_ABI:"+name);
   }}
  }catch{Dispose();throw;}
 }
 void Hold(WorkerPinnedFile pin,long maximum){if(pin.Bytes is <1||pin.Bytes>maximum||pin.Sha256.Length!=64||!pin.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.PACKAGE.PIN_BOUNDS");WorkerV2Files.RequireSafePath(pin.Path);var lease=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(lease.Length!=pin.Bytes||Convert.ToHexStringLower(SHA256.HashData(lease))!=pin.Sha256)throw new InvalidDataException("SNAPSHOT.PACKAGE.PIN_CHANGED");leases.Add(lease);}catch{lease.Dispose();throw;}}
 public void RequireLoadedOwner(Assembly actual){if(!assemblies.TryGetValue(actual.GetName().Name!,out var pin)||Path.GetFullPath(actual.Location)!=Path.GetFullPath(pin.Path)||WorkerV2Files.Hash(File.ReadAllBytes(actual.Location))!=pin.Sha256)throw new InvalidDataException("SNAPSHOT.PACKAGE.AMBIENT_OWNER_REFUSED");}
 public void Dispose(){foreach(var lease in leases)lease.Dispose();leases.Clear();}
}
