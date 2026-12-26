using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeFeedDriver;

public sealed record NativeFeedSourceBinding(string SourceId,uint Source,uint Instrument,ushort Publisher,string Contract,
 DateOnly ValueDate,long TickNanounits,int MaximumFrames=2048,int MaximumTimerCallbacks=128,int PhysicalStallMilliseconds=2000);
public sealed record NativeFeedPublicationObservation(uint Kind,string FrozenPublicationSha256,long ObservedNs,
 long? QuoteProviderSequence,long? TradeProviderSequence,long? NativeTradeOrdinal,Guid? NativeTradeStreamEpoch,
 string Encoding,string FrozenPublicationBase64);
public sealed record NativeFeedFrameObservation(ulong OriginalRawOrdinal,ulong AssignedNativeSequence,uint OriginalProviderSequence,
 long OriginalEventNs,long OriginalReceiveNs,long OriginalAvailableNs,string PublicFieldsSha256,int NativePublications,
 ImmutableArray<NativeFeedPublicationObservation> Publications);
public sealed record NativeFeedDriverReceipt(string Scope,ReplayCompletion Completion,ulong LastAcknowledgedNativeSequence,
 ImmutableArray<NativeFeedFrameObservation> Frames,string NativeProcessAuthentication,string PreparationAndCaptureQualification,
 bool FullFeedIntegrationAccepted,string FinancialMutationProof);
public sealed record NativeFeedPreparationReceipt(string Scope,ulong ActualNativeInputs,DateTimeOffset ReadyAtUtc,
 int ActualInitialPublications,DateTimeOffset InitializationSeedCutoffUtc,ReplayNativeReadCut ActualInitialReadCut);

/// <summary>Receives only copied output from the actual native epoch Apply, bound to its original input.
/// The concrete normal router/indicator/completion/preparation owner must register descendants before return.</summary>
public interface INativeFeedPublicationOwner
{
 ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> original,LivePublication publication,
  ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken physicalCancellation);
}

