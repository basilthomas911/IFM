using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LiveReadOnlySessionStatus(string ConnectionName,string DefaultTransactionReadOnly,string TransactionReadOnly){public string? Database{get;init;}public uint? DatabaseOid{get;init;}}
public static partial class LiveReadOnlyPreparationSources
{
 /// <summary>Actual PostgreSQL proof before owner reads, through normal credential/pool resolution. No DSN is returned.</summary>
 public static async Task<ImmutableArray<LiveReadOnlySessionStatus>> VerifyReadOnlySessionsAsync(IServiceCollection collection,CancellationToken token=default)
 {
  using var services=collection.BuildServiceProvider();var settings=services.GetRequiredService<IDbConnectionSettings>();var result=ImmutableArray.CreateBuilder<LiveReadOnlySessionStatus>(5);var expected=services.GetService<LiveSourceDatabaseExpectations>();
  foreach(var name in new[]{"ConfigurationDbConnection","SecuritiesDbConnection","EventSourceActorDbConnection","ReferenceDbConnection","MarketDataDbConnection"}){
   token.ThrowIfCancellationRequested();var setting=settings[name];if(setting is not{ProviderName:"System.Data.Postgres"})throw new InvalidDataException("IN04.LIVE.READONLY_POSTGRES_REQUIRED");
   await using var connection=ObjectDataRepositoryConnection.Create(setting.ProviderName).As<NpgsqlConnection>(setting.ConnectionString);await connection.OpenAsync(token).ConfigureAwait(false);
   await using var command=new NpgsqlCommand("SELECT current_setting('default_transaction_read_only'),current_setting('transaction_read_only'),current_database(),(SELECT oid FROM pg_database WHERE datname=current_database())",connection);command.CommandTimeout=new NpgsqlConnectionStringBuilder(setting.ConnectionString).CommandTimeout;
   await using var reader=await command.ExecuteReaderAsync(token).ConfigureAwait(false);if(!await reader.ReadAsync(token).ConfigureAwait(false))throw new InvalidDataException("IN04.LIVE.READONLY_SESSION_STATUS_MISSING");
   var defaults=reader.GetString(0);var transaction=reader.GetString(1);if(defaults!="on"||transaction!="on")throw new InvalidDataException("IN04.LIVE.READONLY_SESSION_NOT_ENFORCED: "+name);var database=reader.GetString(2);var oid=reader.GetFieldValue<uint>(3);if(expected?.Connections.TryGetValue(name,out var identity)==true&&(database!=identity.Database||identity.DatabaseOid is{} desired&&oid!=desired))throw new InvalidDataException("LIVE.SOURCE_DATABASE_IDENTITY_CHANGED: "+name);result.Add(new(name,defaults,transaction){Database=database,DatabaseOid=oid});
  }return result.MoveToImmutable();
 }
}

