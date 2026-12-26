using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeOwner;
public static class SelectedResourceAbi
{
 public static void RequireLoaded(){var type=typeof(CaseResourceBackendOptions);var p=type.GetProperty("SuperviseOwnedHelperIdentity");if(p?.PropertyType!=typeof(Action<CaseOwnedProcessIdentity>)||p.GetMethod is null||p.SetMethod is null)throw new InvalidDataException("PRETRADE.SELECTED_RESOURCE_HELPER_IDENTITY_ABI_REQUIRED");}
 public static void RequireCounterpart(WorkerPinnedFile pin){WorkerV2Files.Verify(pin);var current=typeof(CaseResourceBackendOptions).Assembly.Location;var b=WorkerV2Files.Read(current,536870912);if(pin.Bytes!=b.Length||pin.Sha256!=WorkerV2Files.Hash(b))throw new InvalidDataException("PRETRADE.SELECTED_RESOURCE_CROSS_ROLE_BYTES_REQUIRED");RequireFile(pin);}
 public static void RequireChildSelection(TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage child){var name=typeof(CaseResourceBackendOptions).Assembly.GetName().Name!;if(!child.Manifest.AssemblySelection.TryGetValue(name,out var path))throw new InvalidDataException("PRETRADE.SELECTED_RESOURCE_CHILD_SELECTION_REQUIRED");var pin=child.Manifest.Files.Single(p=>Path.GetFullPath(p.Path).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase));RequireCounterpart(pin);}
 public static void RequireFile(WorkerPinnedFile pin){WorkerV2Files.Verify(pin);using var s=File.OpenRead(pin.Path);using var pe=new PEReader(s);if(!pe.HasMetadata)throw new InvalidDataException("PRETRADE.SELECTED_RESOURCE_MANAGED_OWNER_REQUIRED");var r=pe.GetMetadataReader();var matches=0;foreach(var h in r.TypeDefinitions){var t=r.GetTypeDefinition(h);if(r.GetString(t.Name)!="CaseResourceBackendOptions"||r.GetString(t.Namespace)!="TomasAI.IFM.Application.Backtesting.CaseResources")continue;foreach(var ph in t.GetProperties()){var p=r.GetPropertyDefinition(ph);if(r.GetString(p.Name)=="SuperviseOwnedHelperIdentity"&&!p.GetAccessors().Getter.IsNil&&!p.GetAccessors().Setter.IsNil)matches++;}}if(matches!=1)throw new InvalidDataException("PRETRADE.SELECTED_RESOURCE_HELPER_IDENTITY_ABI_REQUIRED");}
}
