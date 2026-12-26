using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeFeedDriver;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
namespace Ifm.SnapshotNativeFeedOwner;

public sealed record NativeFeedSourceCompositionContext(NativeFeedOwnedRequest Request,FuturesContractV3ReadModel ActualDefinition,
 ReplayMarketState ActualOwnedMarket,ReplayTimeProvider Clock,ReplayCausalBarrier Barrier,ReplayCausalWorkRegistry CausalWork,
 StackProcessIdentity ActualNativeProcess,Func<bool> IsActualNativeRunning);

/// <summary>Normal read-only API, actual assembler/router and genuine admission identity over ONE primer-owned view.
/// Indicator/preparation/completion implementations are supplied through the normal publisher/router owners, never authored outcomes.</summary>
public sealed partial class NativeFeedNormalSourceComposition:IAsyncDisposable
{
 readonly NativeFeedSourceCompositionContext context;readonly ReplayFuturesPublicationSink sink;readonly ITickLiveRouter router;
 readonly AdmittedMarketSources sources;int initialized,disposed;
 public ReplayFuturesApplicationServices Application{get;}
 public ReplayBusinessScheduler BusinessScheduler{get;}
 public BoundedNativeBusinessSchedules BusinessSchedules{get;}
 public NativeReplayMarketPublicationAdapter Publications{get;}
 public long HealthObservationFailures=>sources.HealthObservationFailures;
 public string[] HealthDiagnostics=>sources.HealthDiagnostics;
 public NativeFeedNormalSourceComposition(NativeFeedSourceCompositionContext context,DatasetWorkerAdmissionRegistry admissions,
  DatasetWorkerAdmission admission,ITickAggregationEventPublisher publisher,ITickQuoteBufferPool pool,
  ITickLiveRouter router,IFuturesMarketSourceObserver target,TimeSpan publishedMaximumQuoteAge,Action requireCurrent)
  :this(context,admissions,admission,publisher,pool,router,target,publishedMaximumQuoteAge,requireCurrent,null){}
 public NativeFeedNormalSourceComposition(NativeFeedSourceCompositionContext context,DatasetWorkerAdmissionRegistry admissions,
  DatasetWorkerAdmission admission,ITickAggregationEventPublisher publisher,ITickQuoteBufferPool pool,
  ITickLiveRouter router,IFuturesMarketSourceObserver target,TimeSpan publishedMaximumQuoteAge,Action requireCurrent,ReplayBusinessScheduler? existingScheduler)
 {
  var r=context.Request;var s=r.Source;
  if(publishedMaximumQuoteAge.Ticks!=r.PublishedMaximumQuoteAgeTicks||publishedMaximumQuoteAge<=TimeSpan.Zero)throw new InvalidDataException("FEED.NORMAL.PUBLISHED_QUOTE_AGE_IDENTITY");
  if(admission.Dataset!=r.Dataset||admission.ValueDate!=s.ValueDate||admission.WorkerInstanceId!=r.RunId||admission.GenerationId!=r.NativeEpoch||
   admission.ManifestRevision<1||!admissions.TryGet(admission.Dataset,out var actual)||actual!=admission||
   context.ActualNativeProcess.ProcessId<=0||!context.IsActualNativeRunning())throw new InvalidDataException("FEED.NORMAL.GENUINE_DATASET_ADMISSION_REQUIRED");
  context.CausalWork.RequireBinding(context.Clock,context.Barrier);this.context=context;this.router=router;
  if(existingScheduler is not null&&!ReferenceEquals(existingScheduler.BusinessClock,context.Clock))throw new InvalidDataException("FEED.NORMAL.EXACT_SOURCE_SCHEDULER_REQUIRED");
  BusinessScheduler=existingScheduler??new(context.Clock,context.Barrier,context.CausalWork);
  BusinessSchedules=new(BusinessScheduler,context.Clock,r.Source.MaximumTimerCallbacks);
  Application=new(new Dictionary<string,FuturesContractV3ReadModel>{{s.Contract,context.ActualDefinition}},
   new Dictionary<string,uint>{{s.Contract,s.Instrument}},context.ActualOwnedMarket,context.Clock,s.ValueDate,publishedMaximumQuoteAge,
   new Dictionary<string,int>{{r.Dataset,context.ActualNativeProcess.ProcessId}},_=>context.IsActualNativeRunning());
  Application.BindDatasetAdmission(admissions,admission);
  sources=new(r,context.Clock,admissions,admission,Application,target,requireCurrent);
  sink=new(context.Clock,context.Barrier,s.ValueDate,new(r.Dataset,s.ValueDate,s.Publisher,s.Instrument,s.Contract,AssetTypeId.Futures),
   publisher,pool,router,()=>Volatile.Read(ref initialized)==1&&Application.IsTickDataStreamActive(s.Contract));
  Publications=new(s,context.Clock,context.Barrier,context.CausalWork,sink,sources);
 }
 /// <summary>Starts the existing API only after its genuine native view is primed; does not check strategy parameters or eligibility.</summary>
 public async Task InitializeNormalSourceAsync(CancellationToken token)
 {
  lock(apiGate){if(Volatile.Read(ref disposed)!=0||Interlocked.CompareExchange(ref initialized,-1,0)!=0)throw new InvalidOperationException("FEED.NORMAL.ONE_SHOT_INITIALIZATION");}
  if(marketApi is{} api)await api.StartAsync(context.Request.Source.ValueDate,cancellationToken:token);
  else await Application.StartAsync(context.Request.Source.ValueDate,cancellationToken:token);
  if(!router.Activate(context.Request.Source.Contract)&&!router.IsActive(context.Request.Source.Contract))throw new InvalidOperationException("FEED.NORMAL.LIVE_ROUTER_NOT_ACTIVE");
  if(!await Application.StartStreamingFuturesTickDataAsync(context.Request.Source.Contract))throw new InvalidOperationException("FEED.NORMAL.STREAM_NOT_ACQUIRED");
  Volatile.Write(ref initialized,1);sources.PublishActualHealth();
 }
 public void PublishActualHealth()=>sources.PublishActualHealth();
 public async ValueTask DisposeAsync()
 {
  TomasAI.IFM.Application.MarketData.Rust.Api.RustMarketDataApi? api;
  lock(apiGate){if(Interlocked.Exchange(ref disposed,1)!=0)return;Volatile.Write(ref initialized,0);api=marketApi;}
  var failures=new List<Exception>();
  try{await StopSourceOwnersAsync();}catch(Exception error){failures.Add(error);}
  try{BusinessScheduler.Dispose();}catch(Exception error){failures.Add(error);}
  try{router.Deactivate(context.Request.Source.Contract);}catch(Exception error){failures.Add(error);}
  try{sink.Dispose();}catch(Exception error){failures.Add(error);}
  try{if(api is not null)await api.DisposeAsync();else await Application.DisposeAsync();}catch(Exception error){failures.Add(error);}
  if(failures.Count>0)throw new AggregateException("FEED.NORMAL.SOURCE_CLEANUP_FAILED",failures);
 }

