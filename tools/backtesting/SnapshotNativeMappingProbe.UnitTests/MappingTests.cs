using Ifm.SnapshotNativeMappingProbe;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Backtesting.Replay;
public sealed class MappingTests
{
 static ReplayMarketFrame Raw(ulong ordinal=1407,ulong sequence=1380)=>new(){Source=1,Ordinal=ordinal,Sequence=sequence,ProviderSequence=1405,EventNs=1793822400000000001,ReceiveNs=1793822400000000099,AvailableNs=1793822400000000099,Instrument=10252,Publisher=1,Schema=2,Price=6002250000000,Bid=6002000000000,Ask=6002250000000,TradeSize=uint.MaxValue,Action=84,Side=66};
 [Fact]public void Ack_returns_before_cut_and_before_later_advance()
 {
  var native=new Epoch();var revision=1L;var calls=0;
  var epoch=new NativeMappingEpoch(native,()=>{Assert.Equal(0,native.Acks);Assert.Equal(0,native.Advances);calls++;return new(new(2026,11,4),ReplayInputMerge.ClockInstant(Raw().AvailableNs),revision,[]);},4,"ES20261218");
  epoch.Apply(Raw());Assert.Empty(epoch.Receipts);epoch.Acknowledge(1380);revision=99;epoch.AdvanceClock(DateTimeOffset.UnixEpoch.AddSeconds(1));
  var r=Assert.Single(epoch.Receipts);Assert.Equal(1407UL,r.OriginalRawOrdinal);Assert.Equal(1380UL,r.AssignedNativeSequence);Assert.Equal(1405U,r.OriginalProviderSequence);Assert.Equal(1,r.ReadCutFrozenDuringOriginalFrame.Revision);Assert.Equal(1,calls);
  Assert.Contains("1793822400000000001",r.OriginalAppliedPublicFieldsJson);Assert.Contains("4294967295",r.OriginalAppliedPublicFieldsJson);
 }
 [Fact]public void Failed_ack_has_no_receipt_and_cannot_advance_or_retry()
 {
  var native=new Epoch{RejectAck=true};var epoch=new NativeMappingEpoch(native,()=>new(new(2026,11,4),ReplayInputMerge.ClockInstant(Raw().AvailableNs),1,[]),4,"ES20261218");epoch.Apply(Raw());Assert.Throws<IOException>(()=>epoch.Acknowledge(1380));Assert.Empty(epoch.Receipts);Assert.Throws<InvalidOperationException>(()=>epoch.AdvanceClock(DateTimeOffset.UnixEpoch));Assert.Throws<InvalidOperationException>(()=>epoch.Acknowledge(1380));
 }
 [Fact]public void Wrong_sequence_never_reaches_ack_and_bound_rejects_before_apply()
 {
  var native=new Epoch();var epoch=new NativeMappingEpoch(native,()=>new(new(2026,11,4),ReplayInputMerge.ClockInstant(Raw().AvailableNs),1,[]),1,"ES20261218");epoch.Apply(Raw());Assert.Throws<InvalidOperationException>(()=>epoch.Acknowledge(1407));Assert.Equal(0,native.Acks);epoch.Acknowledge(1380);Assert.Throws<InvalidOperationException>(()=>epoch.Apply(Raw(1469,1442)));Assert.Equal(1,native.Applies);
 }
 [Fact]public void Decorator_never_disposes_actual_child_owner(){var n=new Epoch();new NativeMappingEpoch(n,()=>throw new Exception(),1,"ES20261218").Dispose();Assert.False(n.Disposed);}
 [Theory][InlineData(0)][InlineData(4097)]public void Finite_roster_required(int n)=>Assert.Throws<ArgumentOutOfRangeException>(()=>new NativeMappingEpoch(new Epoch(),()=>throw new Exception(),n,"ES20261218"));
 [Fact]public void Future_cut_rejects_before_ack_and_missing_publication_never_acknowledges()
 {
  var n=new Epoch();var e=new NativeMappingEpoch(n,()=>new(new(2026,11,4),ReplayInputMerge.ClockInstant(Raw().AvailableNs).AddTicks(1),1,[]),2,"ES20261218");
  Assert.Throws<InvalidDataException>(()=>e.Apply(Raw()));Assert.Equal(0,n.Acks);Assert.Empty(e.Receipts);
  n=new Epoch{OutputCount=1};e=new NativeMappingEpoch(n,()=>throw new Exception("No publication dispatched"),2,"ES20261218");e.Apply(Raw());Assert.Throws<InvalidDataException>(()=>e.Acknowledge(1380));Assert.Equal(0,n.Acks);Assert.Empty(e.Receipts);
 }
 [Fact]public unsafe void Native_trade_tuple_and_full_apply_bytes_remain_distinct_from_raw_and_provider()
 {
  var n=new Epoch{OutputCount=1};var generation=n.Generation;var b=generation.ToByteArray();var value=new TomasAI.IFM.Application.MarketData.Rust.Delivery.LivePublication{Size=656,Flags=7,Update=3,Source=new(){Size=128,Lane=TomasAI.IFM.Application.MarketData.Rust.Delivery.MarketDataLane.FuturesGlbx,Kind=2,Instrument=10252,GenerationLow=System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(b),GenerationHigh=System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(8))}};
  var ticks=ReplayInputMerge.ClockInstant(Raw().AvailableNs).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks;
  value.Fields[0]=20261104;value.Fields[14]=1405;value.Fields[15]=ticks-2;value.Fields[16]=ticks-1;value.Fields[17]=6002250000000;value.Fields[18]=1;value.Fields[22]=(long)value.Source.GenerationLow;value.Fields[23]=(long)value.Source.GenerationHigh;value.Fields[24]=1399;value.Fields[63]=ticks;
  n.Publication=value;
  var e=new NativeMappingEpoch(n,()=>new(new(2026,11,4),ReplayInputMerge.ClockInstant(Raw().AvailableNs),1,[]),2,"ES20261218");e.Apply(Raw());e.ObserveDispatchedPublication();e.Acknowledge(1380);
  var receipt=Assert.Single(e.Receipts);var pub=Assert.Single(receipt.ApplyPublications);Assert.Equal(1399,pub.NativeTradeOrdinal);Assert.Equal(generation,pub.NativeTradeStreamEpoch);Assert.Equal(1405,pub.TradeProviderSequence);Assert.Equal(656,Convert.FromBase64String(pub.Base64).Length);Assert.Equal(1407UL,receipt.OriginalRawOrdinal);Assert.Equal(1380UL,receipt.AssignedNativeSequence);
 }
 sealed class Epoch:IReplayMarketEpoch
 {
  public Guid Generation{get;}=Guid.NewGuid();public bool RejectAck,Disposed;public int Acks,Advances,Applies;public uint OutputCount;public TomasAI.IFM.Application.MarketData.Rust.Delivery.LivePublication Publication;
  public void Register(uint i,ushort p,string c,long t,bool v){} public void RegisterSource(uint s,ReadOnlySpan<uint> i){} public void CompleteWarmup(uint i){} public void StopAdmission(){}public void Dispose()=>Disposed=true;
  public void AdvanceClock(DateTimeOffset at)=>Advances++;public ReplayPublications Apply(ReplayMarketFrame f){Applies++;return new(OutputCount,false,Publication,default);}public void Acknowledge(ulong s){if(RejectAck)throw new IOException("actual RPC failed");Acks++;}
 }
}

