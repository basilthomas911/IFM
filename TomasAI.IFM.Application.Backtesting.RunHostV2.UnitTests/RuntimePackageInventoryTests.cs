using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class RuntimePackageInventoryTests
{
 [Theory][InlineData("ChangedDependency")][InlineData("DuplicatePath")][InlineData("Traversal")][InlineData("MissingFile")][InlineData("WrongWorker")][InlineData("TrimmedTraversal")]
 public void RuntimeDependencyInventoryRejectsTamperAndUnsafeClosure(string mutation)
 {
  using var f=new WorkerKernelTests.Fixture();var other=WorkerKernelTests.Fixture.Pin(Path.Combine(f.Root,"dependency.dll"),"fixture dependency"u8.ToArray());var pins=new[]{f.Invocation.WorkerAssembly,other};
  var document=Document(f.Root,f.Invocation.WorkerAssembly,pins,true);var rows=document["Files"]!.AsArray();
  if(mutation=="DuplicatePath")rows.Add(rows[0]!.DeepClone());
  if(mutation=="Traversal")rows[1]!["RelativePath"]="../outside.dll";if(mutation=="TrimmedTraversal")rows[1]!["RelativePath"]=".. /outside.dll";
  if(mutation=="WrongWorker")document["WorkerAssemblySha256"]=new string('c',64);
  var manifest=WorkerKernelTests.Fixture.Pin(Path.Combine(f.Root,"runtime-package.json"),JsonSerializer.SerializeToUtf8Bytes(document));
  if(mutation=="ChangedDependency")File.WriteAllText(other.Path,"changed dependency");if(mutation=="MissingFile")File.Delete(other.Path);
  if(mutation=="MissingFile")Assert.Throws<FileNotFoundException>(()=>WorkerRuntimePackageInventory.ReadAndVerify(manifest,true));else Assert.Throws<InvalidDataException>(()=>WorkerRuntimePackageInventory.ReadAndVerify(manifest,true));
 }
 [Fact]public void IntegrationCandidateCanBeInspectedButCannotAuthorizeNormalBootstrap()
 {using var f=new WorkerKernelTests.Fixture();var document=Document(f.Root,f.Invocation.WorkerAssembly,[f.Invocation.WorkerAssembly],false);var manifest=WorkerKernelTests.Fixture.Pin(Path.Combine(f.Root,"runtime-package.json"),JsonSerializer.SerializeToUtf8Bytes(document));Assert.Contains(f.Invocation.WorkerAssembly,WorkerRuntimePackageInventory.ReadAndVerify(manifest));Assert.Throws<InvalidDataException>(()=>WorkerRuntimePackageInventory.ReadAndVerify(manifest,true));}
 internal static JsonObject Document(string root,WorkerPinnedFile assembly,WorkerPinnedFile[] pins,bool ready)=>JsonSerializer.SerializeToNode(new{SourceToArtifactInputs=WorkerKernelTests.Fixture.Pin(Path.Combine(root,"source-inputs.json"),"{}"u8.ToArray()),Version=2,ProtocolVersion="CaseWorkerEpochFence.v2",ExecutionMode="NormalApplication",BootstrapPackageReady=ready,WorkerAssembly=assembly,WorkerAssemblySha256=assembly.Sha256,Files=pins.Select(pin=>new{Role="IsolatedComponentFixture",RelativePath=Path.GetRelativePath(root,pin.Path).Replace('\\','/'),pin.Path,pin.Bytes,pin.Sha256})})!.AsObject();
}

