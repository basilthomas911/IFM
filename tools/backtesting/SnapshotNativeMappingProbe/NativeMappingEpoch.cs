using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeFeedDriver;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotNativeMappingProbe;
public sealed record MappingPublication(string Sha256,string Encoding,string Base64,uint Kind,long? NativeTradeOrdinal,Guid? NativeTradeStreamEpoch,long? TradeProviderSequence,long? QuoteProviderSequence);
public sealed record MappingReadCut(DateOnly ValueDate,DateTimeOffset AtUtc,long Revision,ImmutableArray<MappingPublication> Values);
public sealed record MappingAcknowledgment(ulong OriginalRawOrdinal,ulong AssignedNativeSequence,uint OriginalProviderSequence,
 string OriginalAppliedPublicFieldsSha256,string OriginalAppliedPublicFieldsJson,ImmutableArray<MappingPublication> ApplyPublications,
 MappingReadCut ReadCutFrozenDuringOriginalFrame);
/// <summary>Decorator over the genuine existing epoch. It neither synthesizes output nor acknowledges
/// failed work. The bounded, copied read cut is frozen during the original publication frame; its receipt is committed only after real ACK returns.</summary>
public sealed class NativeMappingEpoch:IReplayMarketEpoch
{
 readonly IReplayMarketEpoch actual;readonly Func<ReplayNativeReadCut> readCut;readonly int maximum;readonly string contract;ReplayMarketFrame? pending;ReplayPublications output;MappingReadCut? frozenCut;int dispatched;
 readonly List<MappingAcknowledgment> receipts=[];bool failed;
 static readonly JsonSerializerOptions json=new(){IncludeFields=true};
 public NativeMappingEpoch(IReplayMarketEpoch actual,Func<ReplayNativeReadCut> readCut,int maximum,string contract)
 {if(maximum is <1 or >4096)throw new ArgumentOutOfRangeException(nameof(maximum));this.actual=actual;this.readCut=readCut;this.maximum=maximum;this.contract=contract;}
 public Guid Generation=>actual.Generation;
 public string? PendingRawPublicFieldsJson=>pending is{} raw?JsonSerializer.Serialize(raw,json):null;
 public string? PendingAppliedWireFrameBase64=>pending is{} raw?Convert.ToBase64String(ReplayProcessWire.EncodeFrame(raw,Generation)):null;
 public DateTimeOffset? LastSuccessfulNativeClockUtc{get;private set;}
 public MappingAcknowledgment[] Receipts=>receipts.ToArray();
 public void Register(uint i,ushort p,string c,long t,bool v)=>actual.Register(i,p,c,t,v);
 public void RegisterSource(uint s,ReadOnlySpan<uint> i)=>actual.RegisterSource(s,i);
 public void CompleteWarmup(uint i)=>actual.CompleteWarmup(i);
 public void AdvanceClock(DateTimeOffset at){if(pending is not null||failed)throw new InvalidOperationException("MAPPING.ADVANCE_BEFORE_REAL_ACK");actual.AdvanceClock(at);LastSuccessfulNativeClockUtc=at;}
 public ReplayPublications Apply(ReplayMarketFrame frame)
 {
  if(pending is not null||failed||receipts.Count>=maximum)throw new InvalidOperationException("MAPPING.BOUNDED_ONE_PENDING_FRAME");
  if(frame.Ordinal==0||frame.Sequence==0||frame.EventNs<=0||frame.ReceiveNs<=0)throw new InvalidDataException("MAPPING.ORIGINAL_INPUT_IDENTITY");
  pending=frame;try{output=actual.Apply(frame);if(output.Count>2||output.AlreadyCommitted)throw new InvalidDataException("MAPPING.FRESH_SOURCE_OUTPUT_REQUIRED");dispatched=0;if(output.Count==0)FreezeCut();return output;}catch{failed=true;throw;}
 }
 public void Acknowledge(ulong sequence)
 {
  if(pending is not{} original||original.Sequence!=sequence||failed)throw new InvalidOperationException("MAPPING.ACK_ORIGINAL_PENDING_REQUIRED");
  try{
   var cut=frozenCut??throw new InvalidDataException("MAPPING.ORIGINAL_FRAME_READ_CUT_NOT_FROZEN");if(dispatched!=output.Count)throw new InvalidDataException("MAPPING.PUBLICATION_DISPATCH_INCOMPLETE");
   var publications=ImmutableArray.CreateBuilder<MappingPublication>();if(output.Count>0)publications.Add(Copy(output.First));if(output.Count>1)publications.Add(Copy(output.Second));
   var bytes=JsonSerializer.SerializeToUtf8Bytes(original,json);
   var receipt=new MappingAcknowledgment(original.Ordinal,sequence,original.ProviderSequence,Convert.ToHexStringLower(SHA256.HashData(bytes)),System.Text.Encoding.UTF8.GetString(bytes),publications.ToImmutable(),cut);
   actual.Acknowledge(sequence); // Receipt must never precede this actual RPC.
   receipts.Add(receipt);
   pending=null;frozenCut=null;
  }catch{failed=true;throw;}
 }
 public void ObserveDispatchedPublication()
 {
  if(pending is null||failed||dispatched>=output.Count)throw new InvalidOperationException("MAPPING.EXTRA_OR_UNOWNED_PUBLICATION");
  dispatched++;FreezeCut();
 }
 void FreezeCut()
 {
  var cut=readCut();if(pending is not{} original||cut.AtUtc!=ReplayInputMerge.ClockInstant(original.AvailableNs))throw new InvalidDataException("MAPPING.READ_CUT_MUST_BE_ORIGINAL_FRAME_TIME");if(cut.Values.Length>1)throw new InvalidDataException("MAPPING.SINGLE_CONTRACT_CUT_REQUIRED");
  frozenCut=new(cut.ValueDate,cut.AtUtc,cut.Revision,cut.Values.Select(v=>Copy(v.Publication)).ToImmutableArray());
 }
 MappingPublication Copy(TomasAI.IFM.Application.MarketData.Rust.Delivery.LivePublication value){var bytes=NativeReplayMarketPublicationAdapter.PublicationBytes(value);var has=value.TryGetMarketPrice(contract,TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures,out var price);return new(Convert.ToHexStringLower(SHA256.HashData(bytes)),"NativeLivePublication.ManagedAbi656.v1",Convert.ToBase64String(bytes),value.Source.Kind,has?price.Trade?.TradeOrdinal:null,has?price.Trade?.StreamEpochId:null,has?price.Trade?.SourceSequence:null,has?price.Quote?.SourceSequence:null);}
 public void StopAdmission()=>actual.StopAdmission();
 public void Dispose(){} // Borrow only. The existing BacktestingFileReplayProcess owner is the sole child/job disposer.
}
