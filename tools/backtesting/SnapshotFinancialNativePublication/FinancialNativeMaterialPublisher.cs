using System.Collections.Immutable;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
namespace Ifm.SnapshotFinancialNativePublication;
public sealed record NativeAssembledEventMaterial(string EventType,string Encoding,int OriginalBytes,string MessagePackSha256,string OriginalMessagePackBase64,MessageOrigin Origin,string? OriginalSourceDataset,Guid? OriginalSourceGenerationId);
/// <summary>Bounded ORIGINAL normal-assembler output evidence for the source-journal-only profile.
/// It explicitly does not certify raw-tick SQL persistence, indicator or workflow delivery. The source
/// actor's real PostgreSQL journal is separately committed before native ACK by the actual bridge.</summary>
public sealed class FinancialNativeMaterialPublisher:ITickAggregationEventPublisher,ITickLiveEventPublisher
{
 readonly TimeProvider clock;readonly Ifm.SnapshotNativeJournalProducer.NativeJournalOriginalCommandProducer source;readonly int maxEvents;readonly long maxBytes;readonly List<NativeAssembledEventMaterial> retained=[];long bytes;bool running;
 public FinancialNativeMaterialPublisher(TimeProvider clock,Ifm.SnapshotNativeJournalProducer.NativeJournalOriginalCommandProducer source,int maximumEvents,long maximumBytes)
 {if(maximumEvents is <1 or >65536||maximumBytes is <1 or >134217728)throw new ArgumentOutOfRangeException(nameof(maximumEvents));if(clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)throw new InvalidDataException("FINANCIAL.PUBLICATION.ORIGINAL_CLOCK_REQUIRED");this.clock=clock;this.source=source;maxEvents=maximumEvents;maxBytes=maximumBytes;}
 public int OriginalMaterialCount=>retained.Count;public int OriginalCommandCount=>source.ReceiptCount;public System.Collections.Immutable.ImmutableArray<Ifm.SnapshotNativeJournalProducer.NativeOriginalCommandReceipt> OriginalCommandReceipts=>source.Receipts;public bool IsRunning=>running;public ImmutableArray<NativeAssembledEventMaterial> OriginalMaterials=>retained.ToImmutableArray();public long OriginalBytes=>bytes;
 public ValueTask StartAsync(){if(running)throw new InvalidOperationException("NATIVE.JOURNAL.MATERIAL_ONE_SHOT_START");running=true;return ValueTask.CompletedTask;}
 void Record<T>(T original)
 {
  if(!running||((TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)clock).ReplayFrameId is null)throw new InvalidOperationException("NATIVE.JOURNAL.MATERIAL_ACTIVE_FRAME_REQUIRED");
  if(retained.Count>=maxEvents||bytes>=maxBytes)throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_BOUND");
  var header=original switch{
   FuturesMarketPriceUpdatedRealtimeEvent e=>(e.SourceDataset,(Guid?)e.SourceGenerationId),
   FuturesTickTradeDataChangedEvent e=>(e.SourceDataset,(Guid?)e.SourceGenerationId),
   FuturesTickQuoteDataChangedEvent e=>(e.SourceDataset,(Guid?)e.SourceGenerationId),
   FuturesSessionStatisticsUpdatedRealtimeEvent e=>(e.SourceDataset,(Guid?)e.SourceGenerationId),
   FuturesTradeReplayBatchRealtimeEvent e=>(e.SourceDataset,(Guid?)e.SourceGenerationId),
   LiveTickTradeServiceEvent e=>(e.Dataset,(Guid?)null),LiveTickQuoteServiceEvent e=>(e.Dataset,(Guid?)null),
   _=>throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_TYPE_NOT_DECLARED")};
  if(header.Item1 is{Length:>128})throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_SOURCE_HEADER_BOUND");
  object message=original!;MessageOrigins.Capture(message,clock);var origin=MessageOrigins.Get(message)??throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_ORIGIN_REQUIRED");
  var bounded=new NativeJournalBoundedBuffer(checked((int)Math.Min(1048576,maxBytes-bytes)));MessagePackSerializer.Serialize(bounded,original,MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));var encoded=bounded.Written.ToArray();if(encoded.Length>1048576||retained.Count>=maxEvents||checked(bytes+encoded.Length)>maxBytes)throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_BOUND");
  retained.Add(new(typeof(T).AssemblyQualifiedName!,"TypedMessagePack.ContractlessStandard.v1",encoded.Length,Convert.ToHexStringLower(SHA256.HashData(encoded)),Convert.ToBase64String(encoded),origin,header.Item1,header.Item2));bytes+=encoded.Length;
 }
 public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent e)=>PublishAsync(e,CancellationToken.None);
 public async ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent e,CancellationToken token){token.ThrowIfCancellationRequested();Record(e);await source.ConsumeOriginalPublicationAsync(e,token).ConfigureAwait(false);}
 public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent e){Record(e);return ValueTask.CompletedTask;}
 public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent e,ITickQuoteBufferLease lease){try{Record(e);}finally{lease.Dispose();}return ValueTask.CompletedTask;}
 public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent e){Record(e);return ValueTask.CompletedTask;}
 public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent e){Record(e);return ValueTask.CompletedTask;}
 public ValueTask PublishAsync(LiveTickQuoteServiceEvent e){Record(e);return ValueTask.CompletedTask;}
 public ValueTask PublishAsync(LiveTickTradeServiceEvent e){Record(e);return ValueTask.CompletedTask;}
 public ValueTask StopAsync(){running=false;return ValueTask.CompletedTask;}
 public ValueTask DisposeAsync(){running=false;return ValueTask.CompletedTask;}
}





