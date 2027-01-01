using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Shared.Storage;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>Immutable settings shared by the actual source store and projection transaction; no ambient DLL/settings fallback.</summary>
public sealed class SnapshotSourceOwnedStorage
{
 public IDbConnectionSettings Settings{get;}
 public SnapshotBoundPostgres Transactions{get;}
 public SnapshotSourceOwnedStorage(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,string credentialFreeBaseDsn,string expectedPrincipal):this(binding,owner,credentialFreeBaseDsn,expectedPrincipal,null){}
 public SnapshotSourceOwnedStorage(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,string credentialFreeBaseDsn,RuntimeBindingRequest request):this(binding,owner,credentialFreeBaseDsn,request.Validate().RuntimePrincipal,request){}
 SnapshotSourceOwnedStorage(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,string credentialFreeBaseDsn,string expectedPrincipal,RuntimeBindingRequest? request)
 {
  SnapshotRuntimeProfiles.RequireRuntimeReadiness(binding);
  if(!binding.Manifest.Recipe.RequiresPostgres||owner.Profile.Sha256!=binding.Resources.Sha256)throw new InvalidDataException("SNAPSHOT.STORAGE.PROFILE_OWNER");
  var parsed=new NpgsqlConnectionStringBuilder(credentialFreeBaseDsn);
  if(parsed.Host is not("127.0.0.1" or "::1" or "localhost")||!string.IsNullOrEmpty(parsed.Username)||!string.IsNullOrEmpty(parsed.Password)||parsed.Options?.Length>0||parsed.SearchPath?.Length>0)throw new InvalidDataException("SNAPSHOT.STORAGE.BASE_DSN_OR_ENDPOINT");
  if(request is not null){var targets=request.Validate();if(parsed.Database!=targets.PostgresDatabase||!parsed.Host.Equals(request.PostgresHost,StringComparison.OrdinalIgnoreCase)||parsed.Port!=request.PostgresPort)throw new InvalidDataException("SNAPSHOT.STORAGE.DERIVED_ENDPOINT_CHANGED");}
  parsed.MinPoolSize=0;parsed.MaxPoolSize=owner.Profile.DatabaseConnections;parsed.Pooling=true;parsed.ApplicationName="IFM.Snapshot.SourceOwned";parsed.Timeout=Math.Min(owner.Profile.IoSeconds,30);parsed.CommandTimeout=owner.Profile.IoSeconds;
  Settings=new ImmutableSettings(parsed.ConnectionString);
  var actual=new PostgresEventTransaction(Settings,defaultQueryTimeout:new(TimeSpan.FromSeconds(owner.Profile.IoSeconds)));
  Transactions=request is null?new(actual,owner,parsed.Database!,expectedPrincipal):new(actual,owner,request);
 }
 sealed class ImmutableSettings(string dsn):IDbConnectionSettings
 {
  public IDbConnectionSetting this[string name]=>name is EventSourceActorDbContext.EventSourceActorDbConnection or PortfolioDbContext.PortfolioDbConnection?new DbConnectionSetting(name,dsn,"System.Data.Postgres"):null!;
  public int Count=>2;
  public IDbConnectionSettings Add(string name,string connectionString,string providerName)=>throw new InvalidOperationException("SNAPSHOT.STORAGE.SETTINGS_IMMUTABLE");
 }
}
