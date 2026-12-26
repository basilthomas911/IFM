using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using Ifm.SnapshotFinancialOwnedInvocation;
public static class FinancialPretradePackageSealer
{
 public static int Seal(string output)
 {
  var root=Path.GetFullPath(AppContext.BaseDirectory);var target=WorkerV2Files.Within(root,Path.GetFullPath(output));if(File.Exists(target))throw new IOException("PRETRADE.PACKAGE.IMMUTABLE_TARGET_EXISTS");
  WorkerPinnedFile Pin(string path){var b=File.ReadAllBytes(path);return new(Path.GetFullPath(path),b.LongLength,WorkerV2Files.Hash(b));}
  var files=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal).Select(Pin).ToImmutableArray();var selected=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var pin in files.Where(p=>Path.GetExtension(p.Path).Equals(".dll",StringComparison.OrdinalIgnoreCase))){using var stream=File.OpenRead(pin.Path);using var pe=new PEReader(stream);if(!pe.HasMetadata)continue;var metadata=pe.GetMetadataReader();if(!metadata.IsAssembly)continue;var name=metadata.GetString(metadata.GetAssemblyDefinition().Name);if(name.EndsWith(".resources",StringComparison.Ordinal))continue;if(!selected.TryAdd(name,pin.Path))throw new InvalidDataException("PRETRADE.PACKAGE.DUPLICATE_MANAGED_IDENTITY:"+name);}
  var manifest=new SnapshotConsumedPackageManifest(1,"SnapshotSharedCSharp.v1","ApplicationLifecycle.Runtime.v1","BootstrapReady",Environment.Version.ToString(),files,Pin(typeof(FinancialPretradePackageSealer).Assembly.Location),selected.ToImmutable(),RuntimeInformation.RuntimeIdentifier);var pending=target+".unqualified";WorkerV2Files.WriteImmutable(pending,manifest);
  var pendingPin=Pin(pending);using var held=new SnapshotConsumedPackage(pendingPin,"ApplicationLifecycle.Runtime.v1","BootstrapReady");held.RequireLoadedOwner(typeof(FinancialPretradeAdmission).Assembly);held.RequireLoadedOwner(typeof(FinancialPretradePackageSealer).Assembly);held.Dispose();File.Move(pending,target);var manifestPin=Pin(target);
  Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{Manifest=manifestPin,ManagedOwners=selected.Count,Files=files.Length,RuntimeVersion=Environment.Version.ToString(),RuntimeIdentifier=RuntimeInformation.RuntimeIdentifier,ExactConsumedClosureVerified=true,DevelopmentStarted=false,LifecycleExecuted=false},WorkerV2Files.Json));return 0;
 }
}
