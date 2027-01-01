using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Identity;
namespace IFM.Qualification.EsDailyLiveSource;
/// <summary>Cold reads over normal storage/query owners. No transport, supervisor, actor or hosted worker.</summary>
public static partial class LiveReadOnlyPreparationSources
{
 public const string ConnectionEnvironmentKey="IN04:PostgresConnectionStringEnvironmentVariable";
 public static IServiceCollection Create(IConfiguration config,TimeProvider clock,IMarketSessionCalendar calendar)
 {
  var name=config[ConnectionEnvironmentKey];if(string.IsNullOrWhiteSpace(name))throw new InvalidDataException("IN04.LIVE.READONLY_CONNECTION_ENVIRONMENT_NAME_REQUIRED");
  var dsn=Environment.GetEnvironmentVariable(name);if(string.IsNullOrWhiteSpace(dsn))throw new InvalidDataException("IN04.LIVE.READONLY_CONNECTION_UNAVAILABLE");
  var bindings=LivePreparationBindings.ReadSources(config);var collection=Create(bindings.Settings,config,clock,calendar);collection.AddSingleton(bindings.Expectations);return collection;
 }
 public static DbConnectionSettings ReadOnlySettings(IDbConnectionSettings actual,int timeout=30)
 {
  if(timeout is<1 or>120)throw new InvalidDataException("IN04.LIVE.READONLY_QUERY_BOUND_INVALID");
  var result=new DbConnectionSettings();foreach(var name in new[]{"ConfigurationDbConnection","SecuritiesDbConnection","EventSourceActorDbConnection","ReferenceDbConnection","MarketDataDbConnection"}){
   var original=actual[name];if(original is not{ProviderName:"System.Data.Postgres"})throw new InvalidDataException("IN04.LIVE.READONLY_POSTGRES_REQUIRED");
   var b=new NpgsqlConnectionStringBuilder(original.ConnectionString){ApplicationName="IFM.IN04.ColdReadOnly.v2",CommandTimeout=timeout,IncludeErrorDetail=false};if(!string.IsNullOrWhiteSpace(b.Options))throw new InvalidDataException("IN04.LIVE.READONLY_AMBIGUOUS_SESSION_OPTIONS");
   b.Options="-c default_transaction_read_only=on";result.Add(name,b.ConnectionString,"System.Data.Postgres");
  }return result;
 }
 sealed class DeniedSequenceAllocation:ISequenceIdGenerator
 {public ValueTask<long> GetSequenceIdAsync(SequenceName name,CancellationToken token=default)=>throw new NotSupportedException("IN04.LIVE.SEQUENCE_ALLOCATION_FORBIDDEN");public ValueTask<long> GetHighWatermarkAsync(SequenceName name,CancellationToken token=default)=>throw new NotSupportedException("IN04.LIVE.SEQUENCE_QUERY_NOT_ADMITTED");}
}
/// <summary>Enumerated cold query ports. Unlisted methods never fall back to transport or fake results.</summary>
public class LiveReadOnlyQueryProxy:DispatchProxy
{
 Func<MethodInfo,object?[]?,object?>? route;
 public static T Create<T>(Func<MethodInfo,object?[]?,object?> route)where T:class{var value=DispatchProxy.Create<T,LiveReadOnlyQueryProxy>();((LiveReadOnlyQueryProxy)(object)value).route=route;return value;}
 protected override object? Invoke(MethodInfo? method,object?[]? args)=>route!(method??throw new NotSupportedException("IN04.LIVE.QUERY_METHOD_REQUIRED"),args);
}

