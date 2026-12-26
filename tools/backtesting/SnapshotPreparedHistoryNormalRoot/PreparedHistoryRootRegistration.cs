using TomasAI.IFM.Application.Backtesting.Replay;
using Ifm.SnapshotNormalEventTransport;
using TomasAI.IFM.Shared.EventModelActor;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotNormalQualification;
using Ifm.SnapshotPreparedHistoryOwner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedHistoryRootAdmission(int Version,bool RootAdmitted,Guid RunId,long ControlGeneration,Guid ClockGeneration,string OriginalSourceRecipeSha256);
public static class PreparedHistoryRootRegistration
{
 public static PreparedHistoryRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,PreparedHistoryRootAdmission admission,TimeProvider clock,AttemptSupervisor owner,FinancialPrivateResourceBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,PreparedReadOnlySourceScope sources,PinnedOriginalPreparedArchiveReader reader,PreparedHistoryAssignedOnlyGate gate)
  =>throw new InvalidOperationException("PREPARED.ROOT.EXPLICIT_CAUSAL_CLOCK_OWNER_REQUIRED");
 public static PreparedHistoryRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,PreparedHistoryRootAdmission admission,ReplayTimeProvider clock,AttemptSupervisor owner,FinancialPrivateResourceBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,PreparedReadOnlySourceScope sources,PinnedOriginalPreparedArchiveReader reader,PreparedHistoryAssignedOnlyGate gate,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal)
 {
  causal.RequireBinding(clock,barrier);
  if(clock.Identity.RunId!=admission.RunId||clock.Identity.Generation!=admission.ControlGeneration||clock.WorkerGenerationId!=admission.ClockGeneration)throw new InvalidDataException("PREPARED.ROOT.EXACT_CONTROL_AND_CLOCK_GENERATION_REQUIRED");
  if(admission.Version!=1||environment.EnvironmentName!="Backtesting"||input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||input["AppSettings:Fmp:Enabled"]!="false"||admission.RunId!=owner.Identity.RunId||admission.ControlGeneration!=owner.Identity.Generation||clock is not IMessageFrameClockIdentity identity||identity.RunId!=admission.RunId||identity.Generation!=admission.ClockGeneration||sources.Receipt.RunId!=admission.RunId||sources.Receipt.ControlGeneration!=admission.ControlGeneration||sources.Receipt.SourceGeneration!=admission.ClockGeneration||sources.Receipt.RecipeSha256!=admission.OriginalSourceRecipeSha256)throw new InvalidDataException("PREPARED.ROOT.EXPLICIT_ORIGINAL_NONFINANCIAL_SCOPE_REQUIRED");
  sources.RequireCurrent();reader.RequireReadOnlyRoute(clock,sources,admission.RunId,admission.ClockGeneration);var config=new ConfigurationManager();foreach(var p in input.AsEnumerable())config[p.Key]=p.Value;
  var mutable=resources.Request.Validate().MutableDirectory;config["Backtesting:MutableDirectory"]=mutable;foreach(var path in BacktestingRunStoragePaths.Create(mutable))config[path.Key]=path.Value;config["TradeBroker:Emulator:LedgerPath"]=Path.Combine(mutable,"forbidden-preparation-ledger.json");config["Actors:RealtimeMailboxes:Directory"]=Path.Combine(mutable,"preparation-mailboxes");
  var diagnostics=new PreparedRootDiagnostics(logger);var actualLogger=(ILogger)diagnostics;
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton<IHostEnvironment>(environment);services.AddSingleton<TimeProvider>(clock);services.AddLogging(builder=>builder.AddProvider(diagnostics));services.AddSingleton(diagnostics);services.AddSingleton<ILogger>(actualLogger);
  try
  {
   injector.RegisterInstance<ILogger>(actualLogger);CoreServiceRegistration.RegisterServices(services,config,actualLogger,environment,clock);resources.Install(services,verified,owner,transport);resources.InstallPreparedPool(services,verified,owner);PreparedLogicalPrivateTransport.Install(services,resources,owner,clock,barrier,causal,transport);OwnedNormalEventTransport.Install(services);PreparedManualOwningServices.Install(services);
   var metadataAccess=new OwnedPreparationParameterAccessPolicy(owner,clock,causal,sources,resources.Request);services.RemoveAll<IParameterAccessPolicy>();services.AddSingleton<IParameterAccessPolicy>(metadataAccess);
   var registry=new PreparedHistoryActorRegistry();_=PreparedHistoryRequestRoutes.Inspect(registry);services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);services.RemoveAll<IEsDailyArchiveImportReader>();services.AddSingleton<IEsDailyArchiveImportReader>(reader);services.RemoveAll<IEsDailyDeploymentActivationGate>();services.AddSingleton<IEsDailyDeploymentActivationGate>(gate);
   var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try{injector.RegisterInstance<IParameterAccessPolicy>(metadataAccess);injector.RegisterInstance<IActorMessageOriginScope>(causal);injector.RegisterInstance<IActorMessageCompletionObserver>(causal);injector.RegisterInstance<IReplayCausalMessageTracker>(causal);injector.RegisterInstance<IReplayDurableEffectTracker>(causal);injector.RegisterInstance<IReplayDeferredWorkTracker>(causal);injector.RegisterInstance<IPostgresEventTransaction>(verified);injector.RegisterInstance<IActorRegistry>(registry);injector.RegisterInstance<IEsDailyArchiveImportReader>(reader);injector.RegisterInstance<IEsDailyDeploymentActivationGate>(gate);}finally{injector.Options.AllowOverridingRegistrations=old;}
   PreparedRootRestrictions.Close(services,injector);var descriptors=services.ToArray();var registrations=injector.GetCurrentRegistrations();var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
   try{provider.UseSimpleInjector(injector);if(!ReferenceEquals(provider.GetRequiredService<IPostgresEventTransaction>(),verified)||!ReferenceEquals(provider.GetRequiredService<IContainerInstance>().Resolve<IPostgresEventTransaction>(),verified))throw new InvalidOperationException("PREPARED.ROOT.TRANSACTION_OWNER_SPLIT");if(!ReferenceEquals(provider.GetRequiredService<IParameterAccessPolicy>(),metadataAccess)||!ReferenceEquals(provider.GetRequiredService<IContainerInstance>().Resolve<IParameterAccessPolicy>(),metadataAccess))throw new InvalidOperationException("PREPARED.ROOT.METADATA_ACCESS_OWNER_SPLIT");if(!services.SequenceEqual(descriptors)||!injector.GetCurrentRegistrations().SequenceEqual(registrations))throw new InvalidOperationException("PREPARED.ROOT.REGISTRATIONS_CHANGED");return new(provider,injector,admission,clock,owner,sources,reader,gate,registry,actualLogger,resources.Request);}catch{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
  }
  catch{injector.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
 }
}
