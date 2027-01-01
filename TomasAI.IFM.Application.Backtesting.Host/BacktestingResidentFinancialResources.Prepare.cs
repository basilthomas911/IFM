using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.Control;

internal sealed partial class BacktestingResidentFinancialResources
{
 public async ValueTask<Dictionary<string,string?>> PrepareAsync(BacktestingResidentRunContext run,CancellationToken token)
 {
  if(!initialized||setup is null||run.RunId==Guid.Empty)throw new InvalidOperationException("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED");
  await serial.WaitAsync(token).ConfigureAwait(false);try{
   var name="ifm_ram_"+run.RunId.ToString("N");var directory=Path.Combine(profile.PrivateRoot,run.RunId.ToString("N"));
   if(Directory.Exists(directory))throw new InvalidDataException("BACKTEST.RESOURCES.FRESH_RUN_NAMESPACE_REQUIRED");
   EnsurePrivateDirectory(directory);await RequireOwnedInfrastructureAsync(token).ConfigureAwait(false);
   var password=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
   WriteImmutable(Path.Combine(directory,"resource-intent.json"),new{run.RunId,run.Generation,Database=name,NatsAccount=name,RuntimePrincipal=profile.RuntimePrincipal,HostMarker,FinancialEffects=false});
   await using(var db=Admin()){await db.OpenAsync(token).ConfigureAwait(false);
    if(financialSeed is not null)await RequireSeedDatabaseAsync(financialSeed,true,token).ConfigureAwait(false);
    var template=financialSeed is null?"template0":Quote(financialSeed.Database);
    await ExecuteAsync(db,$"CREATE DATABASE {Quote(name)} OWNER {Quote(profile.RuntimePrincipal)} TEMPLATE {template}",token).ConfigureAwait(false);
    await ExecuteAsync(db,$"COMMENT ON DATABASE {Quote(name)} IS {Literal(HostMarker+"|"+run.RunId.ToString("N"))}",token).ConfigureAwait(false);
   }
   var old=await File.ReadAllTextAsync(profile.NatsConfigurationPath,token).ConfigureAwait(false);
   var candidate=AppendNatsAccount(old,name,password);
   WritePrivateText(Path.Combine(directory,"nats-before-private.conf"),old);
   WritePrivateText(Path.Combine(directory,"nats-candidate-private.conf"),candidate);
   // Validate the private candidate via stdin. Existing live configuration and server are untouched on rejection.
   await DockerAsync(["exec","-i",profile.NatsContainerId,"nats-server","-t","-c","/dev/stdin"],token,candidate).ConfigureAwait(false);
   if(Hash(profile.NatsConfigurationPath)!=expectedNatsHash)throw new InvalidDataException("BACKTEST.RESOURCES.INFRASTRUCTURE_PIN_CHANGED");
   WriteImmutable(Path.Combine(directory,"runtime-private.json"),new{NatsUsername=name,NatsPassword=password,PostgresPrincipal=profile.RuntimePrincipal});
   await File.WriteAllTextAsync(profile.NatsConfigurationPath,candidate,new UTF8Encoding(false),token).ConfigureAwait(false);
   expectedNatsHash=Hash(profile.NatsConfigurationPath);
   await DockerAsync(["kill","--signal","HUP",profile.NatsContainerId],token).ConfigureAwait(false);
   await RequireOwnedInfrastructureAsync(token).ConfigureAwait(false);
   await AuthenticateRunAsync(name,password,token).ConfigureAwait(false);
   SaveOwnedNatsRevision();
   WriteImmutable(Path.Combine(directory,"resource-prepared.json"),new{run.RunId,run.Generation,Database=name,RuntimePrincipal=profile.RuntimePrincipal,NatsAccount=name,NatsConfigurationSha256=expectedNatsHash,profile.NatsServerId,NoPriorRunTradingStateReused=true,CopiedCleanFinancialSeed=financialSeed is not null,SeedConfigurationId=financialSeed?.Receipt.ConfigurationId,FinancialSetupKey=financialSeed?.SetupKey});
   var values=setup.Configuration(run.RunId);values["Nats:Username"]=name;values["Nats:Password"]=password;return values;
  }finally{serial.Release();}
 }
}
