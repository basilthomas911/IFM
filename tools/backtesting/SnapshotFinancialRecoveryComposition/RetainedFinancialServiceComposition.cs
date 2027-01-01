using System.Text.Json;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialRecoveryHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using Npgsql;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotFinancialRecoveryComposition;

/// <summary>Normal retained financial services, with no fresh business/source host or hosted startup.</summary>
public sealed class RetainedFinancialServiceComposition:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container container;
 public EmulatorLedger Ledger{get;}
 public IEmulatorLedgerStore Store{get;}
 public SnapshotFinancialEmulatorClock EmulatorClock{get;}
 public ITradeBroker Broker{get;}
 public RetainedFinancialExecutionServices Services{get;private set;}=null!;
 RetainedFinancialServiceComposition(ServiceProvider p,Container c,EmulatorLedger ledger,ITradeBroker broker,SnapshotFinancialEmulatorClock emulatorClock,IEmulatorLedgerStore store)
 {provider=p;container=c;Ledger=ledger;Broker=broker;EmulatorClock=emulatorClock;Store=store;}
 public static async Task<RetainedFinancialServiceComposition> CreateAsync(RetainedFinancialRecoveryBinding binding,
  RuntimeBindingRequest request,CaseResourceBackendReceipt provisioning,SupervisionProfile resources,
  ConfigurationManager originalConfiguration,IHostEnvironment environment,ILogger logger,CaseAccessSession recoveryAccess,
  TimeProvider clock,IReplayBusinessScheduler scheduler,FinancialEmulatorRecipe recipe,string liveLedger,CancellationToken token)
 {
  binding.RequireOriginalPinsAndPhysicalExclusion();resources.Validate();recipe.Validate();
  var target=DailyFileReplayEnvironmentProfile.Require(request);
  if(environment.EnvironmentName!="Backtesting"||request.RunId!=binding.OriginalRunId||request.Generation!=recipe.ControlGeneration||
   provisioning.Claim.RunId!=request.RunId||provisioning.Claim.Generation!=request.Generation||provisioning.Claim.SubmittedRequestSha256!=request.RequestSha256||
   provisioning.Claim.NamespaceKey!=target.NamespaceKey||provisioning.PostgresDatabase!=target.PostgresDatabase||provisioning.RuntimePrincipal!=target.RuntimePrincipal||
   provisioning.NatsAccount!=target.NatsAccount||string.IsNullOrWhiteSpace(provisioning.PostgresSystemIdentifier)||
   recipe.RunId!=binding.OriginalRunId||recipe.AccountAlias!=binding.Account||clock.GetUtcNow().UtcDateTime!=binding.RecoveryBusinessUtc||
   !ReferenceEquals(scheduler.BusinessClock,clock)||recoveryAccess.Subject.RunId!=request.RunId||recoveryAccess.Subject.Generation!=request.Generation||
   Path.GetFullPath(liveLedger)!=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(binding.OriginalUnresolvedOriginals.Path)!,"broker","emulator-ledger.json"))||
   !File.Exists(liveLedger))
   throw new InvalidDataException("RECOVERY.EXACT_RETAINED_SERVICE_INPUTS_REQUIRED");
  NormalEffectAccess.Install(recoveryAccess); // New explicitly fenced recovery owner; never the expired worker protocol.
  var pgSecret=ReadSecret(provisioning,"Postgres",target.RuntimePrincipal);var natsSecret=ReadSecret(provisioning,"Nats",target.RuntimePrincipal);
  if(pgSecret==natsSecret||Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")!="Backtesting"||Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")!="Backtesting"||
   !SameCredential(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY"),target.RuntimePrincipal,pgSecret))
   throw new InvalidDataException("RECOVERY.NORMAL_RUNTIME_CREDENTIAL_ENVIRONMENT_REQUIRED");
  var dsn=new NpgsqlConnectionStringBuilder{Host=request.PostgresHost,Port=request.PostgresPort,Database=target.PostgresDatabase,Pooling=true,MinPoolSize=0,
   MaxPoolSize=resources.DatabaseConnections,Timeout=Math.Min(30,resources.IoSeconds),CommandTimeout=resources.IoSeconds,ApplicationName="IFM.RetainedFinancialRecovery."+binding.RecoveryOperationId.ToString("N")};
  var settings=ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString);
  var transactions=new PostgresEventTransaction(settings,timeProvider:clock,defaultQueryTimeout:new PostgresQueryTimeout(TimeSpan.FromSeconds(resources.IoSeconds)));
  var manager=new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=target.RuntimePrincipal,Password=natsSecret},NatsAuditSocketProfile.Apply);
  NatsAuditSocketProfile.Configure(provisioning.NatsProcessIdentity!.ServerId,target.RuntimePrincipal,target.NatsAccount,"_INBOX.IFM_FINANCIAL."+request.RunId.ToString("N")+"."+request.Generation,request);
  var options=new RecoveryNatsOptions(request.NatsUrl,manager,resources,clock);
  var config=new ConfigurationManager();foreach(var pair in originalConfiguration.AsEnumerable())config[pair.Key]=pair.Value;
  config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;
  config["Backtesting:MutableDirectory"]=target.MutableDirectory;foreach(var pair in BacktestingRunStoragePaths.Create(target.MutableDirectory))config[pair.Key]=pair.Value;
  config["TradeBroker:Emulator:AccountAlias"]=binding.Account;config["TradeBroker:Emulator:LedgerPath"]=liveLedger;config["TradeBroker:Emulator:OfflineSimulation:Enabled"]="false";config["AppSettings:Fmp:Enabled"]="false";
  return await BuildAsync(binding,request,resources,environment,logger,clock,scheduler,recipe,liveLedger,settings,transactions,manager,options,config,token);
 }
 static async Task<RetainedFinancialServiceComposition> BuildAsync(RetainedFinancialRecoveryBinding binding,RuntimeBindingRequest request,SupervisionProfile resources,
  IHostEnvironment environment,ILogger logger,TimeProvider clock,IReplayBusinessScheduler scheduler,FinancialEmulatorRecipe recipe,string liveLedger,
  IDbConnectionSettings settings,IPostgresEventTransaction transactions,
  NatsConnectionManager manager,RecoveryNatsOptions options,ConfigurationManager config,CancellationToken token)
 {
  var registration=Register(request,resources,environment,logger,clock,recipe,liveLedger,settings,transactions,manager,options,config);
  var provider=registration.Provider;var injector=registration.Container;var ledger=registration.Ledger;var broker=registration.Broker;
  try
  {
   var supervisor=provider.GetRequiredService<IActorSupervisor>();
   var eventConsumer=provider.GetRequiredService<IJSActorConsumer>();supervisor.AddConsumer(ActorType.Event,eventConsumer);
   await eventConsumer.StartAsync(supervisor,ActorType.Event,default!,token);
   await ActorRuntimeStartup.StartAsync(supervisor,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=1},token);
   var bootstrap=ActorSystemBootstrap.For(supervisor);bootstrap.Complete();await bootstrap.ActivateAsync(token);
   var financial=provider.GetRequiredService<FinancialAuthorityPreparationStore>();var databases=provider.GetRequiredService<IDbContextFactory>();
   var original=await ReadOriginalAssignedPlanAsync(binding,databases,DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),token);
   var plan=original.Plan;var children=original.Children;
   var grant=await new EsDailyStandingGrantStore(transactions).ReadActiveAsync(binding.PortfolioId,binding.GrantId,token);
   var snapshot=await financial.ReadAsync(binding.PortfolioId,token);
   var policies=await EsDailyExecutionStage.PreparePoliciesAsync(plan,children,EsDailyExecutionStage.WithinStandingGrant(snapshot,grant),databases,clock.GetUtcNow().UtcDateTime,_=>{},token);
   var evaluator=new EsDailyPortfolioRiskEvaluator(grant.GrantId,grant.OwnerGeneration,grant.PolicyHash,policies);
   var ids=provider.GetRequiredService<ISequenceIdApi>();var network=await manager.GetClientAsync(request.NatsUrl,token);
   var result=new RetainedFinancialServiceComposition(provider,injector,ledger,broker,registration.EmulatorClock,registration.Store);
   result.Services=new(transactions,databases.ActorEventSourceDb,new EsDailyTradeExecutionCommandContext(supervisor),bootstrap,broker,ids,evaluator,
    provider.GetRequiredService<ILogger<EsDailyTradeExecutionCommandActor>>(),network.Connection,
    new(transactions,new(ids),clock,new(recipe.FuturesCashPolicy),provider.GetRequiredService<IPortfolioFinancialApi>()),clock,scheduler,financial);
   return result;
  }
  catch{await provider.GetRequiredService<IActorSupervisor>().ShutdownAsync(CancellationToken.None);await provider.DisposeAsync();await injector.DisposeAsync();throw;}
 }
 internal static (ServiceProvider Provider,Container Container,EmulatorLedger Ledger,ITradeBroker Broker,SnapshotFinancialEmulatorClock EmulatorClock,IEmulatorLedgerStore Store) Register(RuntimeBindingRequest request,SupervisionProfile resources,
  IHostEnvironment environment,ILogger logger,TimeProvider clock,FinancialEmulatorRecipe recipe,string liveLedger,IDbConnectionSettings settings,IPostgresEventTransaction transactions,
  NatsConnectionManager manager,RecoveryNatsOptions options,ConfigurationManager config)
 {
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,x=>x.DisposeContainerWithServiceProvider=false);
  services.AddLogging();services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton<IHostEnvironment>(environment);
  services.AddSingleton<ILogger>(logger);services.AddSingleton(clock);injector.RegisterInstance<ILogger>(logger);
  CoreServiceRegistration.RegisterServices(services,config,logger,environment,clock);
  services.RemoveAll<IHostedService>();services.RemoveAll<IDbConnectionSettings>();services.AddSingleton(settings);
  services.RemoveAll<IPostgresEventTransaction>();services.AddSingleton(transactions);
  Ifm.SnapshotFinancialNormalRoot.FinancialRootAuditContexts.Install(services);
  services.RemoveAll<NatsConnectionManager>();services.AddSingleton(manager);
  services.RemoveAll<INatsProducerOptions>();services.AddSingleton<INatsProducerOptions>(options);
  services.RemoveAll<INatsConsumerOptions>();services.AddSingleton<INatsConsumerOptions>(options);
  services.RemoveAll<INatsJetStreamProducerOptions>();services.AddSingleton<INatsJetStreamProducerOptions>(options);
  services.RemoveAll<INatsJetStreamConsumerOptions>();services.AddSingleton<INatsJetStreamConsumerOptions>(options);
  services.RemoveAll<IJSActorConsumer>();services.AddSingleton<IJSActorConsumer,NatsJetStreamActorConsumer>();
  var registry=new RecoveryFinancialActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
  services.RemoveAll<IActorFactory>();services.AddSingleton<IActorFactory>(_=>new TomasAI.IFM.Application.EventModelActor.ActorFactory(t=>
   registry.ActorTypes.Contains(t)?injector.GetInstance(t):throw new InvalidOperationException("RECOVERY.NON_FINANCIAL_ACTOR_DENIED")));
  var scenario=new EmulatorScenario(recipe.AccountAlias,recipe.Currency,recipe.StartingCash,recipe.PerLegCommission,TimeSpan.FromTicks(recipe.MaximumQuoteAgeTicks),
   recipe.MaximumStrategyUnitsPerFill,IsolationScope:$"backtesting/{request.RunId:N}/{request.Generation}",RequirePublishedMarketQuotes:true,
   FuturesCashPolicy:recipe.FuturesCashPolicy,IntradayFuturesMarginPerContractUsd:recipe.IntradayFuturesMarginPerContractUsd,
   ReplaySlippageTicks:recipe.SlippageTicks,ReplayBrokerResponseLatency:TimeSpan.FromTicks(recipe.BrokerResponseLatencyTicks));
  if(clock is not SnapshotFinancialClock actualClock||actualClock.Generation is not{} generation)throw new InvalidDataException("RECOVERY.ORIGINAL_IDENTIFIED_FINANCIAL_CLOCK_REQUIRED");
  var emulatorClock=new SnapshotFinancialEmulatorClock(actualClock,request.RunId,request.Generation,generation);var store=new FileEmulatorLedgerStore(liveLedger);
  var ledger=new EmulatorLedger(scenario,emulatorClock,store);var orders=new EmulatedOrderExecutionBroker(ledger);var account=new EmulatedBrokerAccount(ledger);
  var broker=new InteractiveBrokersEmulatorTradeBroker(orders,account,logger,clock);
  var previous=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
  try{injector.RegisterInstance(settings);injector.RegisterInstance(transactions);injector.RegisterInstance<IActorRegistry>(registry);
   injector.RegisterInstance(scenario);injector.RegisterInstance<IEmulatorClock>(emulatorClock);injector.RegisterInstance<IEmulatorLedgerStore>(store);injector.RegisterInstance(ledger);
   injector.RegisterInstance<IFrameworkOrderExecutionBroker>(orders);injector.RegisterInstance<IFrameworkBrokerAccount>(account);injector.RegisterInstance<ITradeBroker>(broker);
   injector.RegisterInstance(new FuturesCashAccountingPolicy(recipe.FuturesCashPolicy));}
  finally{injector.Options.AllowOverridingRegistrations=previous;}
  services.RemoveAll<FuturesCashAccountingPolicy>();services.AddSingleton(new FuturesCashAccountingPolicy(recipe.FuturesCashPolicy));
  injector.Options.EnableAutoVerification=false;
  var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
  provider.UseSimpleInjector(injector);return(provider,injector,ledger,broker,emulatorClock,store);
 }
 public static async Task<(EsDailyExecutionPlan Plan,ParameterSetVersion[] Children)> ReadOriginalAssignedPlanAsync(
  RetainedFinancialRecoveryBinding binding,IDbContextFactory databases,DateOnly originalSession,CancellationToken token)
 {
  var scope=EsDailyParameterScopeModel.Create(binding.Account,binding.FundId,binding.PortfolioId);
  var head=await databases.ConfigurationDb.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(scope)),scope,token);
  if(head.RootUnavailable||head.Assignment is not{Enabled:true} assignment||assignment.Scope!=scope||
   head.Root is not{Status:ParameterVersionStatus.Published,Parameters:EsDailyPortfolioParameterValue value} root||
   root.Reference!=assignment.Reference||value.Value.AccountAlias!=binding.Account||value.Value.PortfolioId!=binding.PortfolioId||value.Value.FundId!=binding.FundId)
   throw new InvalidDataException("RECOVERY.GENUINE_ASSIGNED_ROOT_REQUIRED");
  var refs=value.Value.Strategies.Concat([value.Value.Filter!,value.Value.Guard!]).ToArray();
  if(refs.Length!=6||refs.Distinct().Count()!=6)throw new InvalidDataException("RECOVERY.EXACT_ASSIGNED_CHILD_ROSTER_REQUIRED");
  var children=await databases.ConfigurationDb.GetExactParameterVersionsAsync(refs,token);
  if(children.Length!=refs.Length||children.Where((c,i)=>c is null||c.Reference!=refs[i]).Any())throw new InvalidDataException("RECOVERY.EXACT_ASSIGNED_CHILDREN_REQUIRED");
  var source=await databases.ActorEventSourceDb.ReadAggregateCheckpointWindowAsync($"Command.ParameterSetCommand.{root.Reference.SetId:N}","RetainedFinancialRecovery.ReadOnly",token,long.MaxValue,0,-1);
  var publications=source.Rows.Where(r=>r.Event is not null).Select(r=>new{Original=r.Event!,Fact=r.Event!.ToDomainEvent()})
   .Where(r=>r.Fact is ParameterSetVersionPublishedEvent p&&p.Version?.Reference==root.Reference).ToArray();
  if(publications.Length!=1||publications[0].Original.EventVersion<=0)throw new InvalidDataException("RECOVERY.ORIGINAL_PUBLICATION_SOURCE_REQUIRED");
  var pins=new List<EsDailyRiskPin>();
  foreach(var kind in Enum.GetValues<EsDailyStrategyKind>())
  {var key=EsDailyPolicyIds.ExecutionDeployment(kind);var catalog=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token);
   if(catalog?.Status!=CatalogLifecycleStatus.Published)throw new InvalidDataException("RECOVERY.ORIGINAL_PUBLISHED_CATALOG_REQUIRED");
   var risk=catalog.Definition.PipelineParameters.Single(p=>p.Kind==CatalogPipelineParameterKind.RiskManagement);pins.Add(new(kind,key.Id,key.Version,risk.Id,risk.Version,risk.Hash));}
  var book=await databases.PortfolioDb.ReadBookAsync(binding.PortfolioId,token)??throw new InvalidDataException("RECOVERY.ORIGINAL_BOOK_REQUIRED");
  if(book.BookId!=binding.BookId||book.Environment!="Emulator"||book.Currency!="USD"||!book.MigrationQualified)throw new InvalidDataException("RECOVERY.ORIGINAL_QUALIFIED_BOOK_REQUIRED");
  var plan=new EsDailyExecutionPlan(binding.Account,binding.PortfolioId,binding.FundId,root.Reference.SetId,root.Reference.Version,root.Reference.PayloadSha256,
   publications[0].Original.EventVersion,originalSession,binding.Contract,pins.ToArray(),binding.GrantId,binding.OwnerGeneration,book.BookId,book.ExecutionAccountReference)
   {Automatic=true,ExpectedAssignmentRevision=assignment.Revision};
  return(plan,children.Select(c=>c!).ToArray());
 }
 static bool SameCredential(string? json,string principal,string password)
 {if(json is null)return false;using var doc=JsonDocument.Parse(json);return doc.RootElement.GetProperty("userid").GetString()==principal&&doc.RootElement.GetProperty("password").GetString()==password;}
 /// <summary>The normal backend manifest contains owned role-file paths; files contain raw hex, never JSON.</summary>
 public static string ReadOriginalCredential(CaseResourceBackendReceipt provisioning,string role)
 {
  if(role is not("Postgres" or "Nats")||provisioning.Version!=2||provisioning.Claim.Version!=2||
   string.IsNullOrWhiteSpace(provisioning.RuntimePrincipal)||provisioning.RuntimePrincipal!=provisioning.Claim.RuntimePrincipal)
   throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_SECRET_ROLE_REQUIRED");
  using var handles=JsonDocument.Parse(WorkerV2Files.Read(provisioning.RuntimeSecretFile,4096));
  var path=handles.RootElement.GetProperty(role).GetString()??throw new InvalidDataException("RECOVERY.ORIGINAL_SECRET_PATH_REQUIRED");
  var owner=Path.GetDirectoryName(Path.GetFullPath(provisioning.RuntimeSecretFile))!;
  WorkerV2Files.Within(owner,path);
  if(Path.GetDirectoryName(Path.GetFullPath(path))!=owner||
   (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||(File.GetAttributes(owner)&FileAttributes.ReparsePoint)!=0)
   throw new InvalidDataException("RECOVERY.ORIGINAL_OWNED_SECRET_PATH_REQUIRED");
  var value=System.Text.Encoding.UTF8.GetString(WorkerV2Files.Read(path,128));
  if(value.Length!=64||!value.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_RUNTIME_SECRET_REQUIRED");
  return JsonSerializer.Serialize(new{userid=provisioning.RuntimePrincipal,password=value});
 }
 static string ReadSecret(CaseResourceBackendReceipt provisioning,string role,string principal)
 {using var doc=JsonDocument.Parse(ReadOriginalCredential(provisioning,role));if(doc.RootElement.GetProperty("userid").GetString()!=principal)throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_RUNTIME_PRINCIPAL_REQUIRED");return doc.RootElement.GetProperty("password").GetString()!;}
 public async ValueTask DisposeAsync(){await provider.GetRequiredService<IActorSupervisor>().ShutdownAsync(CancellationToken.None);await provider.DisposeAsync();await container.DisposeAsync();}
}
