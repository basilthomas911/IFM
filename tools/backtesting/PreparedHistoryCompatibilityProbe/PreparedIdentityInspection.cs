using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class PreparedIdentityInspection
{
 public static object Inspect(string original,string current,string fixture)
 {
  var bytes=File.ReadAllBytes(fixture);var expected=JsonDocument.Parse(bytes).RootElement;var sha=Convert.ToHexStringLower(SHA256.HashData(bytes));
  object Owner(string directory,bool requireOriginal)
  {
   var context=new AssemblyLoadContext("PreparedOwner"+Guid.NewGuid(),true);context.Resolving+=(_,n)=>File.Exists(Path.Combine(directory,n.Name+".dll"))?context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory,n.Name+".dll"))):null;
   var module=context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory,"TomasAI.IFM.Application.Api.Server.Core.dll")));
   var type=module.GetType("TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPreparedHistoryFixture",true)!;
   var identity=(string)type.GetMethod("ImplementationSha256")!.Invoke(null,null)!;
   bool loaded=false;string? rejection=null;
   try{_=type.GetMethod("Load")!.Invoke(null,[fixture,(long)bytes.Length,sha,expected.GetProperty("HistoricalManifestSha256").GetString()!,DateOnly.Parse(expected.GetProperty("ValueDate").GetString()!)]);loaded=true;}
   catch(TargetInvocationException e){rejection=e.InnerException?.Message;}
   if(requireOriginal&&(!loaded||identity!=expected.GetProperty("ImplementationSha256").GetString()))throw new InvalidDataException("Original owner is not the declared prepared calculator: "+identity+":"+rejection);
   var dataType=module.GetType("TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPreparedHistoryData",true)!;
   var data=JsonSerializer.Deserialize(bytes,dataType,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})!;
   var entries=dataType.GetProperty("Entries")!.GetValue(data)!;
   var featureBytes=JsonSerializer.SerializeToUtf8Bytes(entries,entries.GetType());var featureHash=Convert.ToHexStringLower(SHA256.HashData(featureBytes));
   if(featureHash!=expected.GetProperty("FeaturesSha256").GetString())throw new InvalidDataException("Current/original feature schema changed serialized feature bytes.");
   return new{Directory=directory,ImplementationSha256=identity,OriginalLoaderAccepted=loaded,LoaderRejection=rejection,FeaturesSha256=featureHash,SchemaRoundtripEqual=true,Runtime=Environment.Version.ToString()};
  }
  return new{Fixture=fixture,Bytes=bytes.Length,Sha256=sha,Original=Owner(original,true),Current=Owner(current,false),Scope="Pure original owner hash/loader and feature-schema roundtrip only. No raw calculation, import, strategy, financial or infrastructure invocation."};
 }
}
