using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotControllerProbe;
internal sealed partial class PrivateControllerEnvironment
{
 CaseOwnedResourceBackend CreateBackend()
 {
  var dump=Path.Combine(Path.GetDirectoryName(Text("ExecutablePath"))!,"pg_dump.exe");var restore=Path.Combine(Path.GetDirectoryName(dump)!,"pg_restore.exe");
  var cleanup=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,Lease.Epoch,Inventory.Sha256,Inventory.Sha256),[new CaseAccessRule("owned-file","read",root,true)]),()=>Store.RequireCurrent(Lease));
  var options=new CaseResourceBackendOptions{
   PostgresAdministratorConnectionString=administrator.ConnectionString,ExpectedPostgresSystemIdentifier=Text("PostgresSystemIdentifier"),PrivateInfrastructureRoot=root,
   ExpectedPostgresDataDirectory=Text("DataDirectory"),InfrastructureMarkerPath=Text("InfrastructureMarkerPath"),InfrastructureMarkerSha256=Text("InfrastructureMarkerSha256"),PostgresHbaFile=Text("PostgresHbaFile"),InitialPostgresHbaSha256=Text("PostgresHbaSha256"),
   PostgresDumpExecutable=dump,PostgresDumpExecutableSha256=Pin(dump).Sha256,PostgresRestoreExecutable=restore,PostgresRestoreExecutableSha256=Pin(restore).Sha256,
   ConsoleSignalExecutable=Path.Combine(root,"CONSOLE_SIGNAL_NOT_SELECTED.exe"),ConsoleSignalExecutableSha256="",ConsoleSignalClosedDependencies=[],NatsExecutable=Path.Combine(root,"NATS_NOT_SELECTED.exe"),NatsExecutableSha256="",
   AuthorizeInfrastructureCleanupAccess=cleanup.Require,AuthorizeAccess=RequireAccess,
   ResourcesForPlan=p=>{var b=profileOwners[(p.Attempt.RunId,p.Attempt.Generation)].Require(p.Attempt.RunId,p.Attempt.Generation,p.Attempt.SubmittedRequestSha256);return new(1,b.Manifest.ProfileId,b.ManifestSha256,b.Manifest.Recipe.RequiresNats);},
   RuntimeConnectionLimitForPlan=p=>profileOwners[(p.Attempt.RunId,p.Attempt.Generation)].Require(p.Attempt.RunId,p.Attempt.Generation,p.Attempt.SubmittedRequestSha256).Resources.DatabaseConnections,
   PostgresProcessIdentity=new(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256")),
   SuperviseInfrastructureProcess=_=>throw new InvalidDataException("SNAPSHOT.CONTROLLER.NATS_NOT_SELECTED"),PhysicalTimeout=TimeSpan.FromSeconds(binding.Resources.IoSeconds)
  };
  return new(new CaseResourceReservations(reservationsRoot,new CaseResourceAuthority(Store,Lease,profile)),new CaseResourceAuthority(Store,Lease,profile),options);
 }
 void RequireAccess(string capability,string destination,string mode)
 {
  var scope=currentAccess.Value??throw new InvalidDataException("SNAPSHOT.CONTROLLER.ACCESS_SCOPE_REQUIRED");
  access[(scope.Plan.Attempt.RunId,scope.Plan.Attempt.Generation)].Require(capability,destination,mode);
 }
 IDisposable Enter(CaseResourcePlan plan,string kind)
 {
  var previous=currentAccess.Value;currentAccess.Value=(plan,kind);return new Scope(()=>currentAccess.Value=previous);
 }
 sealed class Scope(Action release):IDisposable{Action? release=release;public void Dispose()=>Interlocked.Exchange(ref release,null)?.Invoke();}
 void AddAccess(CaseResourcePlan plan)
 {
  var target=plan.Validate();var rules=new List<CaseAccessRule>();
  foreach(var mode in new[]{"read","write","provision","retire","observe"})rules.Add(new("owned-file",mode,root,true));
  foreach(var destination in new[]{"postgres",target.PostgresDatabase,target.RuntimePrincipal})foreach(var mode in new[]{"read","write","connect"})rules.Add(new("postgres-admin",mode,$"postgres://127.0.0.1:15432/{destination}/{Text("Administrator")}"));
  foreach(var destination in new[]{"postgres",target.PostgresDatabase})foreach(var mode in new[]{"read","connect"})rules.Add(new("postgres-runtime",mode,$"postgres://127.0.0.1:15432/{destination}/{target.RuntimePrincipal}"));
  foreach(var path in new[]{"pg_dump.exe","pg_restore.exe"}.Select(n=>Path.Combine(Path.GetDirectoryName(Text("ExecutablePath"))!,n)))foreach(var mode in new[]{"read","provision"})rules.Add(new("postgres-dump",mode,path));
  access.Add((plan.Attempt.RunId,plan.Attempt.Generation),new(new(1,new(plan.Attempt.RunId,plan.Attempt.Generation,Lease.Epoch,plan.Attempt.SubmittedRequestSha256,plan.Attempt.ResolvedCaseSha256),rules.ToArray()),()=>{
   var scope=currentAccess.Value??throw new InvalidDataException("SNAPSHOT.CONTROLLER.ACCESS_SCOPE_REQUIRED");
   if(scope.Plan.Attempt.RunId!=plan.Attempt.RunId||scope.Plan.Attempt.Generation!=plan.Attempt.Generation)throw new InvalidDataException("SNAPSHOT.CONTROLLER.ACCESS_SUBJECT");new ControllerEffectFence(Store,Lease).Require(scope.Plan.Attempt,scope.Kind);
  }));
 }
}
