using Ifm.SnapshotNativeFeedOwner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using SimpleInjector;
namespace Ifm.SnapshotNativeCoreSources.UnitTests;
public sealed class NativeCoreBindingTests
{
 [Fact]public void Source_root_adds_only_actual_readonly_preparation_query_owners_to_the_eighteen_source_actors()
 {
  var source=new NativeFeedSourceActorRegistry().ImplementationTypes;var root=new NativeFeedSourceRootActorRegistry();
  Assert.Equal(23,root.ActorTypes.Length);var extra=root.ImplementationTypes.Except(source).Select(t=>t.Name).Order().ToArray();
  Assert.All(root.ActorTypes,t=>Assert.Equal(typeof(IActor<>),t.GetGenericTypeDefinition()));
  Assert.Equal(root.ImplementationTypes,root.ActorTypes.Select(t=>t.GetGenericArguments()[0]));
  Assert.Equal(new[]{"DownloadLogQueryActor","EconomicCalendarQueryActor","FuturesContractQueryActor","MarketDataQueryActor","ParameterSetQueryActor"},extra);
  Assert.DoesNotContain(root.ActorTypes,t=>t.FullName!.Contains("Portfolio")||t.Name.Contains("Broker")||t.Name.Contains("ParameterSetCommand"));
  var exposed=root.ActorTypes;exposed[0]=typeof(string);Assert.DoesNotContain(typeof(string),root.ActorTypes);root.RequireExact(root);
 }
 [Fact]public void Source_runtime_rejects_an_unowned_supervisor_before_any_startup_or_consumer_call()
 {
  using var f=new Fixture();f.Bind();using var injector=new Container();injector.Options.EnableAutoVerification=false;
  var contexts=NativeFeedActorContextBridge.Install(f.Services,injector,f.Clock);var supervisor=Substitute.For<IActorSupervisor>();
  Assert.Throws<InvalidDataException>(()=>new NativeFeedSourceActorRuntime(supervisor,new NativeFeedSourceActorRegistry(),contexts,f.Owner,NullLogger.Instance,1));
  Assert.Empty(supervisor.ReceivedCalls());
 }
 [Fact]public void Actual_SimpleInjector_and_Microsoft_context_aliases_resolve_the_same_normal_typed_contexts()
 {
  using var f=new Fixture();f.Bind();using var injector=new Container();injector.Options.EnableAutoVerification=false;
  var supervisor=Substitute.For<IActorSupervisor>();var resolver=Substitute.For<IContainerInstance>();supervisor.Container.Returns(resolver);
  f.Services.AddSingleton(supervisor);f.Services.AddSingleton(Substitute.For<IMarketDataApi>());f.Services.AddSingleton(new LivePipelineEvidence(f.Clock));
  f.Services.AddSingleton(new FuturesItiSignalRuntimeTelemetry(f.Clock));f.Services.AddSingleton(Substitute.For<IStatusConsoleWriter>());f.Services.AddSingleton(Substitute.For<IIntrinsicTimeWorkflowStartPolicy>());
  var bridge=NativeFeedActorContextBridge.Install(f.Services,injector,f.Clock);using var provider=f.Services.BuildServiceProvider();
  resolver.Resolve<IEsDailyLiveCompletionIngress>().Returns(provider.GetRequiredService<IEsDailyLiveCompletionIngress>());
  bridge.AttachBeforeIntegration(provider);
  Assert.Same(provider.GetRequiredService<FuturesItiSignalRealtimeContext>(),injector.GetInstance<IRealtimeActorContext<FuturesItiSignalRealtimeActor>>());
  Assert.Same(provider.GetRequiredService<FuturesItiSignalRealtimeContext>(),injector.GetInstance<IFuturesItiSignalRealtimeContext>());
  Assert.Same(provider.GetRequiredService<FuturesItiSignalEventContext>(),injector.GetInstance<IEventActorContext<FuturesItiSignalEventActor>>());
  Assert.Same(provider.GetRequiredService<FuturesItiSignalEventContext>(),injector.GetInstance<IFuturesItiSignalEventContext>());
  Assert.False(bridge.InspectAfterIntegration().ActorsStarted);
  Assert.Throws<InvalidOperationException>(()=>bridge.AttachBeforeIntegration(provider));
  Assert.DoesNotContain(supervisor.ReceivedCalls(),call=>call.GetMethodInfo().Name is "StartAsync" or "StartConsumersAsync");
 }
 [Fact]public void Bridge_requires_original_provider_and_single_prebuild_install_without_starting_source_actors()
 {
  using var f=new Fixture();f.Bind();using var injector=new Container();injector.Options.EnableAutoVerification=false;
  var bridge=NativeFeedActorContextBridge.Install(f.Services,injector,f.Clock);
  Assert.Throws<InvalidOperationException>(()=>bridge.InspectAfterIntegration());
  Assert.Throws<InvalidOperationException>(()=>NativeFeedActorContextBridge.Install(f.Services,injector,f.Clock));
  var foreign=new ServiceCollection();foreign.AddSingleton(TimeProvider.System);using var provider=foreign.BuildServiceProvider();
  Assert.Throws<InvalidOperationException>(()=>bridge.AttachBeforeIntegration(provider));Assert.False(injector.IsLocked);
 }
 [Fact]public void Source_family_contains_real_normal_actors_without_assembly_scanned_financial_or_optional_display_actors()
 {
  var registry=new NativeFeedSourceActorRegistry();var actual=registry.ImplementationTypes;Assert.Equal(18,actual.Length);Assert.Equal(18,actual.Distinct().Count());
  Assert.All(actual,type=>Assert.True(typeof(IActor).IsAssignableFrom(type)));
  Assert.Contains(typeof(FuturesItiSignalRealtimeActor),actual);Assert.Contains(typeof(FuturesItiSignalEventActor),actual);
  Assert.Contains(actual,type=>type.Name=="TickAggregationRealtimeActor");Assert.Contains(actual,type=>type.Name=="FuturesTradeSessionBarSignalRealtimeActor");
  Assert.Contains(actual,type=>type.Name=="FuturesEmaSignalRealtimeActor");Assert.Contains(actual,type=>type.Name=="FuturesAtrSignalRealtimeActor");
  Assert.DoesNotContain(actual,type=>(type.FullName??"").Contains("Portfolio")||(type.FullName??"").Contains("Strategy.Workflow")||type.Name.Contains("Option")||type.Name.Contains("Outlook"));
  registry.RequireExact(registry);
 }
 [Fact]public void Source_family_cannot_be_expanded_by_mutating_returned_array_or_substituting_an_equivalent_registry()
 {
  var registry=new NativeFeedSourceActorRegistry();var list=registry.ActorTypes;list[0]=typeof(string);Assert.DoesNotContain(typeof(string),registry.ActorTypes);
  var foreign=Substitute.For<IActorRegistry>();foreign.ActorTypes.Returns(registry.ActorTypes);
  Assert.Throws<InvalidOperationException>(()=>registry.RequireExact(foreign));registry.RequireExact(registry);
 }
 [Fact]public async Task Normal_source_cycles_register_once_and_are_awaited_inside_the_actual_business_frame()
 {
  using var f=new Fixture();f.Bind();using var services=f.Services.BuildServiceProvider();var cycles=services.GetRequiredService<NativeFeedCoreSourceCycles>();
  Assert.Throws<InvalidOperationException>(()=>cycles.RegisterAtBusinessStart(f.Schedules,f.Clock));Assert.Empty(f.Scheduler.RegisteredOwners);
  f.Clock.AdvanceClockTo(f.Request.BusinessStartUtc);using var registration=cycles.RegisterAtBusinessStart(f.Schedules,f.Clock);
  Assert.Equal(new[]{"EsDailyEmaProvenanceOwner","EsDailySnapshotPreparationOwner"},f.Scheduler.RegisteredOwners);
  Assert.Throws<InvalidOperationException>(()=>cycles.RegisterAtBusinessStart(f.Schedules,f.Clock));
  var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
  using(f.Clock.EnterReplayFrame(f.Request.RunId,f.Request.NativeEpoch,root.FrameId))await f.Scheduler.DispatchDueAsync(root,default);
  Assert.Contains((f.Request.Source.Contract,f.Request.Source.ValueDate),services.GetRequiredService<EsDailySnapshotPreparationMemory>().Requests());
  Assert.Null(services.GetRequiredService<EsDailySnapshotPreparationMemory>().Read(f.Request.Source.Contract,f.Request.Source.ValueDate,long.MaxValue));
  root.CompleteAfterDurableEffectsRegistered();registration.Dispose();Assert.Empty(f.Scheduler.RegisteredOwners);
  Assert.Throws<InvalidOperationException>(()=>cycles.RegisterAtBusinessStart(f.Schedules,f.Clock));
 }
 [Fact]public void Partial_source_schedule_conflict_rolls_back_its_registration_and_cannot_reset_the_attempt()
 {
  using var f=new Fixture();f.Bind();using var services=f.Services.BuildServiceProvider();var cycles=services.GetRequiredService<NativeFeedCoreSourceCycles>();
  f.Clock.AdvanceClockTo(f.Request.BusinessStartUtc);
  using var existing=f.Schedules.Schedule("EsDailyEmaProvenanceOwner",TimeSpan.FromSeconds(1),Timeout.InfiniteTimeSpan,_=>ValueTask.CompletedTask);
  Assert.Throws<InvalidOperationException>(()=>cycles.RegisterAtBusinessStart(f.Schedules,f.Clock));
  Assert.Equal(new[]{"EsDailyEmaProvenanceOwner"},f.Scheduler.RegisteredOwners);existing.Dispose();
  Assert.Throws<InvalidOperationException>(()=>cycles.RegisterAtBusinessStart(f.Schedules,f.Clock));Assert.Empty(f.Scheduler.RegisteredOwners);
 }
 [Theory][InlineData("Exact")][InlineData("DefaultClock")][InlineData("MissingFactOwner")][InlineData("ForeignIngress")]
 public void Real_context_bridge_is_verified_before_any_actor_or_source_start(string shape)
 {
  using var f=new Fixture();f.Bind();using var services=f.Services.BuildServiceProvider();
  var supervisor=Substitute.For<IActorSupervisor>();var container=Substitute.For<IContainerInstance>();supervisor.Container.Returns(container);
  var actual=services.GetRequiredService<IEsDailyLiveCompletionIngress>();
  container.Resolve<IEsDailyLiveCompletionIngress>().Returns(shape=="ForeignIngress"?Substitute.For<IEsDailyLiveCompletionIngress>():actual);
  var telemetry=new FuturesItiSignalRuntimeTelemetry(f.Clock);
  var realtime=new FuturesItiSignalRealtimeContext(supervisor,Substitute.For<IMarketDataApi>(),new LivePipelineEvidence(f.Clock),telemetry,
   NullLogger<FuturesItiSignalRealtimeActor>.Instance,esDailySourceConsumer:shape=="MissingFactOwner"?null:services.GetRequiredService<IEsDailyOrderedSourceConsumer>(),
   businessClock:shape=="DefaultClock"?null:f.Clock);
  var completion=new FuturesItiSignalEventContext(supervisor,Substitute.For<IStatusConsoleWriter>(),NullLogger<FuturesItiSignalEventActor>.Instance,
   Substitute.For<IIntrinsicTimeWorkflowStartPolicy>(),telemetry);
  if(shape=="Exact")
  {var receipt=NativeFeedActorContextBindings.Require(services,realtime,completion,f.Clock);Assert.False(receipt.ActorsStarted);Assert.False(receipt.SourceDelivered);
   Assert.Contains(nameof(EsDailyFactOnlyNativeIntake),receipt.SourceOwner);Assert.Contains(nameof(EsDailyLiveSnapshotIngress),receipt.CompletionIngress);}
  else Assert.Throws<InvalidOperationException>(()=>NativeFeedActorContextBindings.Require(services,realtime,completion,f.Clock));
  Assert.DoesNotContain(supervisor.ReceivedCalls(),call=>call.GetMethodInfo().Name is "StartAsync" or "StartConsumersAsync");
 }
 [Fact]public void Actual_normal_capture_shared_workflow_and_fact_only_owners_share_one_clock_and_memories()
 {
  using var f=new Fixture();var original=f.Owner.Identity;f.Bind();using var p=f.Services.BuildServiceProvider();
  Assert.Same(f.Clock,p.GetRequiredService<TimeProvider>());Assert.Same(f.Causal,p.GetRequiredService<IReplayClockBinding>());Assert.Same(f.Causal,p.GetRequiredService<IActorMessageOriginScope>());
  Assert.Same(p.GetRequiredService<EsDailyFactOnlyNativeIntake>(),p.GetRequiredService<IEsDailyOrderedSourceConsumer>());
  Assert.Same(p.GetRequiredService<EsDailySnapshotMarketMemory>(),p.GetRequiredService<IFuturesMarketSourceObserver>());
  Assert.Same(p.GetRequiredService<EsDailySnapshotMarketMemory>(),p.GetRequiredService<IFuturesAtrSourceObserver>());
  Assert.Same(p.GetRequiredService<EsDailyEmaProvenanceMemory>(),p.GetRequiredService<IFuturesEmaSourceObserver>());
  Assert.IsType<EsDailyPreparedSnapshotSourceReader>(p.GetRequiredService<IEsDailySnapshotSourceViewReader>());
  Assert.IsType<EsDailyLiveSnapshotIngress>(p.GetRequiredService<IEsDailyLiveCompletionIngress>());
  Assert.IsType<EsDailySnapshotWorkflow>(p.GetRequiredService<IEsDailySnapshotCommandConsumer>());
  Assert.NotNull(p.GetRequiredService<NativeFeedCoreSourceCycles>());Assert.Equal(original,f.Owner.Identity);
  Assert.All(p.GetServices<IHostedService>(),service=>Assert.Equal("EsDailyAuditSinkLifecycle",service.GetType().Name));
  Assert.DoesNotContain(f.Services,s=>s.ServiceType.Name is "ITradeBroker" or "EsDailyNativeIntake" or "EsDailyPaperOwner" or "EsDailySnapshotFinancialOwner");
 }
 [Theory][InlineData("RetainedSourceViews")][InlineData("MaximumBytes")][InlineData("RetainedFactSessions")]
 public void Missing_declared_source_limits_reject_before_registering_a_partial_role(string missing)
 {using var f=new Fixture();f.Configuration["AppSettings:EsDailySnapshot:"+missing]=null;var before=f.Services.Count;Assert.Throws<InvalidDataException>(()=>f.Bind());Assert.Equal(before,f.Services.Count);}
 [Theory][InlineData(false)][InlineData(true)]public void Foreign_instance_or_factory_clock_is_never_silently_replaced(bool factory)
 {using var f=new Fixture();if(factory)f.Services.AddSingleton<TimeProvider>(_=>TimeProvider.System);else f.Services.AddSingleton(TimeProvider.System);
  var before=f.Services.Count;Assert.Throws<InvalidOperationException>(()=>f.Bind());Assert.Equal(before,f.Services.Count);}
 [Fact]public void A_financial_ordered_source_consumer_cannot_remain_hidden_under_the_fact_only_role()
 {using var f=new Fixture();f.Services.AddSingleton(Substitute.For<IEsDailyOrderedSourceConsumer>());var before=f.Services.Count;Assert.Throws<InvalidOperationException>(()=>f.Bind());Assert.Equal(before,f.Services.Count);}
 [Fact]public void Rebinding_same_role_cannot_reset_source_memories_or_opportunity_consumption()
 {using var f=new Fixture();f.Bind();var before=f.Services.Count;Assert.Throws<InvalidOperationException>(()=>f.Bind());Assert.Equal(before,f.Services.Count);}
 [Fact]public void Original_physical_cleanup_reserve_cannot_be_extended_by_a_new_source_role()
 {using var f=new Fixture();var original=f.Owner.Identity;Assert.Throws<InvalidDataException>(()=>f.Bind(f.Role with{AdmissionExpiresUtc=f.Owner.Identity.HardDeadlineUtc}));Assert.Equal(original,f.Owner.Identity);}
 [Fact]public async Task Missing_actual_preparation_sources_stay_unavailable_without_gating_the_capture_binding()
 {using var f=new Fixture();f.Bind();using var p=f.Services.BuildServiceProvider();var cycles=p.GetRequiredService<NativeFeedCoreSourceCycles>();
  await cycles.RefreshPreparationAsync(default);var memory=p.GetRequiredService<EsDailySnapshotPreparationMemory>();
  Assert.Contains((f.Request.Source.Contract,f.Request.Source.ValueDate),memory.Requests());Assert.Null(memory.Read(f.Request.Source.Contract,f.Request.Source.ValueDate,long.MaxValue));
  Assert.NotNull(p.GetRequiredService<IEsDailyLiveCompletionIngress>());Assert.IsType<EsDailySnapshotWorkflow>(p.GetRequiredService<IEsDailySnapshotCommandConsumer>());}
 sealed class Fixture:IDisposable
 {
  const long MiB=1048576;readonly string hash=new('a',64);readonly string directory=Path.Combine(Path.GetTempPath(),"ifm-native-core-"+Guid.NewGuid().ToString("N"));
  public readonly ServiceCollection Services=new();public readonly ConfigurationManager Configuration=new();public readonly AttemptSupervisor Owner;
  public readonly ReplayTimeProvider Clock;public readonly ReplayCausalBarrier Barrier;public readonly ReplayCausalWorkRegistry Causal;
  public readonly ReplayBusinessScheduler Scheduler;public readonly BoundedNativeBusinessSchedules Schedules;
  public readonly NativeFeedOwnedRequest Request;public readonly EsDailySnapshotNonfinancialRoleOptions Role;
  readonly IMarketSessionCalendar calendar=Substitute.For<IMarketSessionCalendar>();
  public Fixture()
  {
   Directory.CreateDirectory(directory);var run=Guid.NewGuid();var identity=new ReplayGeneration(run,1);var at=new DateTimeOffset(2026,11,4,14,29,0,TimeSpan.Zero);Clock=new(at,identity,64);Barrier=new(identity,64);Causal=new(Clock,Barrier);Scheduler=new(Clock,Barrier,Causal);
   var profile=new SupervisionProfile(hash,"Native.Core.Component",600,60,100,300,120,180,30,15,10000,64*MiB,64,4096*MiB,64,10240*MiB,5120*MiB,2048*MiB,1024*MiB,500,4*MiB,100,new(1,1,100,1000,1,1,100,100,100,100),10000,10000);
   Owner=new(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),hash,DateTimeOffset.UtcNow,profile).BindRun(run,1),_=>{});
   Request=new(run,1,1,Clock.WorkerGenerationId,hash,hash,new(Path.Combine(directory,"native.exe"),8,hash),new(Path.Combine(directory,"source.dbn"),8,hash),"GLBX.MDP3",directory,new("ES.MBP10",1,10252,1,"ES20261218",new(2026,11,4),250000000),at,at.AddMinutes(1),at.AddMinutes(2),1024,100,100,"ESZ6",new(Path.Combine(directory,"definitions.dbn"),8,hash),new("GLBX.MDP3",hash,Path.Combine(directory,"prepared.jsonl"),8,hash),TimeSpan.FromSeconds(5).Ticks);
   Schedules=new(Scheduler,Clock,Request.Source.MaximumTimerCallbacks);
   Role=new(NativeFeedCoreSourceBindings.RoleId,"IFM.Native.Case","ES.Daily.Source.Component","ES20261218",new(2026,11,4),"UTC.Physical",Owner.Identity.HardDeadlineUtc-TimeSpan.FromSeconds(60),TimeSpan.FromSeconds(500),TimeSpan.FromSeconds(1),8,8,8,8*MiB);
   Configuration["AppSettings:EsDailySnapshot:Namespace"]=Role.Namespace;Configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"]=Role.EvaluationScopeId;Configuration["TradeBroker:Emulator:AccountAlias"]="NoFinancialAccount.Component";
   foreach(var pair in new Dictionary<string,string>{{"RetainedSourceViews","128"},{"RetainedMarketPublications","128"},{"RetainedEmaProvenance","128"},{"RetainedFactSessions","4"},{"RetainedTriggers","128"},{"MaximumDepth","128"},{"MaximumBytes","1048576"},{"MaximumCollectionCount","100000"}})Configuration["AppSettings:EsDailySnapshot:"+pair.Key]=pair.Value;
   Services.AddLogging();
  }
  public void Bind(EsDailySnapshotNonfinancialRoleOptions? role=null)=>Services.AddOwnedNativeCoreSources(Configuration,Request,Clock,Barrier,Causal,Schedules,calendar,Owner,role??Role,_=>throw new InvalidOperationException("No strategy invoked by registration test"));
  public void Dispose(){Scheduler.Dispose();Owner.Dispose();Directory.Delete(directory);}
 }
}
