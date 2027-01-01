using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class RuntimePrivatePostgresFactAttribute:FactAttribute {public RuntimePrivatePostgresFactAttribute(){if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_SNAPSHOT_RUNTIME_TEST_CONNECTION")))Skip="Explicit owned private runtime database required.";}}
public sealed class PrivateStorageQualificationTests
{
 [RuntimePrivatePostgresFact]public async Task ActualSourceOwnerChecksServerCapAndObserverReadOnlyBounds()
 {
  var raw=Environment.GetEnvironmentVariable("IFM_SNAPSHOT_RUNTIME_TEST_CONNECTION")!;var connection=new NpgsqlConnectionStringBuilder(raw);
  if(connection.Host!="127.0.0.1"||!System.Text.RegularExpressions.Regex.IsMatch(connection.Database!,"^ifm_snapshot_run_[0-9a-f]{32}$")||!System.Text.RegularExpressions.Regex.IsMatch(connection.Username!,"^ifm_snapshot_role_[0-9a-f]{32}$"))throw new InvalidDataException("Owned runtime private SQL guard");
  var prior=new Dictionary<string,string?>();var secrets=JsonSerializer.Serialize(new{userid=connection.Username,password=connection.Password});var principal=connection.Username;connection.Remove("Username");connection.Remove("Password");
  try{
   foreach(var pair in new Dictionary<string,string>{["DOTNET_ENVIRONMENT"]="Test",["ASPNETCORE_ENVIRONMENT"]="Test",["POSTGRES_TEST_KEY"]=secrets}){prior[pair.Key]=Environment.GetEnvironmentVariable(pair.Key);Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
   using var f=new ProfileBindingTests.Fixture(databaseConnections:4);var binding=f.Bind();using var owner=SnapshotRuntimeProfiles.CreateOwner(binding,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('a',64),DateTimeOffset.UtcNow,binding.Resources),_=>{});
   var source=new SnapshotSourceOwnedStorage(binding,owner,connection.ConnectionString,principal!);
   await Assert.ThrowsAsync<InvalidOperationException>(()=>source.Transactions.ExecuteOnceAsync((tx,ct)=>tx.ExecuteAsync("SELECT 1",[],ct)));
   var identity=await source.Transactions.VerifyAsync();Assert.Equal(4,identity.ConnectionLimit);Assert.False(identity.Superuser);Assert.Equal(connection.Database,identity.Database);
   await source.Transactions.ExecuteOnceAsync((tx,ct)=>tx.ExecuteAsync("CREATE TABLE snapshot_runtime_probe(id integer PRIMARY KEY); INSERT INTO snapshot_runtime_probe VALUES(1)",[],ct));
   var observer=new SnapshotOwnedObserver(source.Transactions,owner);var first=await observer.ReadAsync(1,async(tx,limit,ct)=>await tx.ScalarAsync("SELECT count(*) FROM snapshot_runtime_probe",[],ct));Assert.Equal("ObservedReadOnly",first.Disposition);Assert.NotNull(first.Utf8);
   var skipped=await observer.ReadAsync(1,(_,_,_)=>throw new InvalidOperationException("Skipped poll must not touch database"));Assert.Equal("SkippedCadenceOrInFlight",skipped.Disposition);
   Assert.Equal("on",await source.Transactions.ExecuteReadOnlySnapshotAsync((tx,ct)=>tx.ScalarAsync("SHOW transaction_read_only",[],ct)));
   // A physical SQL fault closes admission immediately; that cancellation can win
   // the observation race against the underlying PostgreSQL exception.
   await Assert.ThrowsAnyAsync<Exception>(()=>source.Transactions.ExecuteReadOnlySnapshotAsync((tx,ct)=>tx.ExecuteAsync("INSERT INTO snapshot_runtime_probe VALUES(2)",[],ct)));
   Assert.Equal("SUPERVISION.PHYSICAL_EFFECT_FAILED",owner.Snapshot().Failure?.Code);
   await using(var independent=new NpgsqlConnection(raw)){await independent.OpenAsync();await using var count=new NpgsqlCommand("SELECT count(*) FROM snapshot_runtime_probe",independent);Assert.Equal(1L,await count.ExecuteScalarAsync());}
   // Include the source owner's physically retained pooled connection in the
   // server cap. Do not clear unrelated pools to create an artificial empty server.
   var open=new List<NpgsqlConnection>();bool deniedByServer=false;
   try{for(int i=0;i<5;i++){var c=new NpgsqlConnection(raw);try{await c.OpenAsync();open.Add(c);}catch(PostgresException error)when(error.SqlState==PostgresErrorCodes.TooManyConnections){await c.DisposeAsync();deniedByServer=true;break;}}
    Assert.True(deniedByServer);Assert.InRange(open.Count,1,4);
    await using var count=new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE usename=current_user",open[0]);Assert.Equal(4L,await count.ExecuteScalarAsync());
   }finally{foreach(var c in open)await c.DisposeAsync();}
   Assert.Equal((0,0),source.Transactions.Active);
  }finally{foreach(var pair in prior)Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
 }
}
