using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotControllerProbe;
internal sealed partial class PrivateControllerEnvironment
{
 readonly Dictionary<(Guid,long),PrivateSnapshotObservationResult> before=[];
 PrivateSnapshotObservationLimits ObservationBounds=>evidencePolicy.ObservationBounds;
 public async Task<SnapshotOwnedWorkerEnvironment> PrepareAsync(ControlAttemptAddress address,SnapshotFrozenCaseArtifacts selected,CancellationToken token)
 {
  Store.RequireCurrent(Lease);var key=(address.RunId,address.Generation);if(plans.ContainsKey(key))throw new InvalidDataException("SNAPSHOT.CONTROLLER.PREPARE_REPLAY_FORBIDDEN");
  var request=new RuntimeBindingRequest(address.RunId,address.Generation,address.SubmittedRequestSha256,profile.InfrastructureInstance,runtime,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-runtime","nats-unused","NoFinancialAccount");
  var target=request.Validate();var registry=WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(new{Schema="SnapshotOwnedTargets.v1",Targets=target},WorkerV2Files.Json));
  var plan=new CaseResourcePlan(2,address,request,registry);plans.Add(key,plan);
  var registration=Path.Combine(root,"profile-registration-"+address.RunId.ToString("N")+"-"+address.Generation+".json");
  await WorkerBridgeFiles.WriteImmutableAsync(registration,new SnapshotRunProfileRegistration(1,address.RunId,address.Generation,address.SubmittedRequestSha256,authored.Profile,artifacts.Profile,artifacts.EffectPolicy),token);
  profileOwners.Add(key,new(Pin(registration),limits));AddAccess(plan);
  using(Enter(plan,"Prepare")){
   var receipt=await backend.PrepareAsync(plan,token);receipts.Add(key,receipt);await backend.AuthenticateAsync(plan,token);
   var baseline=await PrivateSnapshotObservation.InspectAsync(Connection(receipt),authored,limits,ObservationBounds,token);
   ControllerEvidenceGuards.RequireFreshBaseline(baseline,target.PostgresDatabase,target.RuntimePrincipal);
   before.Add(key,baseline);evidence.Add(new{Kind="ActualFreshDatabaseBaseline",Run=address.RunId,address.Generation,baseline.Database,baseline.FinancialStateSha256,baseline.EvidenceSha256,baseline.State});BeginMonitoring(plan);
  }
  var dsn=new NpgsqlConnectionStringBuilder{Host=request.PostgresHost,Port=request.PostgresPort,Database=target.PostgresDatabase,Pooling=true,MinPoolSize=0,MaxPoolSize=binding.Resources.DatabaseConnections};
  return new(target.MutableDirectory,request,dsn.ConnectionString);
 }
 string Connection(CaseResourceBackendReceipt receipt)=>new NpgsqlConnectionStringBuilder(administrator.ConnectionString){Database=receipt.PostgresDatabase}.ConnectionString;
 public IReadOnlyDictionary<string,string> Credentials(SnapshotWorkerLaunchPlan launch)
 {
  var invocation=WorkerV2Files.ReadJson<SnapshotWorkerInvocation>(launch.Invocation.Path,1048576);var key=(invocation.Subject.RunId,invocation.Subject.Generation);
  var plan=plans[key];var receipt=receipts[key];using var scope=Enter(plan,"Start");
  RequireAccess("owned-file",receipt.RuntimeSecretFile,"Read");var handles=WorkerBridgeFiles.ReadAsync<System.Text.Json.Nodes.JsonObject>(receipt.RuntimeSecretFile,default).GetAwaiter().GetResult();
  var path=handles["Postgres"]!.GetValue<string>();WorkerBridgeFiles.Owned(reservationsRoot,path);RequireAccess("owned-file",path,"Read");WorkerBridgeFiles.RequireNoLinks(path);
  var secret=File.ReadAllText(path);if(secret.Length!=64||!secret.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.CONTROLLER.RUNTIME_SECRET_INVALID");
  return new Dictionary<string,string>{{"POSTGRES_BACKTEST_KEY",JsonSerializer.Serialize(new{userid=receipt.RuntimePrincipal,password=secret})}};
 }
}
