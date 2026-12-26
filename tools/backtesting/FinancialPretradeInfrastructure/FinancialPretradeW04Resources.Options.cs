using Ifm.SnapshotNormalQualification;
using System.Text;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed partial class FinancialPretradeW04Resources
{
 CaseResourceBackendOptions CreateOptions()
 {
  var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=PostgresPort,Database="postgres",Username=Text("Administrator"),Password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128)),Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
  return new(){PostgresAdministratorConnectionString=admin.ConnectionString,ExpectedPostgresSystemIdentifier=Text("PostgresSystemIdentifier"),PrivateInfrastructureRoot=root,ExpectedPostgresDataDirectory=Text("DataDirectory"),InfrastructureMarkerPath=Text("InfrastructureMarkerPath"),InfrastructureMarkerSha256=Text("InfrastructureMarkerSha256"),PostgresHbaFile=Text("PostgresHbaFile"),InitialPostgresHbaSha256=Text("PostgresHbaSha256"),PostgresDumpExecutable=pins.PostgresDump.Path,PostgresDumpExecutableSha256=pins.PostgresDump.Sha256,PostgresRestoreExecutable=pins.PostgresRestore.Path,PostgresRestoreExecutableSha256=pins.PostgresRestore.Sha256,NatsExecutable=pins.Nats.Path,NatsExecutableSha256=pins.Nats.Sha256,ConsoleSignalExecutable=pins.ConsoleSignal.Path,ConsoleSignalExecutableSha256=pins.ConsoleSignal.Sha256,ConsoleSignalClosedDependencies=pins.ConsoleDependencies.Select(p=>new CaseResourceProcessPin(p.Path,p.Bytes,p.Sha256)).ToArray(),AuthorizeAccess=RequireAccess,AuthorizeInfrastructureCleanupAccess=cleanup.Require,ResourcesForPlan=_=>new(1,component.Binding.Manifest.ProfileId,component.Binding.ManifestSha256,true),RuntimeConnectionLimitForPlan=_=>component.Binding.Resources.DatabaseConnections,PostgresProcessIdentity=new(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256")),SuperviseInfrastructureProcess=p=>RecordProcess(p,pins.Nats),SuperviseOwnedHelperIdentity=identity=>{FinancialPretradeHelperObservation.Validate(identity,[pins.PostgresDump,pins.PostgresRestore,pins.ConsoleSignal]);lock(infrastructure){if(infrastructure.Count>=128)throw new InvalidDataException("NORMAL.OWNER.PROCESS_BOUND");infrastructure.Add(identity);}},PhysicalTimeout=TimeSpan.FromSeconds(component.Binding.Resources.IoSeconds)};
 }
 void WorkerBridgeSafe(string path){TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge.WorkerBridgeFiles.Owned(root,path);WorkerV2Files.RequireSafePath(path);}
}
