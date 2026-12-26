using System.Text.Json;
using Npgsql;
/// <summary>Process-scoped ordinary credential-selector binding. Never weakens the normal resolver,
/// never puts credentials into storage connection settings, and restores the inherited environment.</summary>
public sealed class RawTickCredentialLease:IDisposable
{
 static readonly SemaphoreSlim single=new(1,1);readonly Dictionary<string,string?> prior=[];bool active;
 public string CredentialFreeConnectionString{get;}
 public RawTickCredentialLease(string ownedConnection)
 {
  var value=new NpgsqlConnectionStringBuilder(ownedConnection);
  if(value.Host!="127.0.0.1"||value.Port!=15432||string.IsNullOrWhiteSpace(value.Database)||string.IsNullOrWhiteSpace(value.Username)||string.IsNullOrWhiteSpace(value.Password))throw new InvalidDataException("RAW_TICK_PROBE.SCOPED_PRIVATE_CREDENTIAL_REQUIRED");
  single.Wait();active=true;try{
   Set("DOTNET_ENVIRONMENT","Backtesting");Set("ASPNETCORE_ENVIRONMENT","Backtesting");Set("POSTGRES_BACKTEST_KEY",JsonSerializer.Serialize(new{userid=value.Username,password=value.Password}));
   value.Remove("Username");value.Remove("Password");CredentialFreeConnectionString=value.ConnectionString;
  }catch{Dispose();throw;}
 }
 void Set(string name,string value){prior.Add(name,Environment.GetEnvironmentVariable(name));Environment.SetEnvironmentVariable(name,value);}
 public void Dispose(){if(!active)return;foreach(var p in prior)Environment.SetEnvironmentVariable(p.Key,p.Value);prior.Clear();active=false;single.Release();}
}
