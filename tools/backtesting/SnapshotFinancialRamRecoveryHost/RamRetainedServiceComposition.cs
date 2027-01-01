using System.Text.Json;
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
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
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
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>Successor financial-only composition for an existing retained RAM run. It creates no
/// capital, deployment, grant, source producer, Paper owner, strategy workflow or opening subscription.</summary>
public sealed class RamRetainedServiceComposition:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container container;readonly NatsConnectionManager manager;
 bool disposed;
 public EmulatorLedger Ledger{get;}
 public ITradeBroker Broker{get;}
 public IEmulatorLedgerStore Store{get;}
 public BacktestingEmulatorClock EmulatorClock{get;}
 public RamRetainedFinancialExecutionServices Services{get;private set;}=null!;
 public RamRetainedFinancialExecutionOwner? RetainedOwner{get;internal set;}
 RamRetainedServiceComposition(ServiceProvider provider,Container container,NatsConnectionManager manager,
  EmulatorLedger ledger,ITradeBroker broker,IEmulatorLedgerStore store,BacktestingEmulatorClock emulatorClock)
 {this.provider=provider;this.container=container;this.manager=manager;Ledger=ledger;Broker=broker;Store=store;EmulatorClock=emulatorClock;}

 public static async Task<RamRetainedServiceComposition> CreateAsync(RamRetainedFinancialRecoveryBinding binding,
  IReadOnlyDictionary<string,string?> originalConfiguration,BacktestingNormalFinancialSettings actualSettings,
  string liveLedgerPath,ReplayTimeProvider clock,ReplayBusinessScheduler scheduler,ReplayCausalWorkRegistry work,
  ILogger logger,CancellationToken token,RamRetainedPrincipalAccountingProof? originalPrincipalAccounting=null)
 {
  binding.RequireOriginalPinsAndPhysicalExclusion();
  if(!Path.IsPathFullyQualified(liveLedgerPath)||!RamRecoveryFiles.Exists(liveLedgerPath)||
   string.Equals(Path.GetFullPath(liveLedgerPath),Path.GetFullPath(binding.OriginalLedger.Path),StringComparison.OrdinalIgnoreCase)||
   (RamRecoveryFiles.Attributes(liveLedgerPath)&FileAttributes.ReparsePoint)!=0||
   clock.Identity.RunId!=binding.OriginalRunId||clock.GetUtcNow().UtcDateTime!=binding.RecoveryBusinessUtc||
   !ReferenceEquals(scheduler.BusinessClock,clock)||actualSettings.Account!=binding.Account||clock.ReplayFrameId is null)
   throw new InvalidDataException("RECOVERY.RAM.EXACT_RETAINED_COMPOSITION_REQUIRED");
  RamRecoveryFiles.Verify(new(liveLedgerPath,binding.OriginalLedger.Bytes,binding.OriginalLedger.Sha256));
  var configuration=new ConfigurationManager();foreach(var pair in originalConfiguration)configuration[pair.Key]=pair.Value;
  var connection=configuration["Storage:PostgresConnection"]??throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_POSTGRES_REQUIRED");
  var selectedTransport=RamRetainedTransportProfile.Require(originalConfiguration,binding.OriginalRunId);
  var username=configuration["Nats:Username"];var password=configuration["Nats:Password"];
  if(string.IsNullOrWhiteSpace(username)||string.IsNullOrWhiteSpace(password)||!username.Contains(binding.OriginalRunId.ToString("N"),StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_RUNTIME_IDENTITY_REQUIRED");
  configuration[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;
  configuration["TradeBroker:Emulator:AccountAlias"]=binding.Account;
  configuration["TradeBroker:Emulator:LedgerPath"]=liveLedgerPath;
  configuration["TradeBroker:Emulator:OfflineSimulation:Enabled"]="false";
  configuration["AppSettings:Fmp:Enabled"]="false";
  configuration["ApplicationStartup:AutoStartAfterBootstrap"]="false";
  var settings=ApplicationStorageConnections.CreatePostgres(connection);
  var transactions=new PostgresEventTransaction(settings,timeProvider:clock);
  // A retained historical mismatch may finish its exact immutable original principal accounting.
  // This read-only proof precedes all financial actors; the emulator settings remain unchanged.
  var financialCashPolicy=originalPrincipalAccounting is null?new FuturesCashAccountingPolicy(actualSettings.FuturesCashPolicy):
   await originalPrincipalAccounting.ReadPolicyAsync(binding,actualSettings,transactions,token).ConfigureAwait(false);
  var manager=new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=username,Password=password},RamRetainedTransportProfile.ApplyAuditProfile);
  // Closing-only recovery has no source ACK dependency. Retained financial messages keep normal durable identities.
  var transport=new BacktestingNatsOptions(clock.Identity,clock,manager,null,selectedTransport.NatsUrl){DispatcherCount=1,DispatcherCapacity=256,SubscriptionCapacity=256,
   MaxAckPending=256,MaxMessages=32,ThresholdMessages=16,SubjectPrefix="ifm.backtest."+binding.OriginalRunId.ToString("N"),
   StreamName="ifm_backtest_"+binding.OriginalRunId.ToString("N"),DurableConsumerName="ifm_backtest_"+binding.OriginalRunId.ToString("N")};
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,x=>x.DisposeContainerWithServiceProvider=false);
  var environment=new RecoveryEnvironment();services.AddLogging();services.AddSingleton<IConfiguration>(configuration);services.AddSingleton(configuration);
  services.AddSingleton<IHostEnvironment>(environment);services.AddSingleton(StorageWorkloadSelection.AuthenticatedFileReplay);services.AddSingleton<ILogger>(logger);services.AddSingleton<TimeProvider>(clock);injector.RegisterInstance<ILogger>(logger);
  CoreServiceRegistration.RegisterServices(services,configuration,logger,environment,clock);
  services.RemoveAll<IHostedService>();services.RemoveAll<IDbConnectionSettings>();services.AddSingleton<IDbConnectionSettings>(settings);
  services.RemoveAll<IPostgresEventTransaction>();services.AddSingleton<IPostgresEventTransaction>(transactions);
  services.RemoveAll<NatsConnectionManager>();services.AddSingleton(manager);
  services.RemoveAll<INatsProducerOptions>();services.AddSingleton<INatsProducerOptions>(transport);
  services.RemoveAll<INatsConsumerOptions>();services.AddSingleton<INatsConsumerOptions>(transport);
  services.RemoveAll<INatsJetStreamProducerOptions>();services.AddSingleton<INatsJetStreamProducerOptions>(transport);
  services.RemoveAll<INatsJetStreamConsumerOptions>();services.AddSingleton<INatsJetStreamConsumerOptions>(transport);
  services.RemoveAll<IJSActorConsumer>();services.AddSingleton<IJSActorConsumer,NatsJetStreamActorConsumer>();
  services.RemoveAll<IReplayBusinessScheduler>();services.AddSingleton<IReplayBusinessScheduler>(scheduler);
  var registry=new RamRecoveryFinancialActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
  services.RemoveAll<IActorFactory>();services.AddSingleton<IActorFactory>(_=>new TomasAI.IFM.Application.EventModelActor.ActorFactory(t=>
   registry.ActorTypes.Contains(t)?injector.GetInstance(t):throw new InvalidOperationException("RECOVERY.RAM.NON_FINANCIAL_ACTOR_DENIED")));
  var emulatorClock=new BacktestingEmulatorClock(clock);var scenario=emulatorClock.CreateScenario(actualSettings.Account,actualSettings.InitialCapitalUsd,
   actualSettings.CommissionPerContractSideUsd,actualSettings.MaximumQuoteAge,actualSettings.FuturesCashPolicy,actualSettings.IntradayFuturesMarginPerContractUsd,
   actualSettings.SlippageTicks,actualSettings.BrokerResponseLatency);
  var store=new FileEmulatorLedgerStore(liveLedgerPath);if(store.Load() is null)throw new InvalidDataException("RECOVERY.RAM.EXISTING_LEDGER_REQUIRED");
  var ledger=new EmulatorLedger(scenario,emulatorClock,store);var orders=new EmulatedOrderExecutionBroker(ledger);var account=new EmulatedBrokerAccount(ledger);
  var broker=new InteractiveBrokersEmulatorTradeBroker(orders,account,logger,clock);
  injector.Options.AllowOverridingRegistrations=true;
  injector.RegisterInstance<IDbConnectionSettings>(settings);injector.RegisterInstance<IPostgresEventTransaction>(transactions);injector.RegisterInstance<IActorRegistry>(registry);
  injector.RegisterInstance<IReplayBusinessScheduler>(scheduler);injector.RegisterInstance(scenario);injector.RegisterInstance<IEmulatorClock>(emulatorClock);
  injector.RegisterInstance<IEmulatorLedgerStore>(store);injector.RegisterInstance(ledger);injector.RegisterInstance<IFrameworkOrderExecutionBroker>(orders);
  injector.RegisterInstance<IFrameworkBrokerAccount>(account);injector.RegisterInstance<ITradeBroker>(broker);
  injector.RegisterInstance(financialCashPolicy);
  services.RemoveAll<FuturesCashAccountingPolicy>();services.AddSingleton(financialCashPolicy);
  injector.Options.EnableAutoVerification=false;
  var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});provider.UseSimpleInjector(injector);
  try{
   var supervisor=provider.GetRequiredService<IActorSupervisor>();var consumer=provider.GetRequiredService<IJSActorConsumer>();supervisor.AddConsumer(ActorType.Event,consumer);
   await consumer.StartAsync(supervisor,ActorType.Event,default!,token).ConfigureAwait(false);
   await ActorRuntimeStartup.StartAsync(supervisor,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=1},token).ConfigureAwait(false);
   var bootstrap=ActorSystemBootstrap.For(supervisor);bootstrap.Complete();await bootstrap.ActivateAsync(token).ConfigureAwait(false);
   var databases=provider.GetRequiredService<IDbContextFactory>();var original=await ReadOriginalAssignedPlanAsync(binding,databases,binding.Source.Session.Date,token).ConfigureAwait(false);
   var grant=await new EsDailyStandingGrantStore(transactions).ReadActiveAsync(binding.PortfolioId,binding.GrantId,token).ConfigureAwait(false);
   var financial=provider.GetRequiredService<FinancialAuthorityPreparationStore>();var snapshot=await financial.ReadAsync(binding.PortfolioId,token).ConfigureAwait(false);
   var policies=await EsDailyExecutionStage.PreparePoliciesAsync(original.Plan,original.Children,EsDailyExecutionStage.WithinStandingGrant(snapshot,grant),databases,
    clock.GetUtcNow().UtcDateTime,_=>{},token).ConfigureAwait(false);
   var identifiers=provider.GetRequiredService<ISequenceIdApi>();var network=await manager.GetClientAsync(selectedTransport.NatsUrl,token).ConfigureAwait(false);
   var result=new RamRetainedServiceComposition(provider,injector,manager,ledger,broker,store,emulatorClock);
   result.Services=new(transactions,databases.ActorEventSourceDb,new EsDailyTradeExecutionCommandContext(supervisor),bootstrap,broker,identifiers,
    new EsDailyPortfolioRiskEvaluator(grant.GrantId,grant.OwnerGeneration,grant.PolicyHash,policies),provider.GetRequiredService<ILogger<EsDailyTradeExecutionCommandActor>>(),
    network.Connection,new(transactions,new(identifiers),clock,financialCashPolicy,provider.GetRequiredService<IPortfolioFinancialApi>()),clock,scheduler,financial)
    {FinancialApi=provider.GetRequiredService<IPortfolioFinancialApi>()};
   return result;
  }catch(Exception originalFailure){try{await provider.GetRequiredService<IActorSupervisor>().ShutdownAsync(CancellationToken.None).ConfigureAwait(false);await provider.DisposeAsync();await injector.DisposeAsync();await manager.DisposeAsync();}catch(Exception cleanupFailure){throw new AggregateException("Retained composition startup failed; cleanup also failed.",originalFailure,cleanupFailure);}throw;}
 }
 public static async Task<(EsDailyExecutionPlan Plan,ParameterSetVersion[] Children)> ReadOriginalAssignedPlanAsync(
  RamRetainedFinancialRecoveryBinding binding,IDbContextFactory databases,DateOnly originalSession,CancellationToken token)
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
 public async ValueTask DisposeAsync(){if(disposed)return;await provider.GetRequiredService<IActorSupervisor>().ShutdownAsync(CancellationToken.None).ConfigureAwait(false);await provider.DisposeAsync();await container.DisposeAsync();await manager.DisposeAsync();disposed=true;}
 sealed class RecoveryEnvironment:IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="RamRetainedFinancialRecovery";public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider{get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();}
}
