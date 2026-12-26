using System.Reflection;
using System.Text.Json;
using System.Collections;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.Storage;
[assembly:Xunit.CollectionBehavior(DisableTestParallelization=true)]
public sealed class PoolTests
{
 static NormalAuditPrivateBindings Bindings()
 {
  var h=new string('a',64);var run=Guid.NewGuid();var r=new RuntimeBindingRequest(run,1,h,Guid.NewGuid().ToString("N"),Path.GetFullPath(Path.Combine(Path.GetTempPath(),"native-pool-"+Guid.NewGuid().ToString("N"))),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-runtime","nats-runtime","component-only");var t=r.Validate();
  var claim=new CaseResourceClaim(2,run,1,h,h,r.InfrastructureInstance,h,t.NamespaceKey,t.PostgresDatabase,t.RuntimePrincipal,t.NatsAccount,t.MutableDirectory,"NotSelected.FileReplay",Guid.NewGuid(),1,Guid.NewGuid());
  var nats=new CaseOwnedNatsIdentity(1,1,"controlled.exe",h,"owned-server","controlled.conf",h);
  var receipt=new CaseResourceBackendReceipt(2,claim,"1234567890",t.PostgresDatabase,t.RuntimePrincipal,t.NatsAccount,nats,"unused-private-file","unused-metadata",[]);
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json")))root=root.Parent;var raw=File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json"));var profile=SupervisionProfile.Read(raw,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(raw)));
  return new(r,receipt,profile,"Development",name=>name switch{"DOTNET_ENVIRONMENT" or "ASPNETCORE_ENVIRONMENT"=>"Development","POSTGRES_DEV_KEY"=>JsonSerializer.Serialize(new{userid=t.RuntimePrincipal,password=new string('b',64)}),"NATS_NORMAL_AUDIT_KEY"=>JsonSerializer.Serialize(new{userid=t.RuntimePrincipal,password=new string('c',64)}),_=>null});
 }
 static string TransactionString(IPostgresEventTransaction t)=>(string)t.GetType().GetField("connectionString",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(t)!;
 static IPostgresEventTransaction Checkpoint(EventSourceActorDbContext actor)
 {
  var lazy=actor.GetType().GetField("_aggregateCheckpointTransactions",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(actor)!;return (IPostgresEventTransaction)lazy.GetType().GetProperty("Value")!.GetValue(lazy)!;
 }
 [Fact]public void Genuine_normal_actor_checkpoint_default_exposes_previous_60_vs_120_connection_identity_split_without_IO()
 {
  var bindings=Bindings();var s=NativeJournalPoolBinding.CreateSettings(bindings);var name=EventSourceActorDbContext.EventSourceActorDbConnection;var old=new NpgsqlConnectionStringBuilder(s[name].ConnectionString){CommandTimeout=60};var settings=ApplicationStorageConnections.CreatePostgres(old.ConnectionString);
  var actor=new EventSourceActorDbContext(settings,Substitute.For<IDbContextFactory>(),NullLogger<DbProvider>.Instance);
  Assert.Equal(60,new NpgsqlConnectionStringBuilder(settings[name].ConnectionString).CommandTimeout);Assert.Equal(120,new NpgsqlConnectionStringBuilder(TransactionString(Checkpoint(actor))).CommandTimeout);
 }
 [Fact]public void All_twelve_repositories_verified_transaction_and_real_actor_checkpoint_share_one_exact_finite_source_DSN()
 {
  var bindings=Bindings();var settings=NativeJournalPoolBinding.CreateSettings(bindings);var name=EventSourceActorDbContext.EventSourceActorDbConnection;var repository=settings[name].ConnectionString;
  var actor=new EventSourceActorDbContext(settings,Substitute.For<IDbContextFactory>(),NullLogger<DbProvider>.Instance);
  var normal=new PostgresEventTransaction(settings,defaultQueryTimeout:PostgresQueryTimeout.Default);
  Assert.Equal(repository,TransactionString(normal));Assert.Equal(repository,TransactionString(Checkpoint(actor)));
  Assert.Equal(12,settings.Count);var b=new NpgsqlConnectionStringBuilder(repository);Assert.Equal(4,b.MaxPoolSize);Assert.Equal(0,b.MinPoolSize);Assert.True(b.Pooling);Assert.Equal(120,b.CommandTimeout);Assert.True(string.IsNullOrEmpty(b.Username));Assert.True(string.IsNullOrEmpty(b.Password));Assert.Equal(60,bindings.Resources.IoSeconds);
  Assert.Throws<InvalidOperationException>(()=>settings.Add("EventSourceActorDbConnection","Host=foreign","System.Data.Postgres"));
 }
 [Fact]public async Task Actual_repository_transaction_checkpoint_and_command_audit_create_only_one_cached_datasource_without_opening_socket()
 {
  var bindings=Bindings();var settings=NativeJournalPoolBinding.CreateSettings(bindings);var name=EventSourceActorDbContext.EventSourceActorDbConnection;var actor=new EventSourceActorDbContext(settings,Substitute.For<IDbContextFactory>(),NullLogger<DbProvider>.Instance);
  var lazy=actor.GetType().GetField("_commandAuditWriter",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(actor)!;var audit=lazy.GetType().GetProperty("Value")!.GetValue(lazy)!;
  var auditString=(string)audit.GetType().GetField("_connectionString",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(audit)!;
  var strings=new[]{settings[name].ConnectionString,TransactionString(new PostgresEventTransaction(settings,defaultQueryTimeout:PostgresQueryTimeout.Default)),TransactionString(Checkpoint(actor)),auditString};
  Assert.All(strings,s=>Assert.Equal(strings[0],s));
  var cache=(IDictionary)typeof(PostgresObjectDataRepositoryConnection).GetField("DataSources",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;var before=cache.Count;
  var names=new[]{"DOTNET_ENVIRONMENT","ASPNETCORE_ENVIRONMENT","POSTGRES_DEV_KEY"};var prior=names.ToDictionary(n=>n,Environment.GetEnvironmentVariable);
  try{
   Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT","Development");Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT","Development");Environment.SetEnvironmentVariable("POSTGRES_DEV_KEY",JsonSerializer.Serialize(new{userid=bindings.Provisioning.RuntimePrincipal,password=new string('b',64)}));
   foreach(var s in strings){using var connection=new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(s);Assert.Equal(System.Data.ConnectionState.Closed,connection.State);}
   Assert.Equal(before+1,cache.Count);
  }finally{
   foreach(var pair in prior)Environment.SetEnvironmentVariable(pair.Key,pair.Value);
   var db=bindings.Provisioning.PostgresDatabase;foreach(var key in cache.Keys.Cast<object>().Where(k=>k.ToString()!.Contains(db,StringComparison.Ordinal)).ToArray()){var value=cache[key]!;if(value.GetType().GetProperty("IsValueCreated")!.GetValue(value) is true)((IDisposable)value.GetType().GetProperty("Value")!.GetValue(value)!).Dispose();cache.Remove(key);}
   await ((IAsyncDisposable)audit).DisposeAsync();
  }
 }
 [Fact]public async Task Normal_SQL120_never_extends_original_physical_IO60_and_ignored_cancellation_stays_owned_until_join()
 {
  var b=Bindings();var time=new ManualPhysicalTime();var identity=AttemptBudgetIdentity.Create(Guid.NewGuid(),b.Request.RequestSha256,time.GetUtcNow(),b.Resources,time).BindRun(b.Request.RunId,b.Request.Generation);using var owner=new AttemptSupervisor(b.Resources,identity,_=>{},time);
  var completion=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);CancellationToken observed=default;var running=owner.RunIoAsync(token=>{observed=token;return completion.Task;});
  Assert.Equal(120,PostgresQueryTimeout.Default.CommandTimeoutSeconds);Assert.Equal(60,owner.Profile.IoSeconds);time.Advance(TimeSpan.FromSeconds(59));Assert.False(running.IsCompleted);time.Advance(TimeSpan.FromSeconds(1));
  var error=await Assert.ThrowsAsync<SupervisionException>(()=>running);Assert.Contains("SUPERVISION.IO_TIMEOUT",error.Message);Assert.True(observed.IsCancellationRequested);Assert.False(completion.Task.IsCompleted);Assert.Equal(1,owner.Snapshot().UnjoinedEffects);Assert.Equal(240,owner.Profile.TotalSeconds);Assert.Equal(60,owner.Profile.CleanupReserveSeconds);Assert.Equal(40,owner.Profile.CleanupSeconds);
  completion.SetResult(1);Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.Equal("SUPERVISION.IO_TIMEOUT",owner.Snapshot().Failure!.Code);
 }
 [Fact]public void Separately_constructed_wrapper_cannot_replace_actual_same_pool_factory_proof()
 {
  var b=Bindings();using var owner=new AttemptSupervisor(b.Resources,AttemptBudgetIdentity.Create(Guid.NewGuid(),b.Request.RequestSha256,DateTimeOffset.UtcNow,b.Resources).BindRun(b.Request.RunId,b.Request.Generation),_=>{});
  var other=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres(Substitute.For<IPostgresEventTransaction>(),owner,b.Request);
  Assert.Throws<InvalidDataException>(()=>NativeJournalPoolBinding.RequirePairedProof(other,b,owner));Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
}