 /// <summary>Explicit native-epoch to actual dataset-admission mapping, plus independent health-owner observations.</summary>
 sealed class AdmittedMarketSources(NativeFeedOwnedRequest request,ReplayTimeProvider clock,DatasetWorkerAdmissionRegistry registry,
  DatasetWorkerAdmission admission,ReplayFuturesApplicationServices api,IFuturesMarketSourceObserver target,Action requireCurrent):IFuturesMarketSourceObserver
 {
  readonly string generation=$"{admission.Dataset}|{admission.WorkerInstanceId:N}|{admission.GenerationId:N}|{admission.ManifestRevision}";
  long healthFailures;readonly object diagnosticGate=new();readonly Queue<string> healthDiagnostics=[];
  public long HealthObservationFailures=>Interlocked.Read(ref healthFailures);
  public string[] HealthDiagnostics{get{lock(diagnosticGate)return healthDiagnostics.ToArray();}}
  void RecordHealthFailure(Exception error){Interlocked.Increment(ref healthFailures);lock(diagnosticGate){if(healthDiagnostics.Count==64)healthDiagnostics.Dequeue();healthDiagnostics.Enqueue("FEED.NORMAL.HEALTH_OBSERVATION_UNAVAILABLE:"+error.GetType().Name);}}
  public void Observe(FuturesMarketSourceObservation publication)
  {
   requireCurrent();
   if(!registry.TryGet(admission.Dataset,out var actual)||actual!=admission||publication.Generation!=request.NativeEpoch.ToString("N")||
    publication.ContractId!=request.Source.Contract||publication.ValueDate!=request.Source.ValueDate||publication.HealthObserved||
    publication.SourceVersion!="NativeReplay.CausalSourcePublication.v1"||publication.ObservedAtUtc!=clock.GetUtcNow()||publication.AvailableAtUtc!=clock.GetUtcNow())
    throw new InvalidDataException("FEED.NORMAL.SOURCE_ADMISSION_MAPPING_FENCED");
   target.Observe(publication with{Generation=generation,SourceVersion="ReplayFuturesAdmission.NativeEpochMapping.v1"});
   PublishActualHealth();
  }
  public void PublishActualHealth()
  {
   requireCurrent();if(!registry.TryGet(admission.Dataset,out var actual)||actual!=admission)throw new InvalidDataException("FEED.NORMAL.HEALTH_ADMISSION_RETIRED");
   var observed=clock.GetUtcNow();FuturesMarketHealthSnapshot health;
   try{health=api.GetFuturesMarketHealth(request.Source.Contract);}catch(Exception error){RecordHealthFailure(error);return;}
   if(health.Generation!=generation||health.ObservedAtUtc!=observed)throw new InvalidDataException("FEED.NORMAL.HEALTH_OWNER_IDENTITY");
   var bytes=JsonSerializer.SerializeToUtf8Bytes(health);
   try{target.Observe(new(request.Source.Contract,request.Source.ValueDate,generation,health.Sequence,observed,observed,null,health,
    "ReplayFuturesApplicationServices.GetFuturesMarketHealth",OriginalPayloadSha256:Convert.ToHexStringLower(SHA256.HashData(bytes)))
    {HealthObserved=true,SourceVersion="ReplayFuturesApplicationServices.ObservedHealth.v1"});}
   catch(Exception error){RecordHealthFailure(error);} // A missing recording receipt cannot gate genuine source/ITI publication.
  }
 }
}
