using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
public sealed class FinancialResourceBindingGuards
{
 static readonly string PgSecret=new('a',64),NatsSecret=new('b',64);
 static SupervisionProfile Profile()=>new(new('a',64),"ControlledMetadataNotRuntimeReadiness",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
 static (RuntimeBindingRequest Request,CaseResourceBackendReceipt Receipt) Metadata()
 {
  var r=new RuntimeBindingRequest(Guid.NewGuid(),3,new('c',64),new('d',32),Path.GetFullPath(Path.Combine(Path.GetTempPath(),"ifm-financial-metadata-only")),"127.0.0.1",15432,"nats://127.0.0.1:14222","Owned.Postgres","Owned.Nats","OwnedEmulator");var t=r.Validate();
  var claim=new CaseResourceClaim(2,r.RunId,r.Generation,r.RequestSha256,new('e',64),r.InfrastructureInstance,new('f',64),t.NamespaceKey,t.PostgresDatabase,t.RuntimePrincipal,t.NatsAccount,t.MutableDirectory,"NotSelected",Guid.NewGuid(),1,Guid.NewGuid());
  // Synthetic metadata only: not an observed process or an accepted provisioning receipt.
  return(r,new(2,claim,"Controlled_NotObserved",t.PostgresDatabase,t.RuntimePrincipal,t.NatsAccount,new(1,1,"NonOperational",new('a',64),"Controlled_NotObserved","NonOperational",new('a',64)),"NonOperational","NonOperational",[]));
 }
 static Func<string,string?> Environment(RuntimeBindingRequest r,string? fault=null)=>name=>name switch
 {
  "DOTNET_ENVIRONMENT" or "ASPNETCORE_ENVIRONMENT"=>fault=="environment"?"Development":"Backtesting",
  "POSTGRES_BACKTEST_KEY"=>System.Text.Json.JsonSerializer.Serialize(new{userid=r.Validate().RuntimePrincipal,password=PgSecret}),
  "NATS_FINANCIAL_OWNED_KEY"=>System.Text.Json.JsonSerializer.Serialize(new{userid=r.Validate().RuntimePrincipal,password=fault=="sameSecret"?PgSecret:NatsSecret}),_=>null
 };
 [Theory][InlineData("environment")][InlineData("host")][InlineData("port")][InlineData("nats")][InlineData("run")][InlineData("database")][InlineData("principal")][InlineData("sameSecret")]
 public void Foreign_bindings_reject_without_constructing_any_resource(string fault)
 {
  var(r,p)=Metadata();var original=r;if(fault=="host")r=r with{PostgresHost="example.invalid"};if(fault=="port")r=r with{PostgresPort=5432};if(fault=="nats")r=r with{NatsUrl="nats://127.0.0.1:4222"};
  if(fault=="run")p=p with{Claim=p.Claim with{RunId=Guid.NewGuid()}};if(fault=="database")p=p with{PostgresDatabase="development"};if(fault=="principal")p=p with{RuntimePrincipal="development"};
  Assert.Throws<InvalidDataException>(()=>new FinancialPrivateResourceBindings(r,p,Profile(),Environment(original,fault)));
 }
 [Fact]public void Unverified_real_transaction_owner_cannot_install_private_bindings_and_never_opens_a_connection()
 {
  var(r,p)=Metadata();var profile=Profile();var bindings=new FinancialPrivateResourceBindings(r,p,profile,Environment(r));Assert.DoesNotContain(PgSecret,bindings.ToString());Assert.DoesNotContain(NatsSecret,bindings.ToString());
  using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),r.RequestSha256,DateTimeOffset.UtcNow,profile),_=>{});owner.BindRun(r.RunId,r.Generation);
  var actual=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres("Host=127.0.0.1;Port=1;Database="+r.Validate().PostgresDatabase+";Pooling=false"));
  var unverified=new SnapshotBoundPostgres(actual,owner,r);var services=new ServiceCollection();Assert.Null(unverified.VerifiedIdentity);
  Assert.Throws<InvalidDataException>(()=>bindings.Install(services,unverified,owner,new NormalAuditTransportLimits(1,1,1,1,1,1)));Assert.Empty(services);
 }
 [Fact]public void Actor_family_returns_copies_and_excludes_legacy_realtime_and_the_dynamically_owned_execution_actor()
 {
  var registry=new FinancialRootActorRegistry();var expected=registry.ImplementationTypes;Assert.Equal(36,expected.Length);Assert.True(Ifm.SnapshotNormalEventTransport.OwnedNormalEventTransport.DeclaresEventActors(registry));Assert.Contains(typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor.FuturesContractQueryActor),expected);Assert.Contains(expected,t=>t.Name=="EsDailyStrategyQueryActor");Assert.Contains(expected,t=>t.Name=="EsDailyStrategyHistoryCommandActor");Assert.Contains(expected,t=>t.Name=="StrategyCatalogCommandActor");Assert.Contains(expected,t=>t.Name=="ParameterPreparationQueryActor");var returned=registry.ImplementationTypes;returned[0]=typeof(string);Assert.Equal(expected,registry.ImplementationTypes);
  Assert.DoesNotContain(expected,t=>t.Name is "IntrinsicTimeStrategyWorkflowRealtimeActor" or "EsDailyTradeExecutionCommandActor");registry.RequireExact(registry);
 }
 [Fact]public void Established_factory_rejects_foreign_original_budget_before_any_database_construction()
 {
  var(r,p)=Metadata();var profile=Profile();var bindings=new FinancialPrivateResourceBindings(r,p,profile,Environment(r));
  using var foreign=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('f',64),DateTimeOffset.UtcNow,profile),_=>{});foreign.BindRun(r.RunId,r.Generation);
  var error=Assert.Throws<InvalidDataException>(()=>{_=bindings.CreateEstablishedPostgresAsync(foreign,null!,TimeProvider.System,CancellationToken.None);});Assert.Contains("ORIGINAL_DATABASE_OWNER_REQUIRED",error.Message);Assert.Equal(0,foreign.Snapshot().UnjoinedEffects);
 }
 [Fact]public void Established_factory_rejects_missing_actual_control_clock_without_network_or_scope_fallback()
 {
  var(r,p)=Metadata();var profile=Profile();var bindings=new FinancialPrivateResourceBindings(r,p,profile,Environment(r));
  using var original=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),r.RequestSha256,DateTimeOffset.UtcNow,profile),_=>{});original.BindRun(r.RunId,r.Generation);
  var error=Assert.Throws<InvalidDataException>(()=>{_=bindings.CreateEstablishedPostgresAsync(original,null!,TimeProvider.System,CancellationToken.None);});Assert.Contains("EXACT_CONTROL_CLOCK_BEFORE_DATABASE_CONSTRUCTION_REQUIRED",error.Message);Assert.Equal(0,original.Snapshot().UnjoinedEffects);
 }
}