/// <summary>Source-only orchestration component using the existing native dispatcher and causal scheduler.
/// Does not launch a native process, grant financial effects, mark warmup complete, synthesize completions,
/// accept snapshots as input or enable the still-rejected Runtime FeedIntegration recipe.</summary>
public sealed class NativeCausalFeedDriver
{
 readonly ReplayStageTimings physicalTimings=new();public ReplayStageTimingSnapshot PhysicalTimings=>physicalTimings.Snapshot();
 readonly NativeFeedSourceBinding binding;readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;
 readonly IReplayMarketEpoch native;readonly INativeFeedPublicationOwner publications;
 readonly ReplayCausalWorkRegistry? registry;
 readonly Sink sourceSink;readonly ReplayMarketState initialMarket;
 ReplayInitialHistoryReceipt? initialHistory;int priming;readonly object phaseGate=new();Task? pendingPreparation,pendingTimer;ReplayBusinessScheduler? businessScheduler;
 readonly List<NativeFeedFrameObservation> observations=[];
 readonly List<NativeFeedPublicationObservation> framePublications=[];
 ReplayScheduledInput<ReplayMarketFrame>? current;int currentPublications;ulong assigned;int started;Task? pendingApplication;
 public int PendingApplicationWorkCount=>Volatile.Read(ref pendingApplication) is{IsCompleted:false}?1:0;
 public int PendingPreparationWorkCount=>Volatile.Read(ref pendingPreparation) is{IsCompleted:false}?1:0;
 public int PendingBusinessTimerWorkCount=>Volatile.Read(ref pendingTimer) is{IsCompleted:false}?1:0;
 public async Task<bool> JoinOutstandingAsync(CancellationToken token=default)
 {
  var pending=Task.WhenAll(new[]{Volatile.Read(ref pendingApplication),Volatile.Read(ref pendingPreparation),Volatile.Read(ref pendingTimer)}.Where(t=>t is not null).Cast<Task>());
  try{await pending.WaitAsync(TimeSpan.FromMilliseconds(binding.PhysicalStallMilliseconds),token);return true;}
  catch when(pending.IsCompleted){return true;} // Joined failure does not turn a failed run into success.
  catch(OperationCanceledException){return false;}catch(TimeoutException){return false;}
 }
 static readonly JsonSerializerOptions inputJson=new(){IncludeFields=true};
 public NativeCausalFeedDriver(NativeFeedSourceBinding binding,ReplayTimeProvider clock,ReplayCausalBarrier barrier,
  IReplayMarketEpoch native,INativeFeedPublicationOwner publications,EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits,ReplayCausalWorkRegistry? registry=null)
 {
  if(binding.SourceId is not{Length:>0 and <=128}||binding.Source==0||binding.Instrument==0||binding.Publisher==0||
   binding.Contract is not{Length:10}||!binding.Contract.StartsWith("ES",StringComparison.Ordinal)||
   !DateOnly.TryParseExact(binding.Contract[2..],"yyyyMMdd",out _)||binding.ValueDate==default||binding.TickNanounits<=0||
   binding.MaximumFrames is <1 or >4096||binding.MaximumTimerCallbacks is <1 or >1024||binding.PhysicalStallMilliseconds is <1 or >30000)
   throw new ArgumentException("Bounded ES-only native feed binding required.");
  if(clock.Identity!=barrier.Identity||native.Generation!=clock.WorkerGenerationId)throw new InvalidOperationException("FEED.GENERATION_FENCED");
  var capability=SnapshotProfileEffects.Resolve(EsDailyProfile.FeedIntegration,effects,effects.ContentHash,limits);
  if(capability.AllowFinancialCommit)throw new InvalidDataException("FEED.FINANCIAL_CAPABILITY_FORBIDDEN");
  physicalTimings.Enable();registry?.RequireBinding(clock,barrier);this.registry=registry;
  this.binding=binding;this.clock=clock;this.barrier=barrier;this.native=native;this.publications=publications;
  sourceSink=new(this);initialMarket=new(clock,barrier,binding.ValueDate,[new(binding.Contract,binding.Instrument,binding.Publisher,MarketDataLane.FuturesGlbx)],sourceSink);
 }
 /// <summary>Borrow the genuine owner view for normal read-only API composition before initialization.
 /// The driver retains disposal/mutation ownership; this does not create a second book or a receipt.</summary>
 public ReplayMarketState BorrowMarketForReadOnlyComposition()
 {lock(phaseGate){if(started!=0||priming!=0)throw new InvalidOperationException("FEED.MARKET_COMPOSITION_BEFORE_INITIALIZATION_REQUIRED");return initialMarket;}}
 public void BindBusinessScheduler(ReplayBusinessScheduler scheduler)
 {lock(phaseGate){if(started!=0||priming!=0||businessScheduler is not null||!ReferenceEquals(scheduler.BusinessClock,clock))throw new InvalidOperationException("FEED.SCHEDULER_OWNER_OR_PHASE");businessScheduler=scheduler;}}
 async Task DispatchTimersAsync(ReplayTimeProvider time,ReplayCausalBarrier.Work frame,CancellationToken token)
 {token.ThrowIfCancellationRequested();time.DispatchDueTimers(binding.MaximumTimerCallbacks);if(businessScheduler is{} scheduler)await scheduler.DispatchDueAsync(frame,token).ConfigureAwait(false);}
 async ValueTask DispatchTimersTrackedAsync(ReplayTimeProvider time,ReplayCausalBarrier.Work frame,CancellationToken token)
 {var pending=DispatchTimersAsync(time,frame,token);pendingTimer=pending;try{await pending.ConfigureAwait(false);}finally{if(pending.IsCompleted)pendingTimer=null;}}
 /// <summary>Uses the existing pure native/history primer, without actor/business publication.
 /// The opaque receipt stays with this exact native, clock and market view; its native count is never reconstructed.</summary>
 public async Task<NativeFeedPreparationReceipt> PrimeInitializationComponentAsync(ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> originalPrefix,
  DateTimeOffset businessStartUtc,CancellationToken physicalCancellation=default)
 {
  lock(phaseGate){if(started!=0||priming!=0)throw new InvalidOperationException("FEED.INITIALIZATION_ONE_SHOT_BEFORE_ADMISSION");priming=1;}
  try
  {
   ValidateInputs(originalPrefix,businessStartUtc);
   var pending=ReplayInitialHistoryPrimer.PrimeAsync(native,clock,barrier,initialMarket,
    new Dictionary<string,uint>{{binding.SourceId,binding.Source}},Read(originalPrefix,physicalCancellation),businessStartUtc,
    TimeSpan.FromMilliseconds(binding.PhysicalStallMilliseconds),physicalCancellation);pendingPreparation=pending;
   var receipt=await pending.ConfigureAwait(false);lock(phaseGate){initialHistory=receipt;priming=2;}
  }
  catch{lock(phaseGate)priming=3;throw;}
  finally{if(pendingPreparation?.IsCompleted==true)pendingPreparation=null;}
  return new("SP16.NativeInitializationContractComponent.v1",initialHistory.NativeInputs,initialHistory.ReadyAtUtc,
   initialHistory.InitialPublicationCount,initialHistory.InitializationSeedCutoffUtc,initialMarket.CaptureReadCut());
 }
 public async Task<NativeFeedDriverReceipt> RunComponentAsync(ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> inputs,
  DateTimeOffset exclusiveEndUtc,CancellationToken physicalCancellation=default,CancellationToken stopAdmission=default)
 {
  lock(phaseGate){if(started!=0)throw new InvalidOperationException("FEED.ONE_SHOT_SOURCE_OWNER");if(priming is 1 or 3)throw new InvalidOperationException("FEED.INITIALIZATION_NOT_SUCCESSFULLY_JOINED");started=1;}
  ValidateInputs(inputs,exclusiveEndUtc); // No native call precedes complete bounded authored-input validation.
  var dispatcher=new NativeReplayFrameDispatcher(clock,barrier,native,initialHistory is null?sourceSink:initialMarket,new Dictionary<string,uint>{{binding.SourceId,binding.Source}},
   DispatchTimersTrackedAsync,
   workRegistry:registry,initialHistory:initialHistory,projection:sourceSink,sourceApplied:raw=>assigned=raw.Sequence,stageTimings:physicalTimings);
  var wrapped=new Dispatcher(this,dispatcher);
  var coordinator=new ReplayCoordinator<ReplayMarketFrame>(clock.Identity,clock,barrier,wrapped,TimeSpan.FromMilliseconds(binding.PhysicalStallMilliseconds),stageTimings:physicalTimings);
  var nativeStopAttempted=false;
  try
  {
   var completion=await coordinator.RunAsync(Read(inputs,physicalCancellation),exclusiveEndUtc,physicalCancellation,stopAdmission).ConfigureAwait(false);
   var acknowledged=dispatcher.LastAcknowledgedSequence;nativeStopAttempted=true;native.StopAdmission();
   return new("SP16.NativeEpochContractComponent.v1",completion,acknowledged,observations.ToImmutableArray(),
    "NotQualifiedByThisComponent","NormalOwnerBindingAndActualSourceCaptureRequired",false,"NotObserved");
  }
  catch(Exception failure)
  {
   if(nativeStopAttempted)throw;
   try{native.StopAdmission();}catch(Exception cleanup){throw new AggregateException("Native source failure and stop failure.",failure,cleanup);}
   throw;
  } // Stop retains pending native work; never acknowledge a failed source frame.
 }
 void ValidateInputs(ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> inputs,DateTimeOffset end)
 {
  if(inputs.IsDefaultOrEmpty||inputs.Length>binding.MaximumFrames||end.Offset!=TimeSpan.Zero||end<=clock.GetUtcNow())throw new InvalidDataException("FEED.BOUNDED_INPUTS_REQUIRED");
  ulong previousOrdinal=0;long previousAvailable=0;
  foreach(var input in inputs)
  {
   var raw=input.Payload;
   if(input.SourceId!=binding.SourceId||input.Priority!=ReplayInputPriority.MarketData||input.SourceOrdinal<=0||
    (ulong)input.SourceOrdinal!=raw.Ordinal||raw.Ordinal<=previousOrdinal||raw.Sequence!=0||raw.Source!=binding.Source||
    raw.Instrument!=binding.Instrument||raw.Publisher!=binding.Publisher||raw.Schema!=2||input.AvailabilityNs!=raw.AvailableNs||
    input.EventNs!=raw.EventNs||input.ReceiveNs!=raw.ReceiveNs||raw.EventNs<=0||raw.ReceiveNs<=0||
    raw.AvailableNs<previousAvailable||ReplayInputMerge.ClockInstant(raw.AvailableNs)<clock.GetUtcNow()||ReplayInputMerge.ClockInstant(raw.AvailableNs)>=end)
    throw new InvalidDataException("FEED.ORIGINAL_SOURCE_IDENTITY_OR_ORDER");
   previousOrdinal=raw.Ordinal;previousAvailable=raw.AvailableNs;
  }
 }
 static async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Read(ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> inputs,[EnumeratorCancellation]CancellationToken token)
 {foreach(var item in inputs){token.ThrowIfCancellationRequested();yield return item;}await Task.CompletedTask;}
 sealed class Sink(NativeCausalFeedDriver owner):IReplayPublicationSink,IReplayProjectionBoundary
 {
  public bool HasPendingProjection=>(owner.publications as IReplayProjectionBoundary)?.HasPendingProjection==true;
  public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>owner.publications is IReplayProjectionBoundary boundary?boundary.FlushProjectionAsync(frame,token):ValueTask.CompletedTask;
  public async ValueTask DispatchAsync(LivePublication value,ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken token)
  {
   var input=owner.current??throw new InvalidOperationException("FEED.NO_ACTIVE_SOURCE");
   var generationBytes=owner.clock.WorkerGenerationId.ToByteArray();
   if(value.Size!=656||value.Source.Size!=128||value.Reserved!=0||value.Source.Kind is <1 or >2||
    value.Source.GenerationLow!=BinaryPrimitives.ReadUInt64LittleEndian(generationBytes)||value.Source.GenerationHigh!=BinaryPrimitives.ReadUInt64LittleEndian(generationBytes.AsSpan(8))||value.Source.Lane!=MarketDataLane.FuturesGlbx||
    value.Source.Instrument!=owner.binding.Instrument||value.ObservedAtUtc!=owner.clock.GetUtcNow())
    throw new InvalidDataException("FEED.NATIVE_PUBLICATION_SOURCE_MISMATCH");
   if(++owner.currentPublications>2)throw new InvalidDataException("FEED.NATIVE_PUBLICATION_COUNT");
   var hasPrice=value.TryGetMarketPrice(owner.binding.Contract,AssetTypeId.Futures,out var price);
   var rawPublication=NativeReplayMarketPublicationAdapter.PublicationBytes(value);
   owner.framePublications.Add(new(value.Source.Kind,Convert.ToHexStringLower(SHA256.HashData(rawPublication)),
    checked((value.ObservedAtUtc.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100),hasPrice?price.Quote?.SourceSequence:null,
    hasPrice?price.Trade?.SourceSequence:null,hasPrice?price.Trade?.TradeOrdinal:null,hasPrice?price.Trade?.StreamEpochId:null,
    "NativeLivePublication.ManagedAbi656.v1",Convert.ToBase64String(rawPublication)));
   await owner.publications.DispatchAsync(input,value,generation,frame,token).ConfigureAwait(false);
  }
 }
 sealed class Dispatcher(NativeCausalFeedDriver owner,NativeReplayFrameDispatcher actual):IReplayFrameDispatcher<ReplayMarketFrame>,IReplayProjectionBoundary
 {
  public bool HasPendingProjection=>actual.HasPendingProjection;
  public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>actual.FlushProjectionAsync(frame,token);
  public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation,DateTimeOffset instant,CancellationToken token)=>actual.AcknowledgeNativeClockAsync(generation,instant,token);
  public ValueTask DispatchDueTimersAsync(ReplayTimeProvider clock,ReplayCausalBarrier.Work frame,CancellationToken token)=>actual.DispatchDueTimersAsync(clock,frame,token);
  public async ValueTask DispatchInputAsync(ReplayScheduledInput<ReplayMarketFrame> input,ReplayCausalBarrier.Work frame,CancellationToken token)
  {
   owner.current=input;owner.currentPublications=0;owner.framePublications.Clear();
   try
   {
    var pending=actual.DispatchInputAsync(input,frame,token).AsTask();owner.pendingApplication=pending;
    try{await pending.ConfigureAwait(false);}finally{if(pending.IsCompleted)owner.pendingApplication=null;}
    var raw=input.Payload;var hash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(raw,inputJson)));
    owner.observations.Add(new(raw.Ordinal,owner.assigned,raw.ProviderSequence,raw.EventNs,raw.ReceiveNs,raw.AvailableNs,hash,owner.currentPublications,owner.framePublications.ToImmutableArray()));
   }
   finally{owner.current=null;}
  }
 }
}
