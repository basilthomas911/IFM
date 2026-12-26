using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
namespace Ifm.SnapshotNativeCoreSources;

/// <summary>Six explicit context aliases across the normal MS-DI/SimpleInjector boundary.
/// No generic provider is exposed, no actor is started, and no financial registration is changed.</summary>
public sealed class NativeFeedActorContextBridge
{
 readonly ReplayTimeProvider clock;readonly object gate=new();IServiceProvider? attached;
 readonly Type[] aliases=[typeof(FuturesItiSignalRealtimeContext),typeof(IFuturesItiSignalRealtimeContext),
  typeof(IRealtimeActorContext<FuturesItiSignalRealtimeActor>),typeof(FuturesItiSignalEventContext),
  typeof(IFuturesItiSignalEventContext),typeof(IEventActorContext<FuturesItiSignalEventActor>)];
 NativeFeedActorContextBridge(ReplayTimeProvider clock)=>this.clock=clock;
 public static NativeFeedActorContextBridge Install(IServiceCollection services,Container injector,ReplayTimeProvider clock)
 {
  if(injector.IsLocked||services.Count>4096||services.Any(x=>x.ServiceType==typeof(NativeFeedActorContextBridge)))
   throw new InvalidOperationException("FEED.CONTEXT.BEFORE_BUILD_SINGLE_INSTALL_REQUIRED");
  var bridge=new NativeFeedActorContextBridge(clock);services.AddSingleton(bridge);
  services.Replace(ServiceDescriptor.Singleton<FuturesItiSignalRealtimeContext>(p=>new(p.GetRequiredService<IActorSupervisor>(),p.GetRequiredService<IMarketDataApi>(),
   p.GetRequiredService<LivePipelineEvidence>(),p.GetRequiredService<FuturesItiSignalRuntimeTelemetry>(),p.GetRequiredService<ILogger<FuturesItiSignalRealtimeActor>>(),
   p.GetService<FuturesItiIngressRecovery>(),p.GetRequiredService<IEsDailyOrderedSourceConsumer>(),p.GetRequiredService<TimeProvider>())));
  services.Replace(ServiceDescriptor.Singleton<FuturesItiSignalEventContext>(p=>new(p.GetRequiredService<IActorSupervisor>(),p.GetRequiredService<IStatusConsoleWriter>(),
   p.GetRequiredService<ILogger<FuturesItiSignalEventActor>>(),p.GetRequiredService<IIntrinsicTimeWorkflowStartPolicy>(),p.GetRequiredService<FuturesItiSignalRuntimeTelemetry>())));
  foreach(var alias in bridge.aliases.Where(x=>x!=typeof(FuturesItiSignalRealtimeContext)&&x!=typeof(FuturesItiSignalEventContext)))
   services.Replace(ServiceDescriptor.Singleton(alias,p=>p.GetRequiredService(alias==typeof(IFuturesItiSignalEventContext)||alias==typeof(IEventActorContext<FuturesItiSignalEventActor>)?typeof(FuturesItiSignalEventContext):typeof(FuturesItiSignalRealtimeContext))));
  var previous=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
  try{foreach(var alias in bridge.aliases){var captured=alias;injector.Register(captured,()=>bridge.Resolve(captured),Lifestyle.Singleton);injector.GetRegistration(captured,false)!.Registration.SuppressDisposal=true;}}
  finally{injector.Options.AllowOverridingRegistrations=previous;}
  return bridge;
 }
 object Resolve(Type type){IServiceProvider provider;lock(gate)provider=attached??throw new InvalidOperationException("FEED.CONTEXT.PROVIDER_NOT_ATTACHED");return provider.GetRequiredService(type);}
 public void AttachBeforeIntegration(IServiceProvider originalProvider)
 {
  lock(gate)
  {
   if(attached is not null||!ReferenceEquals(originalProvider.GetRequiredService<TimeProvider>(),clock)||
    !ReferenceEquals(originalProvider.GetRequiredService<IEsDailyOrderedSourceConsumer>(),originalProvider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeIntake>()))
    throw new InvalidOperationException("FEED.CONTEXT.EXACT_SOURCE_PROVIDER_REQUIRED");
   attached=originalProvider;
  }
 }
 public NativeFeedActorContextInspection InspectAfterIntegration()
 {
  IServiceProvider provider;lock(gate)provider=attached??throw new InvalidOperationException("FEED.CONTEXT.PROVIDER_NOT_ATTACHED");
  return NativeFeedActorContextBindings.Require(provider,provider.GetRequiredService<FuturesItiSignalRealtimeContext>(),provider.GetRequiredService<FuturesItiSignalEventContext>(),clock);
 }
}
