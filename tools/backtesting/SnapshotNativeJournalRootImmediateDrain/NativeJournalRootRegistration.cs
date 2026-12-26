using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotNativeJournalRoot;

/// <summary>Separate source-only candidate root. No generic service resolver or caller override is
/// returned. Normal registration/repositories/projector remain genuine; financial resolutions are closed.</summary>
public static class NativeJournalRootRegistration
{
 public static string InboxPrefix(Guid run,long generation)=>"_INBOX.IFM_NATIVE_JOURNAL."+run.ToString("N")+"."+generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
 public static NativeJournalClosedRoot Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  NativeJournalSourceScope scope,AttemptSupervisor owner,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,
  IMarketSessionCalendar calendar,NormalAuditPrivateBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,
  EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits)
 {
  owner.RequireAdmission();causal.RequireBinding(clock,barrier);scope.ReadLimits.Validate();
  NativeJournalPoolBinding.RequirePairedProof(verified,resources,owner);
  var capability=SnapshotProfileEffects.Resolve(EsDailyProfile.FeedIntegration,effects,effects.ContentHash,limits);
  if(capability.AllowFinancialCommit||environment.EnvironmentName is not("Development" or "Production")||
   input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||input["AppSettings:Fmp:Enabled"]!="false"||
   input["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]!="true"||resources.Request.RunId!=scope.RunId||
   resources.Request.Generation!=scope.Generation||resources.Request.RequestSha256!=owner.Identity.SubmittedRequestSha256||
   resources.Resources.Sha256!=owner.Profile.Sha256||clock.Identity.RunId!=scope.RunId||clock.Identity.Generation!=scope.Generation||clock.WorkerGenerationId!=scope.NativeEpoch)
   throw new InvalidDataException("NATIVE.JOURNAL.CLOSED_NONFINANCIAL_ROOT_SCOPE_REQUIRED");
  var config=new ConfigurationManager();foreach(var pair in input.AsEnumerable())config[pair.Key]=pair.Value;
  NativeJournalReplayAuditConfiguration.Apply(config);
  var mutable=resources.Request.Validate().MutableDirectory;
  config["Backtesting:MutableDirectory"]=mutable;
  foreach(var path in BacktestingRunStoragePaths.Create(mutable))config[path.Key]=path.Value;
  BacktestingRunStoragePaths.Require(config,mutable);
  config["Actors:RealtimeMailboxes:Directory"]=Path.Combine(mutable,"journal-source-mailboxes");
  config["ResidentActorPilots:FuturesItiJournalDirectory"]=Path.Combine(mutable,"journal-unused-iti-wal");
  var services=new ServiceCollection();var injector=new Container();
  services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);
  services.AddSingleton(config);services.AddSingleton<IHostEnvironment>(environment);NativeJournalLoggerBinding.Install(services,logger);services.AddLogging();services.AddSingleton<TimeProvider>(clock);
  services.AddSingleton(calendar);services.AddSingleton(causal);services.AddSingleton<IActorMessageOriginScope>(causal);services.AddSingleton<IActorMessageCompletionObserver>(causal);
  services.AddSingleton<IReplayCausalMessageTracker>(causal);services.AddSingleton<IReplayDurableEffectTracker>(causal);
  services.AddSingleton<IReplayDeferredWorkTracker>(causal);services.AddSingleton<IReplayClockBinding>(causal);services.AddSingleton<IReplayPendingWorkDiagnostics>(causal);
  try{
   CoreServiceRegistration.RegisterServices(services,config,logger,environment,clock);
   NormalSourcePrivateResources.Install(services,resources,transport,verified,environment.EnvironmentName,owner.PhysicalTime,clock,causal);
   NativeJournalPoolBinding.Install(services,resources);
   NatsAuditSocketProfile.Configure(resources.Provisioning.NatsProcessIdentity!.ServerId,resources.Provisioning.RuntimePrincipal,resources.Provisioning.NatsAccount,InboxPrefix(scope.RunId,scope.Generation));
   // Reassert these ORIGINAL source owners after normal registration, before either provider is built.
   services.RemoveAll<TimeProvider>();services.AddSingleton<TimeProvider>(clock);services.RemoveAll<IMarketSessionCalendar>();services.AddSingleton(calendar);
   var registry=new NativeJournalActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
   var overriding=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try{injector.RegisterInstance<IActorRegistry>(registry);}finally{injector.Options.AllowOverridingRegistrations=overriding;}
   NativeJournalRootRestrictions.Close(services,injector);
   var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
   try{
    provider.UseSimpleInjector(injector);
    var actor=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(actor);
    var source=new NativeJournalSourceActorOwner(actor,provider.GetRequiredService<IActorService>(),provider.GetRequiredService<IDbContextFactory>(),calendar,owner,clock,registry,scope,logger);
    return new(provider,injector,source,actor,scope,clock,owner,registry);
   }catch{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
  }catch{injector.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
 }
}

