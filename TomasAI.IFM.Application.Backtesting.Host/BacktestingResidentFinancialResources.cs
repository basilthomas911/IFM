using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Host-owned cold resources; no strategy, capital, broker or financial commands.
/// A stable non-admin PostgreSQL role owns fresh financial databases. The resident opt-in
/// shares application NATS resources; legacy qualification retains per-Run NATS accounts.</summary>
internal sealed partial class BacktestingResidentFinancialResources
{
 internal sealed record Profile(string HostId,string PrivateRoot,string RuntimePrincipal,string RuntimeCredentialsPath,
  string AdministratorCredentialsPath,string DockerExecutablePath,string DockerExecutableSha256,
  string PostgresContainerName,string PostgresContainerId,string NatsContainerName,string NatsContainerId,
  string NatsConfigurationPath,string NatsConfigurationSha256,string NatsServerId);
 readonly Profile profile;readonly string runtimePassword,administrator,administratorPassword;
 readonly SemaphoreSlim serial=new(1,1);string expectedNatsHash;bool initialized;
 BacktestingPreparedFinancialHostSetup? setup;
 BacktestingResidentFinancialResources(Profile p,string runtimePassword,string administrator,string administratorPassword)
 {profile=p;this.runtimePassword=runtimePassword;this.administrator=administrator;this.administratorPassword=administratorPassword;expectedNatsHash=p.NatsConfigurationSha256;}
 public static BacktestingResidentFinancialResources FromFile(string path)
 {
  if(!Path.IsPathFullyQualified(path))throw new InvalidDataException("BACKTEST.RESOURCES.PRIVATE_PROFILE_REQUIRED");
  path=Path.GetFullPath(path);var p=Read<Profile>(path);var parent=Path.GetDirectoryName(path)!;
  static bool Hex(string? v)=>v is{Length:64}&&v.All(char.IsAsciiHexDigitLower);
  static bool Identifier(string? v)=>v is{Length:>0 and <=63}&&v.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
  if(string.IsNullOrWhiteSpace(p.HostId)||!Identifier(p.RuntimePrincipal)||!p.RuntimePrincipal.StartsWith("ifm_bt_",StringComparison.Ordinal)||
   !Hex(p.DockerExecutableSha256)||!Hex(p.PostgresContainerId)||!Hex(p.NatsContainerId)||!Hex(p.NatsConfigurationSha256)||
   !Path.IsPathFullyQualified(p.PrivateRoot)||!Path.GetFullPath(p.PrivateRoot).StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
   !Path.IsPathFullyQualified(p.DockerExecutablePath)||!Path.IsPathFullyQualified(p.NatsConfigurationPath)||
   !Path.IsPathFullyQualified(p.RuntimeCredentialsPath)||!Path.IsPathFullyQualified(p.AdministratorCredentialsPath)||
   string.IsNullOrWhiteSpace(p.NatsServerId)||string.IsNullOrWhiteSpace(p.PostgresContainerName)||string.IsNullOrWhiteSpace(p.NatsContainerName)||
   Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")!="Backtesting"||Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")!="Backtesting")
   throw new InvalidDataException("BACKTEST.RESOURCES.EXPLICIT_PRIVATE_PROFILE_REQUIRED");
  var runtime=Credentials(p.RuntimeCredentialsPath);var admin=Credentials(p.AdministratorCredentialsPath);
  if(runtime.User!=p.RuntimePrincipal||runtime.User==admin.User||!Identifier(admin.User))throw new InvalidDataException("BACKTEST.RESOURCES.SEPARATE_RUNTIME_IDENTITY_REQUIRED");
  EnsurePrivateDirectory(p.PrivateRoot);
  Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY",JsonSerializer.Serialize(new{UserId=runtime.User,Password=runtime.Password}));
  return new(p,runtime.Password,admin.User,admin.Password);
 }
 public void BindSetup(BacktestingPreparedFinancialHostSetup value)
 {
  value.Validate();var c=value.Configuration(Guid.NewGuid());var db=new NpgsqlConnectionStringBuilder(c["Storage:PostgresConnection"]);
  if(db.Host!="127.0.0.1"||db.Port!=64082||c.GetValueOrDefault("IFM_TEST_NATS_URL")!="nats://127.0.0.1:14223")throw new InvalidDataException("BACKTEST.RESOURCES.SELECTED_ENDPOINT_PROFILE_REQUIRED");
  if(Interlocked.CompareExchange(ref setup,value,null)is not null)throw new InvalidOperationException("BACKTEST.RESOURCES.SETUP_ALREADY_BOUND");
 }
 public async Task InitializeAsync(CancellationToken token)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);try{if(initialized)return;
   LoadOwnedNatsRevision();
   await RequireOwnedInfrastructureAsync(token).ConfigureAwait(false);
   await using var db=Admin();await db.OpenAsync(token).ConfigureAwait(false);var role=Quote(profile.RuntimePrincipal);
   await using(var q=new NpgsqlCommand("SELECT json_build_object('marker',shobj_description(oid,'pg_authid'),'unsafe',rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls,'login',rolcanlogin)::text FROM pg_roles WHERE rolname=$1",db)){
    q.Parameters.AddWithValue(profile.RuntimePrincipal);var prior=await q.ExecuteScalarAsync(token).ConfigureAwait(false);
    if(prior is string existing){using var d=JsonDocument.Parse(existing);var r=d.RootElement;if(r.GetProperty("marker").GetString()!=HostMarker||r.GetProperty("unsafe").GetBoolean()||!r.GetProperty("login").GetBoolean())throw new InvalidDataException("BACKTEST.RESOURCES.FOREIGN_OR_PRIVILEGED_RUNTIME_ROLE");}
    else await ExecuteAsync(db,$"BEGIN; CREATE ROLE {role} LOGIN PASSWORD {Literal(runtimePassword)} NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS CONNECTION LIMIT 32; COMMENT ON ROLE {role} IS {Literal(HostMarker)}; COMMIT",token).ConfigureAwait(false);
   }
   await using var runtime=new NpgsqlConnection(new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=64082,Database="postgres",Username=profile.RuntimePrincipal,Password=runtimePassword,Pooling=false,Timeout=5}.ConnectionString);
   await runtime.OpenAsync(token).ConfigureAwait(false);initialized=true;
  }finally{serial.Release();}
 }
 string HostMarker=>"IFM.Backtesting.ResidentHost.v1|"+profile.HostId+"|"+Path.GetFullPath(profile.PrivateRoot);
 NpgsqlConnection Admin()=>new(new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=64082,Database="postgres",Username=administrator,Password=administratorPassword,Pooling=false,Timeout=5,CommandTimeout=15}.ConnectionString);
}
