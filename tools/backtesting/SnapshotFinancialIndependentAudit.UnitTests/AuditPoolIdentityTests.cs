using System.Reflection;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Storage;
public sealed class AuditPoolIdentityTests
{
 [Fact]public async Task Schema_settings_match_genuine_transaction_normalization_without_weakening_pool_limit()
 {
  var connection=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="controlled_no_db",MaxPoolSize=4,MinPoolSize=0};var prior=connection.ConnectionString;
  AuditProbePoolPolicy.Normalize(connection);
  var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,connection.ConnectionString,"System.Data.Postgres");
  var method=typeof(PostgresEventTransaction).GetMethod("ResolveConnectionString",BindingFlags.Static|BindingFlags.NonPublic)!;
  var actual=(string)method.Invoke(null,[settings,new PostgresQueryTimeout(TimeSpan.FromSeconds(5))])!;
  await using var appender=new SequentialEventLogAppender(connection.ConnectionString,false);var appendConnection=(string)typeof(SequentialEventLogAppender).GetField("_connectionString",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(appender)!;
  Assert.Equal(actual,appendConnection);
  Assert.NotEqual(prior,actual);Assert.Equal(connection.ConnectionString,actual);Assert.Equal(4,connection.MaxPoolSize);Assert.Equal(5,connection.CommandTimeout);Assert.Equal(16,connection.MaxAutoPrepare);Assert.Equal(2,connection.AutoPrepareMinUsages);
 }
}

