using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Qualification authority comes from the controller-pinned package, never generation metadata.</summary>
public static class SelectedAccessReference
{
 public sealed record Selection(WorkerPinnedFile Artifact,string ReferenceSha256,string CaseSha256,string QualifiedResolvedSha256);
 public static CaseAccessReferenceProof Load(WorkerV2Invocation invocation,JsonElement generation)
 {
  var manifest=invocation.RuntimePackageManifest??throw new CaseAccessException("ACCESS.REFERENCE.PACKAGE_REQUIRED");
  var inventory=WorkerRuntimePackageInventory.ReadAndVerify(manifest);
  using var package=JsonDocument.Parse(WorkerV2Files.Read(manifest.Path,16*1024*1024));
  if(!package.RootElement.TryGetProperty("AccessEffectQualification",out var selected))throw new CaseAccessException("ACCESS.REFERENCE.PACKAGE_SELECTION_REQUIRED");
  WorkerV2Files.RejectDuplicateProperties(System.Text.Encoding.UTF8.GetBytes(selected.GetRawText()));
  var selection=selected.Deserialize<Selection>(new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new CaseAccessException("ACCESS.REFERENCE.PACKAGE_SELECTION_REQUIRED");
  if(selection.QualifiedResolvedSha256!=invocation.ResolvedCaseSha256)throw new CaseAccessException("ACCESS.REFERENCE.INVOCATION_SELECTION");
  WorkerV2Files.Within(Path.GetDirectoryName(manifest.Path)!,selection.Artifact.Path);
  if(generation.TryGetProperty("AccessEffectQualification",out var metadataPin)&&metadataPin.Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)!=selection.Artifact)throw new CaseAccessException("ACCESS.REFERENCE.METADATA_SELECTION");
  if(!package.RootElement.TryGetProperty("ControllerAssembly",out var controllerValue))throw new CaseAccessException("ACCESS.REFERENCE.CONTROLLER_SELECTION");
  var controller=controllerValue.Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)??throw new CaseAccessException("ACCESS.REFERENCE.CONTROLLER_SELECTION");
  var assemblies=SelectAssemblies(invocation.WorkerAssembly,controller,inventory);
  var artifact=Read(new(selection.Artifact.Path,selection.Artifact.Bytes,selection.Artifact.Sha256));
  return CaseAccessReferenceQualification.Verify(artifact,new(selection.Artifact.Sha256,selection.ReferenceSha256,selection.CaseSha256,selection.QualifiedResolvedSha256,assemblies),Read);
 }
 public static QualificationAssembly[] SelectAssemblies(WorkerPinnedFile worker,WorkerPinnedFile controller,IReadOnlyList<WorkerPinnedFile> inventory)
 {
  // Backend-only owners belong to the selected controller. No duplicate elsewhere is a fallback.
  if(!inventory.Contains(worker))throw new CaseAccessException("ACCESS.REFERENCE.WORKER_SELECTION");
  if(!inventory.Contains(controller))throw new CaseAccessException("ACCESS.REFERENCE.CONTROLLER_SELECTION");
  var workerDirectory=Path.GetDirectoryName(Path.GetFullPath(worker.Path))!;
  var controllerDirectory=Path.GetDirectoryName(Path.GetFullPath(controller.Path))!;
  var backend=new[]{"TomasAI.IFM.Application.Backtesting.CaseBindings","TomasAI.IFM.Application.Backtesting.CasePreparation","TomasAI.IFM.Application.Backtesting.CaseResources"};
  var assemblies=CaseAccessReferenceQualification.RequiredAssemblyNames.Select(name=>
  {
   var isBackend=backend.Contains(name,StringComparer.Ordinal);
   var path=Path.Combine(isBackend?controllerDirectory:workerDirectory,name+".dll");
   var matches=inventory.Where(p=>Path.GetFullPath(p.Path).Equals(path,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)).ToArray();
   if(matches.Length!=1)throw new CaseAccessException(isBackend?"ACCESS.REFERENCE.CONTROLLER_ASSEMBLY_SELECTION":"ACCESS.REFERENCE.WORKER_ASSEMBLY_SELECTION");
   var pin=matches[0];return new QualificationAssembly(name,new(pin.Path,pin.Bytes,pin.Sha256));
  }).ToArray();
  return assemblies;
 }
 static byte[] Read(QualificationPin pin)
 {
  if(pin.Bytes is <1 or >512L*1024*1024)throw new CaseAccessException("ACCESS.REFERENCE.FILE_BOUND");
  WorkerV2Files.RequireSafePath(pin.Path);
  using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length!=pin.Bytes)throw new CaseAccessException("ACCESS.REFERENCE.FILE_LENGTH");
  var bytes=new byte[checked((int)pin.Bytes)];stream.ReadExactly(bytes);
  if(WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new CaseAccessException("ACCESS.REFERENCE.FILE_HASH");
  return bytes;
 }
}
