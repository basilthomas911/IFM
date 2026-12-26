using System.Collections.Immutable;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotNativeJournalProducer;

public sealed record NativeOriginalCommandReceipt(Guid OriginalPublicationId,Guid OriginalCommandId,
 Guid NativeTradeEpoch,long NativeTradeOrdinal,long OriginalEventNs,string FrozenCommandSha256,
 string OriginalPublicationSha256,string Delivery)
{public NativeOriginalCommandMaterial? OriginalCommand{get;init;}}

/// <summary>Consumes the ORIGINAL event emitted by the normal NativeFuturesPublication assembler.
/// This is a source-only route: no ITI actor, workflow, ordered-WAL acceptance or indicator readiness is
/// claimed. The downstream actual Apply/journal decorator independently proves its native association.</summary>
public sealed class NativeJournalOriginalCommandProducer
{
 readonly IFuturesItiSignalRealtimeContext context;readonly IEsDailyOrderedSourceConsumer consumer;
 readonly TimeProvider clock;readonly TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity identity;readonly FuturesItiOriginalCommandCapture capture;
 readonly string contract;readonly DateOnly date;readonly Guid epoch;readonly int maximum;
 readonly List<NativeOriginalCommandReceipt> receipts=[];long retainedCommandBytes;int busy;
 public NativeJournalOriginalCommandProducer(IFuturesItiSignalRealtimeContext context,
  IEsDailyOrderedSourceConsumer actualApplyJournal,TimeProvider clock,string contract,DateOnly date,Guid nativeTradeEpoch,int maximum)
 {
  if(clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity ownedClock||ownedClock.RunId is null||ownedClock.RunId==Guid.Empty||ownedClock.Generation is null||ownedClock.Generation==Guid.Empty||!ReferenceEquals(context.BusinessClock,clock)||!ReferenceEquals(context.EsDailySourceConsumer,actualApplyJournal)||
   contract is not{Length:10}||!contract.StartsWith("ES",StringComparison.Ordinal)||
   !DateOnly.TryParseExact(contract[2..],"yyyyMMdd",out _)||date==default||nativeTradeEpoch==Guid.Empty||maximum is <1 or >4096)
   throw new InvalidDataException("NATIVE.PRODUCER.EXACT_CONTEXT_SCOPE_REQUIRED");
  this.context=context;consumer=actualApplyJournal;this.clock=clock;identity=ownedClock;this.contract=contract;this.date=date;epoch=nativeTradeEpoch;this.maximum=maximum;capture=new(clock);
 }
 public int ReceiptCount{get{lock(receipts)return receipts.Count;}}
 public ImmutableArray<NativeOriginalCommandReceipt> Receipts{get{lock(receipts)return receipts.ToImmutableArray();}}
 public async ValueTask<bool> ConsumeOriginalPublicationAsync(FuturesMarketPriceUpdatedRealtimeEvent original,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new InvalidOperationException("NATIVE.PRODUCER.CONCURRENT_ORIGINAL_FRAME");
  try{
   if(identity.ReplayFrameId is null||original.Id==Guid.Empty||original.SourceDataset!="GLBX.MDP3"||original.SourceGenerationId!=identity.Generation||
    original.EntityId.ContractId!=contract||original.EntityId.ValueDate!=date||original.Price.ContractId!=contract||original.Price.ValueDate!=date)
    throw new InvalidDataException("NATIVE.PRODUCER.ORIGINAL_PUBLICATION_SCOPE");
   // The native assembler can publish quote/VWAP/statistics updates containing the last trade.
   // They are never new original trade triggers, and must not create another journal frame.
   if(original.UpdateSource!=FuturesMarketPriceUpdateSource.Trade||original.SourceTrade is null)return false;
   if(original.Price.Trade is not{} trade||trade.StreamEpochId!=epoch||trade.TradeOrdinal<=0)
    throw new InvalidDataException("NATIVE.PRODUCER.ORIGINAL_TRADE_EPOCH");
   lock(receipts)if(receipts.Count>=maximum)throw new InvalidDataException("NATIVE.PRODUCER.RECEIPT_BOUND");
   // Same normal creation capture as the ordinary publisher; source timestamps/DTO stay untouched.
   MessageOrigins.Capture(original,clock);
   var bytes=MessagePackSerializer.Serialize(original);var publicationHash=Hash(bytes);
   var command=capture.CaptureWithOrigin(original,context,stageOnly:false,verifiedEpochStart:false)
    ??throw new InvalidDataException("NATIVE.PRODUCER.CURRENT_CONTRACT_DISAGREES");
   var frozen=MessagePackSerializer.Serialize(command);
   var originalCommand=NativeOriginalCommandRetention.Prepare(frozen,retainedCommandBytes);
   await consumer.ConsumeAsync([command],token).ConfigureAwait(false);
   if(!bytes.AsSpan().SequenceEqual(MessagePackSerializer.Serialize(original))||!frozen.AsSpan().SequenceEqual(MessagePackSerializer.Serialize(command)))
    throw new InvalidDataException("NATIVE.PRODUCER.ORIGINAL_MUTATED");
   var receipt=new NativeOriginalCommandReceipt(original.Id,command.CommandId,trade.StreamEpochId,trade.TradeOrdinal,
    command.MorningObservation!.EventTimestampNanoseconds,Hash(frozen),publicationHash,
    "SourceOnly.NoOrderedWalAdmission.NoIndicatorReadiness.NoStrategyEvaluation"){OriginalCommand=originalCommand};
   lock(receipts){receipts.Add(receipt);retainedCommandBytes=checked(retainedCommandBytes+frozen.Length);}return true;
  }finally{Volatile.Write(ref busy,0);}
 }
 static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
}

