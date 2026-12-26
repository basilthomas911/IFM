using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeRawTickStore;

public sealed record NativeTickStoreScope(Guid RunId,long Generation,string Database,string Principal,string Dataset,
 string Contract,DateOnly ValueDate,Guid SourceGeneration,uint Instrument,ushort Publisher);
public sealed record NativeTickStoreLimits(int MaximumRows,int MaximumPayloadBytes,long MaximumTotalBytes,int MaximumQuoteCells)
{
 public void Validate(){if(MaximumRows is <1 or >131072||MaximumPayloadBytes is <1 or >1048576||MaximumTotalBytes<MaximumPayloadBytes||MaximumTotalBytes>268435456||MaximumQuoteCells is <1 or >4096)throw new InvalidDataException("RAW_TICK.FINITE_BOUNDS_REQUIRED");}
}
public sealed record NativeTickHeader(Guid EventId,long EventSourceId,Guid CommandId,string AggregateId,string EventSource,
 long ReceivedTicks,int ReceivedKind,int SchemaVersion,int AssetType,string Contract,DateOnly ValueDate,long TickSequence,
 long TimestampTicks,int TimestampKind,string Dataset,DateOnly DefinitionDate,int Publisher,long Instrument,string SourceDataset,Guid SourceGeneration);
public sealed record NativeTickRecord(byte Kind,NativeTickHeader Header,FuturesTickTradeData? Trade,int? EmissionReason,
 ImmutableArray<FuturesTickQuoteData> Quotes,ImmutableArray<byte> OriginalPayload,string OriginalPayloadSha256,string SourceSha256);

