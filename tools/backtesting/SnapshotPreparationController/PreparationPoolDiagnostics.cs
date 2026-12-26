using System.Reflection;
using System.Runtime.CompilerServices;
using Npgsql;
namespace Ifm.SnapshotPreparationController;
public sealed record PreparationPoolIdentity(string Instance,string PoolType,string Host,int Port,string Database,string Username,bool Pooling,int MinimumPool,int MaximumPool,int ConnectionTimeoutSeconds,int CommandTimeoutSeconds,string SearchPath,string ApplicationName,string Options);
public sealed record PreparationPoolSnapshot(string Phase,int CachedKeys,int ConstructedPools,PreparationPoolIdentity[] Pools,string? Unavailable);
/// <summary>Bounded readonly view of actual already constructed provider pools. No connection is opened,
/// no Lazy is forced, no cache entry is replaced and credential values/canonical keys are never emitted.</summary>
public static class PreparationPoolDiagnostics
{
 public static PreparationPoolSnapshot Capture(string phase)
 {
  try
  {
   var field=typeof(TomasAI.IFM.Framework.Storage.Postgres.PostgresObjectDataRepositoryConnection).GetField("DataSources",BindingFlags.Static|BindingFlags.NonPublic)??throw new InvalidDataException("Owning cache field unavailable");
   var cache=(System.Collections.Concurrent.ConcurrentDictionary<string,Lazy<NpgsqlDataSource>>)field.GetValue(null)!;if(cache.Count>128)throw new InvalidDataException("Pool observation bound exceeded");
   var result=new List<PreparationPoolIdentity>();foreach(var item in cache.Values.ToArray())if(item.IsValueCreated)result.Add(Describe(item.Value));
   return new(phase,cache.Count,result.Count,result.ToArray(),null);
  }catch(Exception e)when(e is not OutOfMemoryException and not StackOverflowException){return new(phase,0,0,[],e.GetType().Name);}
 }
 public static PreparationPoolIdentity Describe(NpgsqlDataSource actual)
 {
  var b=new NpgsqlConnectionStringBuilder(actual.ConnectionString);var options=b.Options??"";if(options.Length>1024||new[]{"password","secret","token","pwd"}.Any(s=>options.Contains(s,StringComparison.OrdinalIgnoreCase)))options="[RedactedNonstandardOptions]";
  return new(RuntimeHelpers.GetHashCode(actual).ToString("x8"),actual.GetType().FullName??actual.GetType().Name,b.Host??"",b.Port,b.Database??"",b.Username??"",b.Pooling,b.MinPoolSize,b.MaxPoolSize,b.Timeout,b.CommandTimeout,b.SearchPath??"",b.ApplicationName??"",options);
 }
}
