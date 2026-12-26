using System.Runtime.InteropServices;
using System.Buffers.Binary;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
namespace Ifm.SnapshotNativeFeedDriver;

/// <summary>Copies real native source facts before the existing normal assembler/router can emit ITI work.
/// No latest getters, accepted strategy decisions, synthetic signal completions or financial delegates exist here.</summary>
public sealed class NativeReplayMarketPublicationAdapter(NativeFeedSourceBinding binding,ReplayTimeProvider clock,
 ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry,ReplayFuturesPublicationSink normal,IFuturesMarketSourceObserver source):INativeFeedPublicationOwner,IReplayProjectionBoundary
{
 long observerFailures;readonly object gate=new();readonly Queue<string> diagnostics=[];
 public long ObserverFailures=>Interlocked.Read(ref observerFailures);
 public string[] Diagnostics{get{lock(gate)return diagnostics.ToArray();}}
 public bool HasPendingProjection=>normal.HasPendingProjection;
 public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>normal.FlushProjectionAsync(frame,token);
 public async ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> input,LivePublication publication,
  ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken token)
 {
  registry.RequireBinding(clock,barrier);using var scope=registry.EnterRoot(frame);token.ThrowIfCancellationRequested();
  var nativeGeneration=clock.WorkerGenerationId.ToByteArray();
  if(generation!=clock.Identity||clock.ReplayFrameId!=frame.FrameId||input.SourceId!=binding.SourceId||
   input.Payload.Source!=binding.Source||input.SourceOrdinal<=0||(ulong)input.SourceOrdinal!=input.Payload.Ordinal||input.AvailabilityNs!=input.Payload.AvailableNs||
   input.EventNs!=input.Payload.EventNs||input.ReceiveNs!=input.Payload.ReceiveNs||
   input.Payload.Instrument!=binding.Instrument||input.Payload.Publisher!=binding.Publisher||publication.Source.Instrument!=binding.Instrument||
   publication.Size!=656||publication.Source.Size!=128||publication.Source.Lane!=MarketDataLane.FuturesGlbx||
   publication.Source.GenerationLow!=BinaryPrimitives.ReadUInt64LittleEndian(nativeGeneration)||publication.Source.GenerationHigh!=BinaryPrimitives.ReadUInt64LittleEndian(nativeGeneration.AsSpan(8))||
   publication.ObservedAtUtc!=clock.GetUtcNow()||ReplayInputMerge.ClockInstant(input.AvailabilityNs)!=clock.GetUtcNow())
   throw new InvalidDataException("FEED.NORMAL_PUBLICATION_CAUSAL_SOURCE_FENCE");
  if(publication.TryGetMarketPrice(binding.Contract,AssetTypeId.Futures,out var price))
  {
   if(price.ValueDate!=binding.ValueDate||price.InstrumentId!=binding.Instrument||price.PublisherId!=binding.Publisher)
    throw new InvalidDataException("FEED.NORMAL_PUBLICATION_MAPPING");
   var hash=PublicationHash(publication);
   var observation=new FuturesMarketSourceObservation(binding.Contract,binding.ValueDate,clock.WorkerGenerationId.ToString("N"),input.SourceOrdinal,
    publication.ObservedAtUtc,clock.GetUtcNow(),price,default,"NativeReplay."+binding.SourceId+".Kind"+publication.Source.Kind,
    OriginalPayloadSha256:hash){HealthObserved=false,SourceVersion="NativeReplay.CausalSourcePublication.v1"};
   try{source.Observe(observation);}
   catch(Exception error)
   {
    // Missing source data cannot prevent a genuine ITI reaching unconditional capture.
    Interlocked.Increment(ref observerFailures);lock(gate){if(diagnostics.Count==64)diagnostics.Dequeue();diagnostics.Enqueue("FEED.SOURCE_OBSERVER_FAILED:"+error.GetType().Name);}
   }
  }
  await normal.DispatchAsync(publication,generation,frame,token).ConfigureAwait(false);
 }
 public static string PublicationHash(LivePublication publication)=>Convert.ToHexStringLower(SHA256.HashData(PublicationBytes(publication)));
 public static unsafe byte[] PublicationBytes(LivePublication publication)
 {
  if(sizeof(LivePublication)!=656||publication.Size!=656)throw new InvalidDataException("FEED.NATIVE_PUBLICATION_LAYOUT");
  return MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref publication,1)).ToArray();
 }
}
