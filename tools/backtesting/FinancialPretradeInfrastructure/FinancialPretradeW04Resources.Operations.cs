using Ifm.SnapshotNormalQualification;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed partial class FinancialPretradeW04Resources
{
 public async Task<CaseResourceBackendReceipt> PrepareAsync(ControlAttemptAddress address,CancellationToken token)
 {
  var plan=BuildPlan(address);
  if(!plans.TryAdd((address.RunId,address.Generation),plan))throw new InvalidDataException("NORMAL.OWNER.PREPARE_REPLAY_FORBIDDEN");
  AddSession(plan);
  using(Enter(plan,"Prepare")){var receipt=await backend.PrepareAsync(plan,token);await backend.AuthenticateAsync(plan,token);if(!receipts.TryAdd((address.RunId,address.Generation),receipt))throw new InvalidDataException("NORMAL.OWNER.DUPLICATE_RECEIPT");return receipt;}
 }
 public IReadOnlyDictionary<string,string> PreparedChildCredentials(ControlAttemptAddress address,string normalEnvironment)
 {
  if(normalEnvironment!="Backtesting")throw new InvalidDataException("NORMAL.OWNER.NORMAL_ENVIRONMENT_REQUIRED");var plan=Plan(address);var receipt=receipts[(address.RunId,address.Generation)];FinancialPretradePreparationEffects.RequireCredentialPhase(store,lease,address);using var scope=Enter(plan,FinancialPretradePreparationEffects.CredentialEffectKind);RequireAccess("owned-file",receipt.RuntimeSecretFile,"Read");var handles=WorkerBridgeFiles.ReadAsync<JsonObject>(receipt.RuntimeSecretFile,default).GetAwaiter().GetResult();
  string Secret(string key){var path=handles[key]!.GetValue<string>();WorkerBridgeFiles.Owned(claims,path);RequireAccess("owned-file",path,"Read");var value=Encoding.UTF8.GetString(WorkerV2Files.Read(path,128));if(value.Length!=64||!value.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("NORMAL.OWNER.PRIVATE_SECRET");return JsonSerializer.Serialize(new{userid=receipt.RuntimePrincipal,password=value});}
  return new Dictionary<string,string>{{"DOTNET_ENVIRONMENT",normalEnvironment},{"ASPNETCORE_ENVIRONMENT",normalEnvironment},{"POSTGRES_BACKTEST_KEY",Secret("Postgres")},{"NATS_FINANCIAL_OWNED_KEY",Secret("Nats")}};
 }
 public CaseOwnedResourceObservationScope Observe(ControlAttemptAddress address,string effect){var plan=Plan(address);using var scope=Enter(plan,effect);return backend.GetOwnedObservationScope(plan,()=>new ControllerEffectFence(store,lease).Require(address,effect));}
 public async Task<CaseResourceBackendObservation> RetireAsync(ControlAttemptAddress address,CaseResourceRetirementEvidence material,CancellationToken token)
 {
  var plan=Plan(address);using var scope=Enter(plan,"ResetFresh");await using var administrativeMonitor=BeginAdministrativeMonitoring(address);await backend.AuthenticateRetirementObservationScopeAsync(plan,material,()=>new ControllerEffectFence(store,lease).Require(address,"ResetFresh"),token);return await backend.RetireAsync(plan,material,token);
 }
 CaseResourcePlan BuildPlan(ControlAttemptAddress address)
 {
  var request=new RuntimeBindingRequest(address.RunId,address.Generation,address.SubmittedRequestSha256,Text("InfrastructureInstance"),runtime,"127.0.0.1",PostgresPort,FinancialPretradeResourceProfile.ValidateNatsUrl(component.NatsUrl),"pg-runtime","nats-runtime",component.AccountAlias){EndpointProfile=FinancialPretradeResourceProfile.SelectEndpointProfile(PostgresPort,component.NatsUrl)};var target=request.Validate();
  var registry=WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(new{Contract="FinancialPretradeOwnedTargets.v1",Targets=target},WorkerV2Files.Json));var plan=new CaseResourcePlan(2,address,request,registry);
  return plan;
 }
 void AddSession(CaseResourcePlan plan)
 {
  var address=plan.Attempt;var target=plan.Validate();
  var rules=new List<CaseAccessRule>();foreach(var mode in new[]{"read","write","provision","retire","observe"})rules.Add(new("owned-file",mode,root,true));
  foreach(var destination in new[]{"postgres",target.PostgresDatabase,target.RuntimePrincipal})foreach(var mode in new[]{"read","write","connect"})rules.Add(new("postgres-admin",mode,$"postgres://127.0.0.1:{PostgresPort}/{destination}/{Text("Administrator")}"));
  foreach(var destination in new[]{"postgres",target.PostgresDatabase})foreach(var mode in new[]{"read","connect"})rules.Add(new("postgres-runtime",mode,$"postgres://127.0.0.1:{PostgresPort}/{destination}/{target.RuntimePrincipal}"));
  foreach(var path in new[]{pins.PostgresDump.Path,pins.PostgresRestore.Path})foreach(var mode in new[]{"read","provision"})rules.Add(new("postgres-dump",mode,path));
  foreach(var mode in new[]{"read","provision"})rules.Add(new("nats-process",mode,pins.Nats.Path));
  rules.Add(new("nats-config","write",Path.Combine(claims,"nats-infrastructure",Text("InfrastructureInstance"),"nats.conf")));
  rules.Add(new("nats-auth","connect",component.NatsUrl.TrimEnd('/')+"/"+target.NatsAccount));
  foreach(var mode in new[]{"connect","subscribe","publish"})rules.Add(new("nats-control",mode,component.NatsUrl.TrimEnd('/')+"/IFM_SYS_"+Text("InfrastructureInstance")));
  sessions.TryAdd((address.RunId,address.Generation),new(new(1,new(address.RunId,address.Generation,lease.Epoch,address.SubmittedRequestSha256,address.ResolvedCaseSha256),rules.ToArray()),()=>{var scope=current.Value??throw new InvalidDataException("NORMAL.OWNER.ACCESS_SCOPE_REQUIRED");if(scope.Plan.Attempt.RunId!=address.RunId||scope.Plan.Attempt.Generation!=address.Generation)throw new InvalidDataException("NORMAL.OWNER.ACCESS_SUBJECT");new ControllerEffectFence(store,lease).Require(scope.Plan.Attempt,scope.Kind);}));
 }

}
