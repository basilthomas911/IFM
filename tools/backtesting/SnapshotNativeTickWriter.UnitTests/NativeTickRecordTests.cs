using System.Collections.Immutable;
using MessagePack;
using Ifm.SnapshotNativeRawTickStore;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeTickWriterTests;

public sealed class NativeTickRecordTests
{
 static readonly NativeTickStoreScope Scope=new(Guid.NewGuid(),1,"owned_db","owned_principal","GLBX.MDP3","ES20261218",new(2026,11,4),Guid.NewGuid(),10252,1);
 static readonly NativeTickStoreLimits Limits=new(8192,1048576,16777216,4096);
 static readonly DateTime At=new(2026,11,4,14,30,0,DateTimeKind.Utc);
 static FuturesTickTradeDataInsertedEvent Trade()=>new(){Id=Guid.NewGuid(),EntityId=new(Scope.Contract,Scope.ValueDate,AssetTypeId.Futures),TickDataId=new(Scope.Contract,Scope.ValueDate,42,At),AssetTypeId=AssetTypeId.Futures,Dataset=Scope.Dataset,SourceDataset=Scope.Dataset,SourceGenerationId=Scope.SourceGeneration,DefinitionDate=Scope.ValueDate,PublisherId=Scope.Publisher,InstrumentId=Scope.Instrument,ReceivedOn=At.AddTicks(7),
  TradeData=new(uint.MaxValue,1793822400000000001,1793822400000000099,255,6000250000000,6000.2500m,uint.MaxValue,255,254,253)};
 static FuturesTickQuoteDataInsertedEvent Quote(FuturesTickQuoteData[] cells)=>new(){Id=Guid.NewGuid(),EntityId=new(Scope.Contract,Scope.ValueDate,AssetTypeId.Futures),TickDataId=new(Scope.Contract,Scope.ValueDate,43,At),AssetTypeId=AssetTypeId.Futures,Dataset=Scope.Dataset,SourceDataset=Scope.Dataset,SourceGenerationId=Scope.SourceGeneration,DefinitionDate=Scope.ValueDate,PublisherId=Scope.Publisher,InstrumentId=Scope.Instrument,ReceivedOn=At,QuoteCount=(ushort)cells.Length,QuoteData=new(cells,(ushort)cells.Length)};
 [Fact]public void Trade_columns_preserve_original_uint_width_nanoseconds_decimal_and_clock_kind()
 {
  var source=Trade();var row=NativeTickRecordFactory.Trade(Scope,Limits,source);var columns=NativeTickSql.Columns(Scope,row).ToDictionary(c=>c.Name,c=>c.Value);
  Assert.Equal(source.TradeData,row.Trade);Assert.Equal(1793822400000000001L,columns["event_ns"]);Assert.Equal(1793822400000000099L,columns["receive_ns"]);
  Assert.Equal((long)uint.MaxValue,columns["provider_sequence"]);Assert.Equal((long)uint.MaxValue,columns["size"]);Assert.Equal(6000.2500m,columns["price"]);
  Assert.Equal(source.ReceivedOn.Ticks,columns["received_ticks"]);Assert.Equal((int)DateTimeKind.Utc,columns["received_kind"]);
  Assert.Equal(MessagePackSerializer.Serialize(source),row.OriginalPayload.ToArray());Assert.Equal(source.SourceGenerationId,columns["source_generation_id"]);
  Assert.Equal(39,columns.Count);Assert.Null(columns["emission_reason"]);
 }
 [Fact]public void Quote_copy_survives_original_pooled_buffer_reuse_and_retains_unavailable_raw_sentinels()
 {
  var cell=new FuturesTickQuoteData(uint.MaxValue,1793822400000000001,1793822400000000099,255,long.MinValue,null,uint.MaxValue,uint.MaxValue,6000250000000,6000.2500m,uint.MaxValue,uint.MaxValue);
  var buffer=new[]{cell};var source=Quote(buffer);var row=NativeTickRecordFactory.Quote(Scope,Limits,source);var payload=row.OriginalPayload.ToArray();buffer[0]=default;
  Assert.Equal(cell,Assert.Single(row.Quotes));Assert.Null(row.Quotes[0].BidPrice);Assert.Equal(long.MinValue,row.Quotes[0].BidPriceRaw);Assert.Equal(payload,row.OriginalPayload.ToArray());
  Assert.Null(NativeTickSql.Columns(Scope,row).Single(c=>c.Name=="provider_sequence").Value);
 }
 [Fact]public void Ignored_transport_headers_are_preserved_separately_from_unchanged_MessagePack_bytes()
 {
  var source=Trade();var a=NativeTickRecordFactory.Trade(Scope,Limits,source);var next=Scope with{SourceGeneration=Guid.NewGuid()};
  var b=NativeTickRecordFactory.Trade(next,Limits,source with{SourceGenerationId=next.SourceGeneration});
  Assert.Equal(a.OriginalPayloadSha256,b.OriginalPayloadSha256);Assert.NotEqual(a.SourceSha256,b.SourceSha256);Assert.NotEqual(a.Header.SourceGeneration,b.Header.SourceGeneration);
 }
 [Fact]public void Foreign_or_absent_generation_and_partial_quote_segments_never_qualify_as_source_writes()
 {
  Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.Trade(Scope,Limits,Trade()with{SourceGenerationId=Guid.Empty}));
  var quote=Quote([default]);Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.Quote(Scope,Limits,quote with{QuoteCount=2}));
  Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.Trade(Scope,Limits,Trade()with{InstrumentId=Scope.Instrument+1}));
 }
 [Fact]public void Exact_payload_and_segment_limits_reject_without_changing_the_original_event()
 {
  var source=Trade();var bytes=MessagePackSerializer.Serialize(source).Length;
  Assert.Equal(bytes,NativeTickRecordFactory.Trade(Scope,Limits with{MaximumPayloadBytes=bytes},source).OriginalPayload.Length);
  Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.Trade(Scope,Limits with{MaximumPayloadBytes=bytes-1},source));
  Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.Quote(Scope,Limits with{MaximumQuoteCells=1},Quote([default,default])));
  Assert.Equal(bytes,MessagePackSerializer.Serialize(source).Length);
 }
 [Fact]public void Readback_comparison_checks_actual_bytes_values_and_types_not_only_a_stored_hash()
 {
  Assert.True(NativeTickSql.Equal(new byte[]{1,2},new byte[]{1,2}));Assert.False(NativeTickSql.Equal(new byte[]{1,2},new byte[]{1,3}));
  Assert.False(NativeTickSql.Equal(6000.25m,"6000.25"));Assert.False(NativeTickSql.Equal(1793822400000000001L,1793822400000000000L));
  Assert.True(NativeTickSql.Equal(Scope.ValueDate,Scope.ValueDate.ToDateTime(TimeOnly.MinValue)));Assert.False(NativeTickSql.Equal(Scope.ValueDate,Scope.ValueDate.AddDays(1).ToDateTime(TimeOnly.MinValue)));
 }
 [Theory][InlineData(false)][InlineData(true)]public void Actual_original_payload_reconstruction_validates_all_columns_and_detects_price_or_header_tampering(bool quote)
 {
  var record=quote?NativeTickRecordFactory.Quote(Scope,Limits,Quote([new(99,1793822400000000001,1793822400000000099,255,long.MinValue,null,uint.MaxValue,1,6000250000000,6000.25m,3,4)])):NativeTickRecordFactory.Trade(Scope,Limits,Trade());
  var columns=NativeTickSql.Columns(Scope,record);var actual=columns.Select(c=>c.Value).ToArray();var restored=NativeTickRecordFactory.ReconstructColumns(Scope,Limits,actual);
  Assert.Equal(record.SourceSha256,restored.SourceSha256);Assert.Equal(record.OriginalPayloadSha256,restored.OriginalPayloadSha256);
  Assert.All(NativeTickSql.Columns(Scope,restored).Select((c,i)=>(c,i)),x=>Assert.True(NativeTickSql.Equal(x.c.Value,actual[x.i])));
  actual[30]=123.25m;var derived=NativeTickSql.Columns(Scope,NativeTickRecordFactory.ReconstructColumns(Scope,Limits,actual));Assert.False(NativeTickSql.Equal(derived[30].Value,actual[30]));
  actual[22]=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>NativeTickRecordFactory.ReconstructColumns(Scope,Limits,actual));
 }
}
