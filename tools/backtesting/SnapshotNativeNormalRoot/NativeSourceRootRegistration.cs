using Ifm.SnapshotNativeCoreSources;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeRawTickStore;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Application.Contracts.Portfolio;
namespace Ifm.SnapshotNativeNormalRoot;

public sealed record NativeSourceRootOptions(int MaximumStartupConcurrency,int TickPublisherCapacity,NativeTickStoreLimits RawTicks);

/// <summary>Separate explicit source-only normal composition. No general override callback/provider
/// is returned. Actual public RegisterServices is retained; financial/host resolution is closed.</summary>
public static class NativeSourceRootRegistration
{
 public static NativeSourceRootFacade Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,
  NativeFeedOwnedRequest request,AttemptSupervisor owner,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,
  IMarketSessionCalendar calendar,EsDailySnapshotNonfinancialRoleOptions role,NativeSourceRootOptions options,
  NormalAuditPrivateBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,
  Action<EsDailySnapshotOpeningReceipt> observePrepared,NativeOriginalHistoryAuthority? originalHistory=null)
 {
  owner.RequireAdmission();options.RawTicks.Validate();
  if(environment.EnvironmentName is not("Development" or "Production")||input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||
   input["AppSettings:Fmp:Enabled"]!="false"||input["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]!="true"||
   options.MaximumStartupConcurrency is <1 or >8||options.TickPublisherCapacity<1||options.TickPublisherCapacity>owner.Profile.QueueItems||
   resources.Request.RunId!=request.RunId||resources.Request.Generation!=request.Generation||resources.Request.RequestSha256!=request.SubmittedRequestSha256||resources.Resources.Sha256!=owner.Profile.Sha256)
   throw new InvalidDataException("SOURCE_ROOT.EXPLICIT_NONFINANCIAL_ORIGINAL_SCOPE_REQUIRED");
  causal.RequireBinding(clock,barrier);
  var config=new ConfigurationManager();foreach(var pair in input.AsEnumerable())config[pair.Key]=pair.Value;
  config["ResidentActorPilots:FuturesItiOrderedIntakeEnabled"]="true";
  config["Actors:RealtimeMailboxes:Directory"]=Path.Combine(request.MutableDirectory,"source-mailboxes");
  config["ResidentActorPilots:FuturesItiJournalDirectory"]=Path.Combine(request.MutableDirectory,"source-iti-journal");
  config["RawFuturesStorage:Directory"]=Path.Combine(request.MutableDirectory,"source-raw-futures");
  config["MarketData:FuturesEodHistorySpoolPath"]=Path.Combine(request.MutableDirectory,"source-eod-spool");
  foreach(var family in new[]{"FuturesOptionRouting","FuturesRouting","DailyFuturesExit","WorkflowInitialization","WorkflowComposition","WorkflowMarketCondition","WorkflowReservation","WorkflowCompositionFunction","WorkflowSelectionFunction","WorkflowAssessmentFunction","WorkflowRegimeFunction","WorkflowPublication","TradeSessionBar","ItiIngress","TdiResult","IronCondorPosition"})
   config["AppSettings:"+family+"Recovery:Directory"]=Path.Combine(request.MutableDirectory,"source-recovery",family);
  var services=new ServiceCollection();var injector=new Container();
  services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddLogging();
  var scheduler=new ReplayBusinessScheduler(clock,barrier,causal);var schedules=new BoundedNativeBusinessSchedules(scheduler,clock,request.Source.MaximumTimerCallbacks);
  try
  {
   CoreServiceRegistration.RegisterServices(services,config,logger,environment,clock);
   services.TryAddSingleton<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>(_=>injector.GetInstance<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>());
   var auditRegistration=injector.GetCurrentRegistrations().Single(p=>p.ServiceType==typeof(IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>));
   auditRegistration.Registration.SuppressDisposal=true;
   services.RemoveAll<IPortfolioFundOrderReader>();services.AddSingleton<IPortfolioFundOrderReader>(new DenyPortfolioFundOrderReader());
   var identity=NormalSourcePrivateResources.Install(services,resources,transport,verified,environment.EnvironmentName,owner.PhysicalTime,clock,causal);
   // Defaults have never been instantiated. These exact owning leaves are replaced once in this closed profile.
   Type[] replaced=[typeof(TimeProvider),typeof(EsDailyFactOnlyNativeMemory),typeof(EsDailyFactOnlyNativeIntake),typeof(EsDailySnapshotMarketMemory),typeof(EsDailyEmaProvenanceMemory),
    typeof(IEsDailyOrderedSourceConsumer),typeof(IFuturesMarketSourceObserver),typeof(IFuturesAtrSourceObserver),typeof(IFuturesEmaSourceObserver),
    typeof(ReplayCausalWorkRegistry),typeof(IReplayBusinessScheduler),typeof(IActorMessageOriginScope),typeof(IActorMessageCompletionObserver),
    typeof(IReplayCausalMessageTracker),typeof(IReplayDurableEffectTracker),typeof(IReplayDeferredWorkTracker),typeof(IReplayClockBinding),typeof(IReplayPendingWorkDiagnostics)];
   foreach(var type in replaced)services.RemoveAll(type);
   services.AddOwnedNativeCoreSources(config,request,clock,barrier,causal,schedules,calendar,owner,role,observePrepared);
   if(originalHistory is{} history){
    if(history.TargetValueDate!=request.Source.ValueDate)throw new InvalidDataException("SOURCE_ROOT.HISTORY_TARGET_VALUE_DATE");
    var reader=new NativeSourceArchiveImportReader(history,owner,clock,calendar);services.RemoveAll<IEsDailyArchiveImportReader>();services.AddSingleton<IEsDailyArchiveImportReader>(reader);
    var allow=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;try{injector.RegisterInstance<IEsDailyArchiveImportReader>(reader);}finally{injector.Options.AllowOverridingRegistrations=allow;}
   }
   INativeFeedSourceActorRegistry registry=originalHistory is null?new NativeFeedSourceRootActorRegistry():new NativeOriginalHistoryActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
   var holder=new NativeSourceApiHolder();services.RemoveAll<IMarketDataApi>();services.AddSingleton<IMarketDataApi>(_=>holder.Required());
   var contexts=NativeFeedActorContextBridge.Install(services,injector,clock);
   var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try{injector.RegisterInstance<IActorRegistry>(registry);}finally{injector.Options.AllowOverridingRegistrations=old;}
   NativeSourceRootRestrictions.Close(services,injector);
   var descriptors=services.ToArray();var registrations=injector.GetCurrentRegistrations();
   var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
   try
   {
    contexts.AttachBeforeIntegration(provider);provider.UseSimpleInjector(injector);
    if(!services.SequenceEqual(descriptors)||!injector.GetCurrentRegistrations().SequenceEqual(registrations))throw new InvalidOperationException("SOURCE_ROOT.REGISTRATIONS_CHANGED_AFTER_SEAL");
    return new(provider,injector,holder,registry,contexts,scheduler,request,owner,clock,barrier,causal,calendar,options,identity,verified,logger);
   }
   catch{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
  }
  catch{scheduler.Dispose();injector.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
 }
}
internal sealed class NativeSourceApiHolder
{
 IMarketDataApi? actual;
 public void Attach(IMarketDataApi api){if(Interlocked.CompareExchange(ref actual,api,null)is not null)throw new InvalidOperationException("SOURCE_ROOT.API_ALREADY_ATTACHED");}
 public IMarketDataApi Required()=>Volatile.Read(ref actual)??throw new InvalidOperationException("SOURCE_ROOT.GENUINE_NATIVE_API_NOT_ATTACHED");
}
