using Ifm.SnapshotNativeCoreSources;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using Ifm.SnapshotNativeFeedDriver;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeRawTickStore;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Projector;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
namespace Ifm.SnapshotNativeNormalRoot;

/// <summary>Private-provider source-only facade. No broker, generic resolver, strategy authoring or
/// financial delegate escapes. The actual native owner must authenticate admission before composing it.</summary>
public sealed class NativeSourceRootFacade:INativeFeedSourceLifecycle
{
 readonly ServiceProvider provider;readonly Container injector;readonly NativeSourceApiHolder api;readonly INativeFeedSourceActorRegistry registry;
 readonly NativeFeedActorContextBridge contexts;readonly ReplayBusinessScheduler scheduler;readonly NativeFeedOwnedRequest request;readonly AttemptSupervisor owner;
 readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly ReplayCausalWorkRegistry causal;readonly IMarketSessionCalendar calendar;
 readonly NativeSourceRootOptions options;readonly NormalSourceResourceInspection resources;readonly SnapshotBoundPostgres postgres;readonly ILogger logger;
 readonly object gate=new();NativeFeedNormalSourceComposition? composition;NativeFeedSourceActorRuntime? runtime;TickAggregationEventPublisher? publisher;
 NativePostgresTickWriter? raw;IDisposable? cycles;Task? initialization,cleanup;bool retired;
 NativeFeedPreparationReceipt? quietPrimer;bool bootstrapFinished;NativeIndicatorSourceInitialization? indicators;IDisposable? indicatorRetry;
 IntrinsicTimeStrategyWorkflowEventProjector? auditProjector;EsDailyAuditSinkLifecycle? auditLifecycle;readonly List<Task> cleanupWork=[];
 public NativeCommittedHistoryImport? HistoryImport{get;private set;}
 public NativeIndicatorInitialization? IndicatorInitialization=>indicators?.Latest;
 internal NativeSourceRootFacade(ServiceProvider provider,Container injector,NativeSourceApiHolder api,INativeFeedSourceActorRegistry registry,NativeFeedActorContextBridge contexts,
  ReplayBusinessScheduler scheduler,NativeFeedOwnedRequest request,AttemptSupervisor owner,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,
  IMarketSessionCalendar calendar,NativeSourceRootOptions options,NormalSourceResourceInspection resources,SnapshotBoundPostgres postgres,ILogger logger)
 {this.provider=provider;this.injector=injector;this.api=api;this.registry=registry;this.contexts=contexts;this.scheduler=scheduler;this.request=request;this.owner=owner;this.clock=clock;this.barrier=barrier;this.causal=causal;this.calendar=calendar;this.options=options;this.resources=resources;this.postgres=postgres;this.logger=logger;}
 public NativeFeedNormalSourceComposition ComposeNativeSource(NativeFeedSourceCompositionContext actual,DatasetWorkerAdmissionRegistry admissions,DatasetWorkerAdmission admission,IReadOnlyList<ReplayWarmupBarArchive> originalSeeds)
 {
  lock(gate)
  {
   owner.RequireAdmission();if(retired||composition is not null||actual.Request!=request||!ReferenceEquals(actual.Clock,clock)||!ReferenceEquals(actual.CausalWork,causal)||!ReferenceEquals(actual.Barrier,barrier)||!actual.IsActualNativeRunning())throw new InvalidOperationException("SOURCE_ROOT.EXACT_ACTUAL_NATIVE_COMPOSITION_REQUIRED");
   if(originalSeeds.Count is <1 or >8||originalSeeds.Any(s=>s.Source.Contract!=request.Source.Contract||s.Source.Dataset!=request.Dataset||s.Source.Instrument!=request.Source.Instrument||s.Source.Publisher!=request.Source.Publisher))throw new InvalidDataException("SOURCE_ROOT.ORIGINAL_SEED_SCOPE_REQUIRED");
   var supervisor=provider.GetRequiredService<IActorSupervisor>();
   // The normal publisher is joined to the same native causal frame; no detached queue policy.
   publisher=new TickAggregationEventPublisher(supervisor,options.TickPublisherCapacity,timeProvider:clock,replayBinding:causal);
   composition=new(actual,admissions,admission,publisher,provider.GetRequiredService<ITickQuoteBufferPool>(),provider.GetRequiredService<ITickLiveRouter>(),
    provider.GetRequiredService<IFuturesMarketSourceObserver>(),TimeSpan.FromTicks(request.PublishedMaximumQuoteAgeTicks),()=>owner.RequireAdmission(),scheduler);
   var history=new ReplaySeedHostServices(clock,originalSeeds,calendar,seedCutoff:()=>Volatile.Read(ref bootstrapFinished)?null:Volatile.Read(ref quietPrimer)?.InitializationSeedCutoffUtc);
   api.Attach(composition.BindReadOnlyHistory(new NativeReadOnlySeedHost(history,clock)));
   composition.BindSourceLifecycle(this);return composition;
  }
 }
 public Task InitializeSourcesAsync(NativeFeedPreparationReceipt originalPrimer,CancellationToken token)
 {
  lock(gate)
  {
   if(retired||initialization is not null||composition is null||originalPrimer.ReadyAtUtc!=request.BusinessStartUtc||clock.GetUtcNow()!=originalPrimer.ReadyAtUtc||originalPrimer.ActualNativeInputs<1)
    throw new InvalidOperationException("SOURCE_ROOT.GENUINE_QUIET_PRIMER_PHASE_REQUIRED");
   quietPrimer=originalPrimer;return initialization=InitializeCoreAsync(originalPrimer,token);
  }
 }
 async Task InitializeCoreAsync(NativeFeedPreparationReceipt originalPrimer,CancellationToken token)
 {
  owner.RequireAdmission();contexts.InspectAfterIntegration();
  var supervisor=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(supervisor.Container.Resolve<IActorRegistry>());
  var tickContext=supervisor.Container.Resolve<IRealtimeActorContext<TickAggregationRealtimeActor>>() as ITickAggregationRealtimeContext
   ??throw new InvalidOperationException("SOURCE_ROOT.ACTUAL_NORMAL_TICK_CONTEXT_REQUIRED");
  if(tickContext.Projector is not TickAggregationRealtimeProjector tickProjector)throw new InvalidOperationException("SOURCE_ROOT.ACTUAL_NORMAL_TICK_PROJECTOR_REQUIRED");
  raw=new(postgres,new(request.RunId,request.Generation,resources.Database,resources.Principal,request.Dataset,request.Source.Contract,request.Source.ValueDate,request.NativeEpoch,request.Source.Instrument,request.Source.Publisher),options.RawTicks,owner.PhysicalTime);
  tickProjector.BindWriterBeforeStart(raw);
  runtime=new(supervisor,registry,contexts,owner,logger,options.MaximumStartupConcurrency);
  await owner.RunIoAsync(async ct=>
  {
   var db=provider.GetRequiredService<IDbContextFactory>();
   await db.EventSourceSchema.CreateAllAsync();await db.SequenceIdSchema.CreateAllAsync();await db.MarketDataSchema.CreateAllAsync();
   await db.ReferenceSchema.CreateAllAsync();await db.SecuritiesSchema.CreateAllAsync();await db.MarketDataServiceSchema.CreateAllAsync();
   await provider.GetRequiredService<EsDailySnapshotSchemaDb>().CreateAllAsync();return true;
  },token).ConfigureAwait(false);
  lock(gate)if(retired)throw new InvalidOperationException("SOURCE_ROOT.RETIRED_BEFORE_ACTOR_START");
  var sequence=barrier.QuiescentFrameSequence(clock.Identity);var frame=barrier.BeginFrame(clock.Identity,checked(sequence+1));
  using(clock.EnterReplayFrame(request.RunId,request.NativeEpoch,frame.FrameId))
  using(causal.EnterRoot(frame))
  {
   try
   {
    await runtime.StartAsync(token).ConfigureAwait(false);await publisher!.StartAsync(token).ConfigureAwait(false);
    provider.GetRequiredService<ActorRuntimeStartupSignal>().Complete();
    var resolver=provider.GetRequiredService<IContainerInstance>();
    auditProjector=resolver.Resolve<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>() as IntrinsicTimeStrategyWorkflowEventProjector
     ??throw new InvalidOperationException("SOURCE_ROOT.ACTUAL_AUDIT_PROJECTOR_REQUIRED");
    var auditContext=resolver.Resolve<ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor>>();
    await auditProjector.StartAsync(auditContext,token).ConfigureAwait(false);
    auditLifecycle=new(provider);await auditLifecycle.StartAsync(token).ConfigureAwait(false);
    if(provider.GetService<IEsDailyArchiveImportReader>() is NativeSourceArchiveImportReader historyReader)HistoryImport=await NativeSourceHistoryImport.ImportAsync(provider,historyReader,clock,barrier,frame,owner,token).ConfigureAwait(false);
    indicators=new(provider,owner,request.Source.Contract,request.Source.ValueDate,clock);await indicators.RefreshAsync(token).ConfigureAwait(false);
    await provider.GetRequiredService<NativeFeedCoreSourceCycles>().RefreshPreparationAsync(token).ConfigureAwait(false);
    await provider.GetRequiredService<NativeFeedCoreSourceCycles>().RefreshColdReceiptsAsync(token).ConfigureAwait(false);
    cycles=provider.GetRequiredService<NativeFeedCoreSourceCycles>().RegisterAtBusinessStart(composition!.BusinessSchedules,clock);
    indicatorRetry=composition.BusinessSchedules.Schedule("NativeSource.NormalIndicatorOwningRetry.v1",TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(30),ct=>new ValueTask(indicators.RefreshAsync(ct)));
    await barrier.WaitForChildrenAsync(frame,token).ConfigureAwait(false);frame.CompleteAfterDurableEffectsRegistered();
    Volatile.Write(ref bootstrapFinished,true);
   }
   catch(Exception failure){frame.ReportFailure(failure);throw;}
  }
 }
 public Task<NativeTickStoreReadback> InspectActualRawPersistenceAsync(CancellationToken token)
  =>raw?.VerifyCommittedAsync(token)??throw new InvalidOperationException("SOURCE_ROOT.RAW_STORAGE_NOT_OBSERVED");
 public ValueTask DisposeAsync()
 {lock(gate){retired=true;return new(cleanup??=DisposeCoreAsync());}}
 Task DisposeCoreAsync()=>owner.RunCleanupAsync(async ct=>
 {
  await NativeSourceRootCleanup.JoinStartupBeforeDisposalAsync(initialization,ct).ConfigureAwait(false);
  var errors=new List<Exception>();
  async Task Attempt(Func<Task> work)
  {
   try{ct.ThrowIfCancellationRequested();var pending=work();lock(cleanupWork)cleanupWork.Add(pending);await pending.WaitAsync(ct);}
   catch(Exception e){errors.Add(e);}
  }
  cycles?.Dispose();indicatorRetry?.Dispose();
  if(runtime is not null)await Attempt(()=>runtime.DisposeAsync().AsTask());
  if(publisher is not null)await Attempt(()=>publisher.StopAsync(ct).AsTask());
  if(auditLifecycle is not null)await Attempt(()=>auditLifecycle.StopAsync(ct));
  if(auditProjector is not null)await Attempt(()=>auditProjector.StopAsync().AsTask());
  await Attempt(()=>provider.DisposeAsync().AsTask());await Attempt(()=>injector.DisposeAsync().AsTask());
  if(composition is null)scheduler.Dispose();
  if(errors.Count>0)throw new AggregateException("SOURCE_ROOT.CLEANUP_FAILED",errors);
  return true;
 });
}
