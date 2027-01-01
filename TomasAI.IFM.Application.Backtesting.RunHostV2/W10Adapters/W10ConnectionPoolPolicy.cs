using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.Storage;
namespace TomasAI.IFM.Application.Backtesting.RunHost;
public sealed record W10PoolSnapshot(int ProfileRoleConnectionLimit,int NormalPerDsnCapacity,int ChartPerDsnCapacity,int ObservedNormalDsnVariants,int ObservedChartDsnVariants,long FinalResolvedSettingsValidated)
{public string AggregateBoundAuthority=>"PostgreSQL runtime-role CONNECTION LIMIT; independent readback required";}
/// <summary>Per-DSN client caps and exact permitted normal variants. PostgreSQL role CONNECTION LIMIT supplies the aggregate cap; a client DSN cap cannot prove that limit.</summary>
public sealed class W10ConnectionPoolPolicy
{
 public const string NormalApplication="IFM.Backtesting.Normal",ChartApplication="IFM.Backtesting.ReadonlyCharts",ChartOptions="-c default_transaction_read_only=on -c statement_timeout=1500";
 readonly AttemptSupervisor owner;readonly object sync=new();string? normalKey,chartKey;readonly HashSet<string> normalVariants=new(StringComparer.Ordinal),chartVariants=new(StringComparer.Ordinal);long resolved;
 public int NormalCapacity{get;}public int ChartCapacity{get;}
 public W10ConnectionPoolPolicy(AttemptSupervisor supervisor)
 {owner=supervisor;ChartCapacity=supervisor.Profile.Chart.Connections;NormalCapacity=supervisor.Profile.DatabaseConnections-ChartCapacity;if(NormalCapacity<=0)Fail("SUPERVISION.POOL_RESERVE");}
 public IDbConnectionSettings WrapNormal(IDbConnectionSettings guardedSettings)=>new Settings(this,guardedSettings,null);
 public IDbConnectionSettings WrapCharts(IDbConnectionSettings guardedNormalSettings,IEnumerable<string> declaredNames)
 {var names=declaredNames.ToHashSet(StringComparer.Ordinal);if(names.Count is <1 or >16)Fail("SUPERVISION.CHART_SETTINGS_ROSTER");return new Settings(this,guardedNormalSettings,names);}
 string Build(string raw,bool chart)
 {
  owner.RequireAdmission();var value=new NpgsqlConnectionStringBuilder(raw);if(!chart&&!KnownNormalVariant(value))Fail("SUPERVISION.UNSUPPORTED_POSTGRES_VARIANT");
  value.MinPoolSize=0;value.MaxPoolSize=chart?ChartCapacity:NormalCapacity;value.ApplicationName=chart?ChartApplication:NormalApplication;
  if(chart){value.Options=ChartOptions;value.CommandTimeout=2;}
  var canonical=Canonical(value);Register(chart,PoolKey(canonical,chart));return canonical;
 }
 public void RequireResolvedConnectionString(string actualConnectionString)
 {
  owner.RequireAdmission();NpgsqlConnectionStringBuilder actual;try{actual=new(actualConnectionString);}catch{Fail("SUPERVISION.RESOLVED_POSTGRES_SETTINGS_INVALID");throw;}
  var chart=actual.ApplicationName==ChartApplication;
  if(!chart&&actual.ApplicationName!=NormalApplication||actual.MinPoolSize!=0||actual.MaxPoolSize!=(chart?ChartCapacity:NormalCapacity)||chart&&(!actual.Pooling||actual.Options!=ChartOptions||actual.CommandTimeout>2)||!chart&&!KnownNormalVariant(actual))Fail("SUPERVISION.RESOLVED_POSTGRES_POOL_LIMIT");
  var key=PoolKey(Canonical(actual),chart);lock(sync){var expected=chart?chartKey:normalKey;if(expected is null||expected!=key)Fail("SUPERVISION.RESOLVED_POSTGRES_POOL_NOT_BOUND");(chart?chartVariants:normalVariants).Add(Credentialless(Canonical(actual)));}
  Interlocked.Increment(ref resolved);
 }
 public W10PoolSnapshot Snapshot(){lock(sync)return new(owner.Profile.DatabaseConnections,NormalCapacity,ChartCapacity,normalVariants.Count,chartVariants.Count,Interlocked.Read(ref resolved));}
 void Register(bool chart,string key){lock(sync){if(chart){if(chartKey is not null&&chartKey!=key)Fail("SUPERVISION.MULTIPLE_POSTGRES_POOL_IDENTITIES");chartKey=key;}else{if(normalKey is not null&&normalKey!=key)Fail("SUPERVISION.MULTIPLE_POSTGRES_POOL_IDENTITIES");normalKey=key;}}}
 static bool KnownNormalVariant(NpgsqlConnectionStringBuilder value)=>value.CommandTimeout is 30 or 120&&(value.Pooling?value.KeepAlive==0:value.KeepAlive==1);
 static string Credentialless(string raw){var builder=new NpgsqlConnectionStringBuilder(raw);builder.Remove("Username");builder.Remove("Password");return Canonical(builder);}
 static string PoolKey(string raw,bool chart){var builder=new NpgsqlConnectionStringBuilder(Credentialless(raw));if(!chart){builder.Remove("Command Timeout");builder.Remove("Pooling");builder.Remove("Keepalive");}return Canonical(builder);}
 static string Canonical(NpgsqlConnectionStringBuilder value){var ordered=new NpgsqlConnectionStringBuilder();foreach(var key in value.Keys.Cast<string>().Order(StringComparer.OrdinalIgnoreCase))ordered[key]=value[key];return ordered.ConnectionString;}
 void Fail(string code){owner.FailResource(code);throw new SupervisionException(code);}
 sealed class Settings(W10ConnectionPoolPolicy policy,IDbConnectionSettings inner,HashSet<string>? chartNames):IDbConnectionSettings
 {
  public IDbConnectionSetting this[string name]
  {get{if(chartNames is not null&&!chartNames.Contains(name))policy.Fail("SUPERVISION.CHART_UNDECLARED_SETTING");var guarded=inner[name];if(guarded.ProviderName!="System.Data.Postgres")policy.Fail("SUPERVISION.POSTGRES_PROVIDER");return new Setting(guarded,policy,chartNames is not null);}}
  public int Count=>chartNames?.Count??inner.Count;
  public IDbConnectionSettings Add(string name,string connectionString,string providerName){if(chartNames is not null)policy.Fail("SUPERVISION.CHART_MUTABLE_SETTINGS_FORBIDDEN");return new Settings(policy,inner.Add(name,connectionString,providerName),null);}
 }
 sealed class Setting(IDbConnectionSetting guarded,W10ConnectionPoolPolicy policy,bool chart):IDbConnectionSetting
 {public string Name=>guarded.Name;public string ConnectionString=>policy.Build(guarded.ConnectionString,chart);public string ProviderName=>guarded.ProviderName;}
}
