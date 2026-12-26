using System.Data.Common;
namespace Ifm.SnapshotNativeRawTickStore;

public sealed record NativeTickColumn(string Name,string SqlType,object? Value);
/// <summary>Fixed parameterized PostgreSQL layout for the exact normalized source values.</summary>
public static class NativeTickSql
{
 public const string Events="public.harness_native_tick_events";
 public const string Quotes="public.harness_native_quote_cells";
 public static NativeTickColumn[] Columns(NativeTickStoreScope scope,NativeTickRecord row)
 {
  var h=row.Header;var t=row.Trade;
  return [new("run_id","uuid",scope.RunId),new("generation","bigint",scope.Generation),new("event_kind","integer",(int)row.Kind),new("event_id","uuid",h.EventId),
   new("event_log_id","bigint",h.EventSourceId),new("command_id","uuid",h.CommandId),new("aggregate_id","text",h.AggregateId),new("event_source","text",h.EventSource),
   new("received_ticks","bigint",h.ReceivedTicks),new("received_kind","integer",h.ReceivedKind),new("schema_version","integer",h.SchemaVersion),new("asset_type","integer",h.AssetType),
   new("contract_id","text",h.Contract),new("value_date","date",h.ValueDate),new("tick_sequence","bigint",h.TickSequence),new("timestamp_ticks","bigint",h.TimestampTicks),new("timestamp_kind","integer",h.TimestampKind),
   new("dataset","text",h.Dataset),new("definition_date","date",h.DefinitionDate),new("publisher_id","integer",h.Publisher),new("instrument_id","bigint",h.Instrument),new("source_dataset","text",h.SourceDataset),new("source_generation_id","uuid",h.SourceGeneration),
   new("emission_reason","integer",row.EmissionReason),new("quote_count","integer",row.Quotes.Length),new("provider_sequence","bigint",t is{} trade?(long)trade.SourceSequence:null),
   new("event_ns","bigint",t?.EventTimestampNanoseconds),new("receive_ns","bigint",t?.ReceiveTimestampNanoseconds),new("header_flags","integer",t is{} a?(int)a.HeaderFlags:null),
   new("price_raw","bigint",t?.PriceRaw),new("price","numeric",t?.Price),new("size","bigint",t is{} b?(long)b.Size:null),new("action","integer",t is{} c?(int)c.Action:null),
   new("side","integer",t is{} d?(int)d.Side:null),new("dbn_flags","integer",t is{} e?(int)e.DbnFlags:null),
   new("payload","bytea",row.OriginalPayload.ToArray()),new("payload_sha256","text",row.OriginalPayloadSha256),new("source_sha256","text",row.SourceSha256),new("retained_bytes","bigint",NativeTickRecordFactory.RetainedBytes(row))];
 }
 public static string CreateEvents(NativeTickColumn[] columns)=>$"CREATE TABLE IF NOT EXISTS {Events} ("+string.Join(',',columns.Select(c=>c.Name+" "+c.SqlType))+",PRIMARY KEY(run_id,generation,event_kind,event_id))";
 public const string CreateQuotes="""
 CREATE TABLE IF NOT EXISTS public.harness_native_quote_cells (
 run_id uuid NOT NULL,generation bigint NOT NULL,event_kind integer NOT NULL,event_id uuid NOT NULL,cell_index integer NOT NULL,
 provider_sequence bigint NOT NULL,event_ns bigint NOT NULL,receive_ns bigint NOT NULL,header_flags integer NOT NULL,
 bid_price_raw bigint NOT NULL,bid_price numeric NULL,bid_size bigint NOT NULL,bid_count bigint NOT NULL,
 ask_price_raw bigint NOT NULL,ask_price numeric NULL,ask_size bigint NOT NULL,ask_count bigint NOT NULL,
 PRIMARY KEY(run_id,generation,event_kind,event_id,cell_index),
 FOREIGN KEY(run_id,generation,event_kind,event_id) REFERENCES public.harness_native_tick_events(run_id,generation,event_kind,event_id))
 """;
 public static string Insert(NativeTickColumn[] columns)=>$"INSERT INTO {Events} ("+string.Join(',',columns.Select(c=>c.Name))+") VALUES ("+string.Join(',',columns.Select((c,i)=>"$"+(i+1)+"::"+c.SqlType))+") ON CONFLICT DO NOTHING";
 public static string Select(NativeTickColumn[] columns)=>"SELECT "+string.Join(',',columns.Select(c=>c.Name))+$" FROM {Events} WHERE run_id=$1 AND generation=$2 AND event_kind=$3 AND event_id=$4";
 public static bool Equal(object? expected,object? actual)
 {
  if(actual is DBNull)actual=null;
  if(expected is byte[] a&&actual is byte[] b)return a.AsSpan().SequenceEqual(b);
  if(expected is DateOnly date&&actual is DateTime time)return date==DateOnly.FromDateTime(time);
  return Equals(expected,actual);
 }
 public static object?[] ReadColumns(DbDataReader reader,int count)
 {var values=new object?[count];for(var i=0;i<count;i++)values[i]=reader.IsDBNull(i)?null:reader.GetValue(i);return values;}
 public const string InsertQuotes="""
 INSERT INTO public.harness_native_quote_cells
 (run_id,generation,event_kind,event_id,cell_index,provider_sequence,event_ns,receive_ns,header_flags,bid_price_raw,bid_price,bid_size,bid_count,ask_price_raw,ask_price,ask_size,ask_count)
 SELECT $1,$2,$3,$4,q.* FROM UNNEST($5::integer[],$6::bigint[],$7::bigint[],$8::bigint[],$9::integer[],$10::bigint[],$11::numeric[],$12::bigint[],$13::bigint[],$14::bigint[],$15::numeric[],$16::bigint[],$17::bigint[]) AS q
 """;
 public const string SelectQuotes="""
 SELECT provider_sequence,event_ns,receive_ns,header_flags,bid_price_raw,bid_price,bid_size,bid_count,ask_price_raw,ask_price,ask_size,ask_count
 FROM public.harness_native_quote_cells WHERE run_id=$1 AND generation=$2 AND event_kind=$3 AND event_id=$4 ORDER BY cell_index
 """;
}
