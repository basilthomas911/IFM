using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace Ifm.SnapshotPreparedHistoryOwner;

public sealed record PreparedOwnerModule(string Name,long Bytes,string Sha256);
public sealed record PreparedOriginalOwnerBinding(int Version,string OriginalImplementationSha256,string OriginalFeaturesSha256,
 string FixtureSha256,long FixtureBytes,string ManifestSha256,DateOnly ValueDate,PreparedOwnerModule[] Modules);

/// <summary>Consumes the ORIGINAL pinned prepared owner. It does not override the current loader fingerprint,
/// grant calculation equivalence, calculate raw history, construct strategy decisions or dispatch actors.</summary>
public sealed class PinnedOriginalPreparedOwner:IDisposable
{
 readonly OwnerContext context;readonly object fixture;readonly MethodInfo read;readonly Type commandType;readonly object originalCalendar;readonly object gate=new();bool disposed;
 public PreparedOriginalOwnerBinding Binding{get;}
 public PinnedOriginalPreparedOwner(string ownedModuleRoot,string fixturePath,PreparedOriginalOwnerBinding binding)
 {
  if(binding.Version!=1||binding.Modules.Length is <5 or >256||binding.Modules.Select(m=>m.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=binding.Modules.Length||binding.FixtureBytes is <1 or >33554432||binding.Modules.Sum(m=>m.Bytes)>536870912)throw new InvalidDataException("PREPARED.ORIGINAL.BINDING_BOUNDS");
  Binding=binding;context=new(ownedModuleRoot,binding.Modules);
  try
  {
   var core=context.LoadFromAssemblyName(new("TomasAI.IFM.Application.Api.Server.Core"));var owner=core.GetType("TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPreparedHistoryFixture",true)!;
   if((string)owner.GetMethod("ImplementationSha256")!.Invoke(null,null)!=binding.OriginalImplementationSha256)throw new InvalidDataException("PREPARED.ORIGINAL.IMPLEMENTATION_CHANGED");
   fixture=owner.GetMethod("Load")!.Invoke(null,[fixturePath,binding.FixtureBytes,binding.FixtureSha256,binding.ManifestSha256,binding.ValueDate])!;
   var data=core.GetType("TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPreparedHistoryData",true)!;
   var bytes=ReadBounded(fixturePath,binding.FixtureBytes,binding.FixtureSha256);var current=JsonSerializer.Deserialize(bytes,data,Json)!;var entries=data.GetProperty("Entries")!.GetValue(current)!;
   if(Hash(JsonSerializer.SerializeToUtf8Bytes(entries,entries.GetType()))!=binding.OriginalFeaturesSha256)throw new InvalidDataException("PREPARED.ORIGINAL.FEATURES_CHANGED");
   read=owner.GetMethod("Read")!;commandType=read.GetParameters()[0].ParameterType;
   var calendarType=context.LoadFromAssemblyName(new("TomasAI.IFM.Application.MarketData")).GetType("TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar",true)!;originalCalendar=Activator.CreateInstance(calendarType,[null,null])!;
  }
  catch{context.Dispose();throw;}
 }
 public EsDailyArchiveImportResult Read(ImportEsDailyArchiveSessionCommand command,JsonElement verifiedOriginalEntry,IMarketSessionCalendar currentCalendar)
 {
  lock(gate)
  {
   ObjectDisposedException.ThrowIf(disposed,this);if(command.ManifestSha256!=Binding.ManifestSha256||command.EntityId.ScopeId==Guid.Empty||command.EntityId.Date>=Binding.ValueDate)throw new InvalidDataException("PREPARED.ORIGINAL.COMMAND_SCOPE");
   // Only technical data DTOs cross the load-context boundary. This does not execute an old actor/strategy.
   var oldCommand=JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(command),commandType,Json)!;
   // The original reader asks only IsTradingDate/GetSession for this exact date. Compare both
   // against the actual supplied normal calendar before invoking it; configured differences fail.
   var calendarType=originalCalendar.GetType();var date=command.EntityId.Date;var oldTrading=(bool)calendarType.GetMethod("IsTradingDate")!.Invoke(originalCalendar,[date])!;var oldBounds=calendarType.GetMethod("GetSession")!.Invoke(originalCalendar,[date])!;
   if(oldTrading!=currentCalendar.IsTradingDate(date)||!JsonSerializer.SerializeToUtf8Bytes(oldBounds,oldBounds.GetType()).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(currentCalendar.GetSession(date))))throw new InvalidDataException("PREPARED.ORIGINAL.CALENDAR_SEMANTICS_CHANGED");
   object result;try{result=read.Invoke(fixture,[oldCommand,verifiedOriginalEntry,originalCalendar])!;}catch(TargetInvocationException e) when(e.InnerException is{} inner){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();throw;}
   var resultBytes=JsonSerializer.SerializeToUtf8Bytes(result,result.GetType());if(resultBytes.Length>1048576)throw new InvalidDataException("PREPARED.ORIGINAL.RESULT_BYTES");
   var translated=JsonSerializer.Deserialize<EsDailyArchiveImportResult>(resultBytes,Json)??throw new InvalidDataException("PREPARED.ORIGINAL.RESULT_MISSING");
   if(!JsonSerializer.SerializeToUtf8Bytes(translated,Json).AsSpan().SequenceEqual(resultBytes))throw new InvalidDataException("PREPARED.ORIGINAL.RESULT_SCHEMA_CHANGED");
   return translated;
  }
 }
 public void Dispose(){lock(gate){if(disposed)return;disposed=true;context.Dispose();}}
 public string VerifyImported(EsDailyHistoryDefinition actualHistory)
 {
  lock(gate){ObjectDisposedException.ThrowIf(disposed,this);var verify=fixture.GetType().GetMethod("VerifyImported")!;var original=JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(actualHistory),verify.GetParameters()[0].ParameterType,Json)!;try{return (string)verify.Invoke(fixture,[original])!;}catch(TargetInvocationException e)when(e.InnerException is{} inner){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();throw;}}
 }
 static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static byte[] ReadBounded(string path,long bytes,string sha){using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);if(file.Length!=bytes)throw new InvalidDataException("PREPARED.ORIGINAL.FILE_LENGTH");var result=new byte[checked((int)bytes)];file.ReadExactly(result);if(Hash(result)!=sha)throw new InvalidDataException("PREPARED.ORIGINAL.FILE_HASH");return result;}
 sealed class OwnerContext:AssemblyLoadContext,IDisposable
 {
  readonly Dictionary<string,(string Path,FileStream Lease)> files=new(StringComparer.OrdinalIgnoreCase);
  public OwnerContext(string root,PreparedOwnerModule[] modules):base("PinnedPreparedOriginal"+Guid.NewGuid(),true)
  {
   root=Path.GetFullPath(root);for(DirectoryInfo? ancestor=new(root);ancestor is not null;ancestor=ancestor.Parent)if((ancestor.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("PREPARED.ORIGINAL.REPARSE_ROOT");
   try{foreach(var module in modules){if(module.Bytes is <1 or >67108864||module.Sha256 is not{Length:64}||!module.Sha256.All(char.IsAsciiHexDigitLower)||module.Name!=Path.GetFileName(module.Name)||!module.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("PREPARED.ORIGINAL.MODULE_IDENTITY");var path=Path.Combine(root,module.Name);if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("PREPARED.ORIGINAL.REPARSE_MODULE");var lease=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(lease.Length!=module.Bytes||Convert.ToHexStringLower(SHA256.HashData(lease))!=module.Sha256)throw new InvalidDataException("PREPARED.ORIGINAL.MODULE_CHANGED");lease.Position=0;files.Add(Path.GetFileNameWithoutExtension(module.Name),(path,lease));}catch{lease.Dispose();throw;}}}catch{Dispose();throw;}
  }
  protected override Assembly? Load(AssemblyName name)=>files.TryGetValue(name.Name!,out var item)?LoadFromAssemblyPath(item.Path):name.Name!.StartsWith("System.",StringComparison.Ordinal)||name.Name is "System" or "mscorlib" or "netstandard"||name.Name.StartsWith("Microsoft.",StringComparison.Ordinal)?null:throw new FileNotFoundException("PREPARED.ORIGINAL.UNPINNED_DEPENDENCY:"+name.Name);
  public void Dispose(){foreach(var file in files.Values)file.Lease.Dispose();files.Clear();Unload();}
 }
}
