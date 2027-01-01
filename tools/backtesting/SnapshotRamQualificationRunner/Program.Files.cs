using System.Text.Json;
using Ifm.SnapshotRamQualificationAuthoring;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseResources;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static int Author(string[] args)
 {
  var bytes=WorkerV2Files.Read(Path.GetFullPath(args[5]),1048576);
  if(WorkerV2Files.Hash(bytes)!=args[6])throw new InvalidDataException("RAM.AUTHOR.CONFIG_PIN_CHANGED");
  var config=JsonSerializer.Deserialize<Dictionary<string,string?>>(bytes,Json)??throw new InvalidDataException("Private configuration required.");
  var setup=RamSetupAuthor.Build(args[1],args[2],args[3],args[4],config,args[7],args[8]);
  CaseOwnedResourceBackend.EnsurePrivateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[9]))!);
  var data=JsonSerializer.SerializeToUtf8Bytes(setup,Json);WorkerV2Files.WriteImmutableBytes(Path.GetFullPath(args[9]),data);
  Console.WriteLine("Authored setup SHA256: "+WorkerV2Files.Hash(data));return 0;
 }
 static T Read<T>(WorkerPinnedFile pin,long limit=67108864)
 {
  using var lease=NormalEffectAccess.Begin("owned-file",pin.Path,"read");lease?.Fence();WorkerV2Files.Verify(pin);
  var result=JsonSerializer.Deserialize<T>(WorkerV2Files.Read(pin.Path,limit),Json)??throw new InvalidDataException("Required pinned input missing.");lease?.Complete();return result;
 }
 static WorkerPinnedFile Write<T>(string name,T value)
 {
  var path=WorkerV2Files.Within(invocation.OutputDirectory,Path.Combine(invocation.OutputDirectory,name));
  var bytes=JsonSerializer.SerializeToUtf8Bytes(value,WorkerV2Files.Json);
  NormalEffectAccess.Run("owned-file",path,"write",()=>WorkerV2Files.WriteImmutableBytes(path,bytes));return new(path,bytes.LongLength,WorkerV2Files.Hash(bytes));
 }
}
