using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.Workloads;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Closed financial candidate root. Registration is not activation; every facade effect keeps the financial gate.</summary>
public static class FinancialRootRegistration
{
 public static FinancialRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,SnapshotBoundPostgres verifiedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,verifiedPostgres,portfolio,fund,observations,null,null);
 public static FinancialRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,null);
 public static FinancialRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialCausalWorkRegistry causal)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,causal);
 public static FinancialRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialCausalWorkRegistry causal,FinancialPreparedHistoryBinding preparation)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,causal,preparation);
 public static FinancialRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialCausalWorkRegistry causal,FinancialPreparedHistoryBinding preparation,
  FinancialCaseSetupInstallBinding caseSetup)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,causal,preparation,caseSetup);
 public static FinancialRootFacade PreparePreparedConfiguration(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialCausalWorkRegistry causal,FinancialPreparedDeploymentBinding prepared,
  FinancialCaseSetupInstallBinding caseSetup)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,causal,null,caseSetup,prepared);
 public static FinancialRootFacade PreparePreparedConfiguration(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,FinancialEstablishedPostgres establishedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialCausalWorkRegistry causal,FinancialPreparedDeploymentBinding prepared,
  FinancialCaseSetupInstallBinding caseSetup,TomasAI.IFM.Application.Storage.EventSourceDb.IEsDailyOriginalJournalReaderFactory? originalJournalReaders)
  =>PrepareCore(input,environment,logger,invocation,profile,owner,clock,emulator,resources,transport,establishedPostgres.AdmissionVerificationSource,portfolio,fund,observations,establishedPostgres,causal,null,caseSetup,prepared,originalJournalReaders);
 static FinancialRootFacade PrepareCore(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  FinancialOwnedInvocationEnvelope invocation,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,
  SnapshotFinancialClock clock,FinancialEmulatorRecipe emulator,FinancialPrivateResourceBindings resources,
  NormalAuditTransportLimits transport,SnapshotBoundPostgres verifiedPostgres,int portfolio,int fund,
  SnapshotFinancialBrokerObservationContext observations,FinancialEstablishedPostgres? establishedPostgres,FinancialCausalWorkRegistry? causal,FinancialPreparedHistoryBinding? preparation=null,FinancialCaseSetupInstallBinding? caseSetup=null,FinancialPreparedDeploymentBinding? prepared=null,TomasAI.IFM.Application.Storage.EventSourceDb.IEsDailyOriginalJournalReaderFactory? originalJournalReaders=null)
 {
  FinancialOwnedEnvelope.Validate(invocation);
  var s=invocation.Subject;var request=resources.Request;var target=request.Validate();emulator.Validate();
  if(environment.EnvironmentName!="Backtesting"||input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||
   input["AppSettings:Fmp:Enabled"]!="false"||s.RunId!=request.RunId||s.ControlGeneration!=request.Generation||
   s.RunId!=owner.Identity.RunId||s.ControlGeneration!=owner.Identity.Generation||owner.Identity.ProfileSha256!=profile.Resources.Sha256||
   invocation.Worker.ProfileManifest.Sha256!=profile.ManifestSha256||owner.Identity.StartOperationId!=invocation.Worker.Subject.StartOperationId||clock.RunId!=s.RunId||clock.Generation!=s.ClockGeneration||
   emulator.RunId!=s.RunId||emulator.ControlGeneration!=s.ControlGeneration||emulator.AccountAlias!=s.AccountId||portfolio<=0||fund<=0||
   s.PortfolioId!=portfolio.ToString(System.Globalization.CultureInfo.InvariantCulture)||s.FundId!=fund.ToString(System.Globalization.CultureInfo.InvariantCulture)||invocation.Worker.MutableDirectory!=target.MutableDirectory)
   throw new InvalidDataException("FINANCIAL.ROOT.EXPLICIT_OWNED_DAILY_FUTURES_SCOPE_REQUIRED");
  if(profile.Capability.AllowFinancialCommit&&causal is null)throw new InvalidDataException("FINANCIAL.ROOT.GENUINE_FINANCIAL_CAUSAL_TRACKER_REQUIRED");
  causal?.RequireOriginalOwner(clock,owner);preparation?.Require(clock,owner);prepared?.Require(clock,owner);prepared?.RequireCase(invocation.Worker.Case);if(prepared is not null&&preparation is not null)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.ONE_INPUT_MODE_REQUIRED");
  if(profile.Capability.AllowFinancialCommit&&establishedPostgres is null)throw new InvalidDataException("FINANCIAL.ROOT.ESTABLISHED_DATABASE_OWNER_REQUIRED");
  var config=new ConfigurationManager();foreach(var p in input.AsEnumerable())config[p.Key]=p.Value;
  config["Backtesting:MutableDirectory"]=target.MutableDirectory;foreach(var p in BacktestingRunStoragePaths.Create(target.MutableDirectory))config[p.Key]=p.Value;
  var ledgerPath=Path.Combine(target.MutableDirectory,"broker","emulator-ledger.json");
  config["TradeBroker:Emulator:LedgerPath"]=ledgerPath;config["TradeBroker:Emulator:AccountAlias"]=emulator.AccountAlias;
  config["TradeBroker:Emulator:StartingCash"]=emulator.StartingCash.ToString(System.Globalization.CultureInfo.InvariantCulture);
  config["TradeBroker:Emulator:OfflineSimulation:Enabled"]="false";config["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]="true";FinancialRootWorkflowStartup.InstallConfiguration(config,emulator.AccountAlias);
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);
  services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton<IHostEnvironment>(environment);FinancialStartupErrorLogging.Install(services);services.AddSingleton<ILogger>(logger);services.AddSingleton<TimeProvider>(clock);
  FinancialRootProfileConfiguration.Install(services,config,profile,invocation.Worker.Clock,clock,owner.PhysicalTime);
  FinancialRootOpeningServices.Install(services,profile,owner);
  var replay=new EsDailyReplayExecutionBinding(clock,clock,emulator.AccountAlias,portfolio,fund);services.AddSingleton(replay);
  if(originalJournalReaders is not null)
  {
   if(originalJournalReaders is not TomasAI.IFM.Application.Storage.EventSourceDb.IEsDailyCommittedJournalObserver)throw new InvalidDataException("FINANCIAL.ROOT.COMMITTED_JOURNAL_OBSERVER_REQUIRED");
   services.AddSingleton(originalJournalReaders);
  }
  var emulatorClock=new SnapshotFinancialEmulatorClock(clock,s.RunId,s.ControlGeneration,s.ClockGeneration);var scenario=emulatorClock.CreateScenario(emulator);observations.VerifyOwner(emulatorClock,emulator.AccountAlias);if(causal is not null)observations.RequireOriginalOwner(clock,owner,causal);else observations.RequireOriginalOwner(clock,owner);
  ServiceProvider? atrObserverProvider=null;
  try
  {
   if(caseSetup is not null){caseSetup.Validate();FinancialRootCaseSetupRegistration.Install(services,injector,environment,invocation,owner,clock,caseSetup.Blueprint,caseSetup.OpeningOperationId,caseSetup.OpeningSourceEventId,caseSetup.QualificationOperationId);}
   injector.RegisterInstance<ILogger>(logger);CoreServiceRegistration.RegisterServices(services,config,logger,environment,clock);if(establishedPostgres is null)resources.Install(services,verifiedPostgres,owner,transport);else resources.Install(services,establishedPostgres,owner,transport);
   if(causal is not null){resources.InstallFinancialCausality(services,clock,owner,causal,transport);FinancialRunOwnedNativeInput.Install(services,target.MutableDirectory,clock,owner,causal);FinancialCausalAuditRegistration.Install(services,profile,clock,owner,causal);}
   Ifm.SnapshotNormalEventTransport.OwnedNormalEventTransport.Install(services);FinancialRootPreparationServices.Install(services);FinancialRootAuditContexts.Install(services);
   FinancialOwnedMetadataPolicy? metadata=null;
   if(caseSetup is not null){if(causal is null||(preparation is null&&prepared is null)||WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl originalControl)throw new InvalidOperationException("FINANCIAL.METADATA.ACTUAL_ORIGINAL_ROLE_CONTROL_REQUIRED");metadata=new(s,owner,clock,causal,prepared?.Sources??preparation!.Sources,originalControl);services.RemoveAll<IParameterAccessPolicy>();services.AddSingleton<IParameterAccessPolicy>(metadata);}
   if(preparation is not null){services.RemoveAll<IEsDailyArchiveImportReader>();services.AddSingleton<IEsDailyArchiveImportReader>(preparation.Reader);services.RemoveAll<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IEsDailyDeploymentActivationGate>();services.AddSingleton<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IEsDailyDeploymentActivationGate>(preparation.Gate);}
   if(prepared is not null){services.RemoveAll<IEsDailyPreparedDeploymentScope>();services.AddSingleton<IEsDailyPreparedDeploymentScope>(prepared);FinancialPreparedRiskPolicy.Install(services,injector,prepared,config,clock);}
   services.RemoveAll<FuturesCashAccountingPolicy>();services.AddSingleton(new FuturesCashAccountingPolicy(emulator.FuturesCashPolicy));
   services.RemoveAll<EsDailyPaperOwner>();services.AddSingleton(p=>ActivatorUtilities.CreateInstance<EsDailyPaperOwner>(p,injector.GetInstance<ITradeBroker>(),new Func<FinancialAuthorityPreparation>(()=>injector.GetInstance<FinancialAuthorityPreparation>()),replay));
   if(prepared?.SelectedExitAtrSeed is not null||prepared?.RequiresEntryThresholdNativeCapture==true){services.RemoveAll<EsDailyNativeSessionIngress>();services.AddSingleton(p=>new EsDailyNativeSessionIngress(p.GetRequiredService<IActorSupervisor>(),p.GetRequiredService<IActorService>(),p.GetRequiredService<EsDailyIndicatorReceiptReader>(),clock,p.GetService<EsDailyInputRecoveryJournal>(),p.GetService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySourceReadStore>(),p.GetService<EsDailyPaperOwner>()){CaptureSelectedExitFacts=true});}
   var registry=new FinancialRootActorRegistry(prepared?.SelectedExitAtrSeed is not null);services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
   if(prepared?.SelectedExitAtrSeed is not null)FinancialRootAtrObserverCollection.Install(injector,()=> (atrObserverProvider??throw new InvalidOperationException("FINANCIAL.ROOT.ATR_OBSERVER_PROVIDER_NOT_BOUND")).GetRequiredService<TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.IFuturesAtrSourceObserver>());
   FinancialRootActorFactory.Install(services,injector,registry);
   var previous=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try
   {
    if(metadata is not null)injector.RegisterInstance<IParameterAccessPolicy>(metadata);
    if(prepared is not null)injector.RegisterInstance<IEsDailyPreparedDeploymentScope>(prepared);
    if(causal is not null){injector.RegisterInstance<IReplayCausalMessageTracker>(causal);injector.RegisterInstance<IReplayDurableEffectTracker>(causal);injector.RegisterInstance<IReplayDeferredWorkTracker>(causal);injector.RegisterInstance<IActorMessageOriginScope>(causal);injector.RegisterInstance<IActorMessageCompletionObserver>(causal);}
    if(preparation is not null){injector.RegisterInstance<IEsDailyArchiveImportReader>(preparation.Reader);injector.RegisterInstance<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IEsDailyDeploymentActivationGate>(preparation.Gate);}
    injector.RegisterInstance(scenario);injector.RegisterInstance<IEmulatorClock>(emulatorClock);
    injector.RegisterInstance<IActorRegistry>(registry);
    if(establishedPostgres is not null)injector.RegisterInstance<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(establishedPostgres);
    injector.RegisterSingleton<IEmulatorLedgerStore>(()=>new FileEmulatorLedgerStore(ledgerPath));
    injector.RegisterSingleton<EmulatorLedger>(()=>new(scenario,emulatorClock,injector.GetInstance<IEmulatorLedgerStore>(),observations));
    FinancialRootBrokerConstruction.Register(injector,()=>new InteractiveBrokersEmulatorTradeBroker(injector.GetInstance<IFrameworkOrderExecutionBroker>(),injector.GetInstance<IFrameworkBrokerAccount>(),logger,clock,replayObservationContext:observations,quoteIngressOwner:BrokerQuoteIngressOwner.NativeReplay));
   }
   finally{injector.Options.AllowOverridingRegistrations=previous;}
   FinancialRootBrokerResolution.RequireFactoryRegistrationClosure(injector);FinancialRootRestrictions.Close(services,injector);var descriptors=services.ToArray();
   var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});atrObserverProvider=provider;
   try
   {
    provider.UseSimpleInjector(injector);
    if(originalJournalReaders is TomasAI.IFM.Application.Storage.EventSourceDb.IEsDailyCommittedJournalObserver committedJournal)
    {
     var database=provider.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>().ActorEventSourceDb;
     if(!ReferenceEquals(database,provider.GetRequiredService<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>())||
        !ReferenceEquals(database,injector.GetInstance<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>()))throw new InvalidOperationException("FINANCIAL.ROOT.COMMITTED_JOURNAL_DATABASE_OWNER_SPLIT");
     if(database is not TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext actualDatabase)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_COMMITTED_JOURNAL_CONTEXT_REQUIRED");
     actualDatabase.InstallCommittedEventObserver(committedJournal.ObserveCommitted);
    }
    // Resolve the explicitly admitted normal source closure before sealing it. SimpleInjector
    // creates its legitimate Microsoft-DI crosswire registration on first resolution.
    var registrations=injector.GetCurrentRegistrations();
    if(metadata is not null&&(!ReferenceEquals(provider.GetRequiredService<IParameterAccessPolicy>(),metadata)||!ReferenceEquals(provider.GetRequiredService<IContainerInstance>().Resolve<IParameterAccessPolicy>(),metadata)))throw new InvalidOperationException("FINANCIAL.METADATA.NORMAL_OWNER_SPLIT");
    if(establishedPostgres is not null&&(!ReferenceEquals(provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(),establishedPostgres)||!ReferenceEquals(provider.GetRequiredService<IContainerInstance>().Resolve<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(),establishedPostgres)))throw new InvalidOperationException("FINANCIAL.ROOT.TRANSACTION_OWNER_SPLIT");
    if(!services.SequenceEqual(descriptors)||!injector.GetCurrentRegistrations().SequenceEqual(registrations))throw new InvalidOperationException("FINANCIAL.ROOT.REGISTRATIONS_CHANGED_AFTER_SEAL");
    var facade=new FinancialRootFacade(provider,injector,invocation,profile,owner,clock,replay,emulatorClock,ledgerPath,descriptors.Length,registrations.Length,registry,logger,observations,establishedPostgres,resources.Request);facade.BindPreparedHistoryInputs(preparation);facade.BindPreparedFillAtrInputs(prepared);provider.GetRequiredService<FinancialRootOpeningServices>().Bind(facade);if(originalJournalReaders is not null)facade.BindReadinessConsumedPackage(invocation.AdapterPackage,profile.Manifest.ProfileId);return facade;
   }
   catch(Exception primary){FinancialRootConstructionPrimaryFailure.Preserve(invocation.Worker.MutableDirectory,"ProviderComposition",primary);try{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();}catch(Exception cleanup){primary.Data["RootProviderCleanupFailure"]=cleanup.ToString();}throw;}
  }
  catch(Exception primary){FinancialRootConstructionPrimaryFailure.Preserve(invocation.Worker.MutableDirectory,"InjectorComposition",primary);try{injector.DisposeAsync().AsTask().GetAwaiter().GetResult();}catch(Exception cleanup){primary.Data["RootInjectorCleanupFailure"]=cleanup.ToString();}throw;}
 }
}





