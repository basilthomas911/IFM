using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;
public sealed partial class ObservedNativeJournalEpoch
{
 static string PublicationHash(LivePublication publication)=>Hash(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref publication,1)));
 public ReplayPublications Apply(ReplayMarketFrame input)
 {
  lock(gate)
  {
   Active();var hash=InputHash(input);
   if(pending is{} existing){if(existing.Failed||existing.Appending||existing.Input.Sequence!=input.Sequence||existing.InputHash!=hash)throw new InvalidDataException("NATIVE.JOURNAL.PENDING_INPUT_CHANGED");}
   else{
    if(acknowledged.Count>=binding.MaximumFrames||input.Sequence!=lastAcknowledged+1||input.Ordinal<=lastRaw||input.Source!=binding.Source||
     input.Instrument!=binding.Instrument||input.Publisher!=binding.Publisher||input.EventNs<=0||input.ReceiveNs<=0||input.AvailableNs<=0)
     throw new InvalidDataException("NATIVE.JOURNAL.INPUT_SCOPE_OR_BOUND");
    pending=new(input,hash);
   }
   try{
    var output=native.Apply(input);if(output.Count>2||output.AlreadyCommitted)throw new InvalidDataException("NATIVE.JOURNAL.UNOBSERVED_OR_INVALID_APPLY");
    var hashes=ImmutableArray.CreateBuilder<string>();var expected=new Dictionary<(Guid,long),Expected>();
    foreach(var p in output.Count switch{0=>Array.Empty<LivePublication>(),1=>new[]{output.First},_=>new[]{output.First,output.Second}})
    {
     var generation=native.Generation.ToByteArray();
     if(p.Size!=656||p.Source.Size!=128||p.Source.Instrument!=binding.Instrument||p.Source.Lane!=MarketDataLane.FuturesGlbx||
      p.Source.GenerationLow!=BinaryPrimitives.ReadUInt64LittleEndian(generation)||p.Source.GenerationHigh!=BinaryPrimitives.ReadUInt64LittleEndian(generation.AsSpan(8))||
      p.ObservedAtUtc!=ReplayInputMerge.ClockInstant(input.AvailableNs))throw new InvalidDataException("NATIVE.JOURNAL.PUBLICATION_SCOPE");
     hashes.Add(PublicationHash(p));if(p.Update!=3)continue;
     if(p.Source.Kind!=2)throw new InvalidDataException("NATIVE.JOURNAL.NOT_AN_ACTUAL_TRADE_PUBLICATION");
     if(!p.TryGetMarketPrice(binding.Session.Contract,AssetTypeId.Futures,out var market)||market.ValueDate!=binding.Session.Date||market.PublisherId!=binding.Publisher||market.Trade is not{} trade||
      trade.StreamEpochId!=binding.NativeTradeEpoch||trade.TradeOrdinal<=0||trade.SourceSequence!=input.ProviderSequence||
      trade.LastPrice!=input.Price/1000000000m||trade.LastSize!=input.TradeSize||trade.EventTimestamp.UtcDateTime!=DateTime.UnixEpoch.AddTicks(input.EventNs/100)||
      trade.ReceiveTimestamp.UtcDateTime!=DateTime.UnixEpoch.AddTicks(input.ReceiveNs/100))throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_TRADE_MAPPING");
     if(!expected.TryAdd((trade.StreamEpochId,trade.TradeOrdinal),new(trade.StreamEpochId,trade.TradeOrdinal,trade.SourceSequence,trade.LastPrice,trade.LastSize,trade.EventTimestamp.UtcDateTime,trade.ReceiveTimestamp.UtcDateTime)))throw new InvalidDataException("NATIVE.JOURNAL.DUPLICATE_PUBLICATION");
    }
    if(pending.Observed&&!pending.PublicationHashes.SequenceEqual(hashes))throw new InvalidDataException("NATIVE.JOURNAL.RETRY_PUBLICATION_CHANGED");
    pending.Observed=true;pending.PublicationHashes=hashes.ToImmutable();foreach(var pair in expected)pending.Expected[pair.Key]=pair.Value;return output;
   }catch{pending.Failed=true;throw;}
  }
 }
}