/// <summary>Copies only original normalized fields. It does not construct native stream/ordinal facts
/// absent from this existing DTO, alter price arithmetic, or manufacture a financial/event-log identity.</summary>
public static class NativeTickRecordFactory
{
 public static NativeTickRecord Trade(NativeTickStoreScope scope,NativeTickStoreLimits limits,FuturesTickTradeDataInsertedEvent source)
 {
  ArgumentNullException.ThrowIfNull(source);var h=Header(source.Id,source.EventId,source.CommandId,source.AggregateId,source.EventSource,source.ReceivedOn,source.SchemaVersion,source.AssetTypeId,source.TickDataId,source.Dataset,source.DefinitionDate,source.PublisherId,source.InstrumentId,source.SourceDataset,source.SourceGenerationId);
  Require(scope,limits,h,source.EntityId.ContractId,source.EntityId.ValueDate);var payload=MessagePackSerializer.Serialize(source);
  return Seal(new(1,h,source.TradeData,null,[],payload.ToImmutableArray(),"",""),limits);
 }
 public static NativeTickRecord Quote(NativeTickStoreScope scope,NativeTickStoreLimits limits,FuturesTickQuoteDataInsertedEvent source)
 {
  ArgumentNullException.ThrowIfNull(source);var h=Header(source.Id,source.EventId,source.CommandId,source.AggregateId,source.EventSource,source.ReceivedOn,source.SchemaVersion,source.AssetTypeId,source.TickDataId,source.Dataset,source.DefinitionDate,source.PublisherId,source.InstrumentId,source.SourceDataset,source.SourceGenerationId);
  Require(scope,limits,h,source.EntityId.ContractId,source.EntityId.ValueDate);
  if(source.QuoteCount<1||source.QuoteCount>limits.MaximumQuoteCells||source.QuoteCount!=source.QuoteData.Count)throw new InvalidDataException("RAW_TICK.COMPLETE_ORIGINAL_QUOTE_SEGMENT_REQUIRED");
  var cells=source.QuoteData.Items.ToArray().ToImmutableArray();var payload=MessagePackSerializer.Serialize(source);
  return Seal(new(2,h,null,(int)source.EmissionReason,cells,payload.ToImmutableArray(),"",""),limits);
 }
 static NativeTickHeader Header(Guid id,long eventId,Guid commandId,string aggregate,string eventSource,DateTime received,int schema,AssetTypeId asset,TickDataId tick,string dataset,DateOnly definition,int publisher,long instrument,string sourceDataset,Guid sourceGeneration)
  =>new(id,eventId,commandId,aggregate,eventSource,received.Ticks,(int)received.Kind,schema,(int)asset,tick.ContractId,tick.ValueDate,tick.SequenceId,tick.TimestampUtc.Ticks,(int)tick.TimestampUtc.Kind,dataset,definition,publisher,instrument,sourceDataset,sourceGeneration);
 static void Require(NativeTickStoreScope s,NativeTickStoreLimits limits,NativeTickHeader h,string contract,DateOnly date)
 {
  limits.Validate();if(s.RunId==Guid.Empty||s.Generation<1||s.SourceGeneration==Guid.Empty||s.Instrument==0||s.Publisher==0||s.Dataset!="GLBX.MDP3"||s.Contract is not{Length:10}||!s.Contract.StartsWith("ES",StringComparison.Ordinal)||s.ValueDate==default||
   h.EventId==Guid.Empty||h.AssetType!=(int)AssetTypeId.Futures||h.SourceGeneration!=s.SourceGeneration||h.SourceDataset!=s.Dataset||h.Dataset!=s.Dataset||h.Contract!=s.Contract||contract!=s.Contract||h.ValueDate!=s.ValueDate||date!=s.ValueDate||h.Instrument!=s.Instrument||h.Publisher!=s.Publisher||h.TickSequence<0||h.AggregateId is not{Length:<=2048}||h.EventSource is not{Length:<=256})
   throw new InvalidDataException("RAW_TICK.EXACT_ORIGINAL_SOURCE_SCOPE_REQUIRED");
 }
 static NativeTickRecord Seal(NativeTickRecord row,NativeTickStoreLimits limits)
 {
  if(row.OriginalPayload.Length>limits.MaximumPayloadBytes)throw new InvalidDataException("RAW_TICK.PAYLOAD_BOUND");
  row=row with{OriginalPayloadSha256=Convert.ToHexStringLower(SHA256.HashData(row.OriginalPayload.AsSpan()))};
  return row with{SourceSha256=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row)))};
 }
 public static long RetainedBytes(NativeTickRecord row)=>checked(row.OriginalPayload.Length+JsonSerializer.SerializeToUtf8Bytes(row).LongLength);
 public static NativeTickRecord ReconstructColumns(NativeTickStoreScope scope,NativeTickStoreLimits limits,object?[] values)
 {
  if(values.Length!=39)throw new InvalidDataException("RAW_TICK.EXACT_COLUMN_ROSTER_REQUIRED");
  var kind=(int)values[2]!;var payload=(byte[])values[35]!;
  if(payload.Length>limits.MaximumPayloadBytes)throw new InvalidDataException("RAW_TICK.ACTUAL_PAYLOAD_BOUND");
  var received=new DateTime((long)values[8]!,checked((DateTimeKind)(int)values[9]!));
  var timestamp=new DateTime((long)values[15]!,checked((DateTimeKind)(int)values[16]!));
  var generation=(Guid)values[22]!;var dataset=(string)values[21]!;
  var options=MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
  if(kind==1)
  {
   var source=MessagePackSerializer.Deserialize<FuturesTickTradeDataInsertedEvent>(payload,options);
   return Trade(scope,limits,source with{ReceivedOn=received,TickDataId=source.TickDataId with{TimestampUtc=timestamp},SourceDataset=dataset,SourceGenerationId=generation});
  }
  if(kind==2)
  {
   var source=MessagePackSerializer.Deserialize<FuturesTickQuoteDataInsertedEvent>(payload,options);
   try{return Quote(scope,limits,source with{ReceivedOn=received,TickDataId=source.TickDataId with{TimestampUtc=timestamp},SourceDataset=dataset,SourceGenerationId=generation});}
   finally{source.QuoteData.Dispose();}
  }
  throw new InvalidDataException("RAW_TICK.UNKNOWN_SOURCE_EVENT_KIND");
 }
}
