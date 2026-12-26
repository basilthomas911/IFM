using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessagePack;
using Npgsql;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record SourceJournalTableObservation(string Table,long Rows,string RowsSha256);
public sealed record SourceJournalFrameObservation(long JournalOrdinal,long EventNs,decimal Price,long Size,Guid? NativeEpoch,long? NativeOrdinal,Guid? OriginalObservationId);
public sealed record SourceJournalEventObservation(long EventVersion,long StreamVersion,Guid Id,string EventType,string PayloadSha256,int Frames){public SourceJournalFrameObservation[] NativeFrames{get;init;}=[];}
public sealed record SourceJournalSequenceObservation(string Name,long Start,long Increment,long LastValue,bool Called);
public sealed record SourceJournalDatabaseObservation(string Database,string Principal,bool Complete,bool HasUnclassifiedRows,bool HasFinancialEffects,string FinancialStateSha256,SourceJournalTableObservation[] Tables,SourceJournalEventObservation[] Events,string[] Diagnostics){public SourceJournalSequenceObservation[] Sequences{get;init;}=[];}
/// <summary>Independent read-only final-cut inspection. Only exact original source event contracts
/// are decoded; financial or unknown mixed-event rows are never an empty financial state.</summary>
public static partial class NativeJournalPostgresObservation
{
 public const int MaximumTables=128,MaximumRows=32768,MaximumRowBytes=4194304,MaximumTotalBytes=134217728;
 public static async Task<SourceJournalDatabaseObservation> InspectAsync(string connection,string database,string principal,EsDailySessionEntityId session,Guid journalEpoch,Guid nativeEpoch,NativeJournalInstrumentSource instrument,CancellationToken token)
 {
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(30));var ct=deadline.Token;
  await using var db=new NpgsqlConnection(connection);await db.OpenAsync(ct);
  await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
  await using(var command=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='15000ms';",db,tx))await command.ExecuteNonQueryAsync(ct);
  await using(var command=new NpgsqlCommand("SELECT current_database(),current_user",db,tx))await using(var r=await command.ExecuteReaderAsync(ct))if(!await r.ReadAsync(ct)||r.GetString(0)!=database||r.GetString(1)!=principal)throw new InvalidDataException("JOURNAL.OBSERVATION.EXACT_DATABASE_PRINCIPAL");
  var names=new List<(string Schema,string Name)>();
  await using(var command=new NpgsqlCommand("SELECT schemaname,tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1,2 LIMIT 129",db,tx))await using(var r=await command.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))names.Add((r.GetString(0),r.GetString(1)));}
  if(names.Count>MaximumTables)throw new InvalidDataException("JOURNAL.OBSERVATION.TABLE_BOUND");
  var tables=new List<SourceJournalTableObservation>();var diagnostics=new List<string>();var events=new List<SourceJournalEventObservation>();long total=0,rows=0;var unknown=false;var finance=false;
  foreach(var (schema,name) in names){ct.ThrowIfCancellationRequested();var key=schema+"."+name;if(!NativeJournalDeclaredSchema.ContainsTable(key)){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("UnexpectedTable:"+key);}using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long count=0;
   var sql=$"SELECT octet_length(to_jsonb(t)::text),CASE WHEN octet_length(to_jsonb(t)::text)<={MaximumRowBytes} THEN to_jsonb(t)::text ELSE NULL END FROM {Quote(schema)}.{Quote(name)} t ORDER BY to_jsonb(t)::text LIMIT {MaximumRows+1}";
   await using var command=new NpgsqlCommand(sql,db,tx);await using var r=await command.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct)){if(++rows>MaximumRows||r.GetInt32(0)>MaximumRowBytes||(total+=r.GetInt32(0))>MaximumTotalBytes||r.IsDBNull(1))throw new InvalidDataException("JOURNAL.OBSERVATION.ROW_BYTE_BOUND");var json=r.GetString(1);var bytes=Encoding.UTF8.GetBytes(json);digest.AppendData(BitConverter.GetBytes(bytes.Length));digest.AppendData(bytes);count++;
    using var doc=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=64});if(!IsSourceMetadataRow(key,doc.RootElement,session,instrument)){unknown=true;if(diagnostics.Count<64)diagnostics.Add("UnclassifiedRow:"+key);}
   }
   tables.Add(new(key,count,Convert.ToHexStringLower(digest.GetHashAndReset())));
  }
  if(names.Contains(("public","event_log"))){
   const string sql="SELECT l.eventversion,l.streamversion,n.eventtypename,l.eventpayload,s.eventstream FROM public.event_log l JOIN public.event_name_id n USING(eventnameid) JOIN public.event_stream_id s USING(eventstreamid) ORDER BY l.eventversion LIMIT 32769";
   await using var command=new NpgsqlCommand(sql,db,tx);await using var r=await command.ExecuteReaderAsync(ct);
   long decodedRows=0;while(await r.ReadAsync(ct)){decodedRows++;if(decodedRows>MaximumRows)throw new InvalidDataException("JOURNAL.OBSERVATION.EVENT_BOUND");var version=r.GetInt64(0);var revision=r.GetInt64(1);var type=r.GetString(2);var data=(byte[])r[3];if(r.GetString(4)!=session.CommandStream){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("ForeignEventStream");}
    try{events.Add(ValidateSourceEvent(version,revision,type,data,session,journalEpoch,nativeEpoch));}catch(InvalidDataException error){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add(error.Message);}
   }
   if(decodedRows!=tables.Single(t=>t.Table=="public.event_log").Rows){unknown=true;finance=true;diagnostics.Add("UnresolvedEventCatalogOrStream");}
  }
  if(events.Select(e=>e.Id).Distinct().Count()!=events.Count||!events.Select(e=>e.StreamVersion).SequenceEqual(Enumerable.Range(1,events.Count).Select(i=>(long)i))){unknown=true;finance=true;diagnostics.Add("DuplicateOriginalIdOrNoncontiguousSourceRevision");}
  var sequences=new List<SourceJournalSequenceObservation>();
  await using(var command=new NpgsqlCommand("SELECT schemaname,sequencename,start_value,increment_by FROM pg_sequences WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1,2 LIMIT 129",db,tx))await using(var r=await command.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))sequences.Add(new(r.GetString(0)+"."+r.GetString(1),r.GetInt64(2),r.GetInt64(3),0,false));}
  if(sequences.Count>128)throw new InvalidDataException("JOURNAL.OBSERVATION.SEQUENCE_BOUND");
  for(var i=0;i<sequences.Count;i++){var item=sequences[i];var parts=item.Name.Split('.');await using var command=new NpgsqlCommand($"SELECT last_value,is_called FROM {Quote(parts[0])}.{Quote(parts[1])}",db,tx);await using var r=await command.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))throw new InvalidDataException("JOURNAL.OBSERVATION.SEQUENCE_MISSING");item=item with{LastValue=r.GetInt64(0),Called=r.GetBoolean(1)};sequences[i]=item;if(!IsSourceSequence(item)){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("UnclassifiedOrAdvancedSequence:"+item.Name);}}
  // Unknown dimensions remain represented in the fingerprint and force rejection. The empty
  // financial dimension is asserted only after every actual mixed event and table row classified.
  var financialHash=unknown||finance?Hash(JsonSerializer.SerializeToUtf8Bytes(new{Unknown=true,Tables=tables,Events=events,Sequences=sequences})):Hash("[]"u8.ToArray());
  await tx.CommitAsync(ct);return new(database,principal,!unknown&&!finance,unknown,finance,financialHash,tables.ToArray(),events.ToArray(),diagnostics.ToArray()){Sequences=sequences.ToArray()};
 }
 public static bool IsSourceSequence(SourceJournalSequenceObservation item)=>item.Start==1&&item.Increment==1&&item.LastValue is >=1 and <=65536&&(item.Name is "public.entity_type_id_entitytypeid_seq" or "public.event_name_id_eventnameid_seq" or "public.event_log_eventversion_seq"||item.Name=="public.futures_iti_input_journal_input_id_seq"&&!item.Called&&item.LastValue==1);
 public static SourceJournalEventObservation ValidateSourceEvent(long version,long revision,string type,byte[] payload,EsDailySessionEntityId session,Guid journalEpoch,Guid nativeEpoch)
 {
  if(version<=0||revision<=0||payload.Length is <1 or >MaximumRowBytes)throw new InvalidDataException("JOURNAL.OBSERVATION.EVENT_BOUNDS");
  string Kind<T>()=>typeof(T).FullName!;Guid id;int frames=0;SourceJournalFrameObservation[] originalFrames=[];
  if(type.Split(',')[0]==Kind<EsDailySessionStateSnapshottedEvent>()){
   var e=EventLogMessagePackCodec.Shared.DeserializeBounded<EsDailySessionStateSnapshottedEvent>(version,payload,MaximumRowBytes,MaximumRowBytes,64,bytes=>InspectMessagePack(bytes,10));
   var d=e.Definition;var a=d.Activation;
   if(e.EntityId!=session||d.Id!=session||a is null||!a.CaptureOnly||a.SourceEpoch!=journalEpoch||a.Portfolio is not null||a.Guard is not null||a.AccountAlias.Length!=0||a.PortfolioId!=0||a.FundId!=0||a.AssignmentId!=Guid.Empty||a.AssignmentRevision!=0||d.Decisions.Length!=0||d.Settlements.Length!=0||d.CapacityDecisionId is not null||e.NewDecisionIds.Length!=0||d.NativeCursor is{} cursor&&(cursor.Epoch!=nativeEpoch||cursor.EntryAllowed))throw new InvalidDataException("JOURNAL.OBSERVATION.NOT_SOURCE_ONLY_STATE");id=e.Id;
  }else if(type.Split(',')[0]==Kind<EsDailyFramesObservedEvent>()){
   var e=EventLogMessagePackCodec.Shared.DeserializeBounded<EsDailyFramesObservedEvent>(version,payload,MaximumRowBytes,MaximumRowBytes,64,bytes=>InspectMessagePack(bytes,15));
   if(e.EntityId!=session||e.SourceEpoch!=journalEpoch||e.NativeCursor?.Epoch!=nativeEpoch||e.NativeCursor.EntryAllowed||e.Frames.Length is <1 or >4096||e.Frames.Any(f=>f.OriginalNativeEpoch!=nativeEpoch||f.OriginalNativeOrdinal is not >0||f.OriginalNativeObservationId is null||f.OriginalNativeObservationId==Guid.Empty))throw new InvalidDataException("JOURNAL.OBSERVATION.FOREIGN_NATIVE_FRAME");id=e.Id;frames=e.Frames.Length;originalFrames=e.Frames.Select(f=>new SourceJournalFrameObservation(f.Ordinal,f.EventNs,f.Price,f.Size,f.OriginalNativeEpoch,f.OriginalNativeOrdinal,f.OriginalNativeObservationId)).ToArray();
  }else throw new InvalidDataException("JOURNAL.OBSERVATION.FORBIDDEN_OR_UNKNOWN_EVENT:"+type);
  if(id==Guid.Empty)throw new InvalidDataException("JOURNAL.OBSERVATION.ORIGINAL_EVENT_ID");return new(version,revision,id,type,Hash(payload),frames){NativeFrames=originalFrames};
 }
 static void InspectMessagePack(ReadOnlyMemory<byte> bytes,int expectedFields){var r=new MessagePackReader(bytes);var nodes=131072;var fields=r.ReadArrayHeader();if(fields!=expectedFields)throw new InvalidDataException("JOURNAL.OBSERVATION.UNKNOWN_EVENT_FIELDS");for(var i=0;i<fields;i++)Skip(ref r,1,ref nodes);if(!r.End)throw new InvalidDataException("JOURNAL.OBSERVATION.TRAILING_MSGPACK");}
 static void Skip(ref MessagePackReader r,int depth,ref int nodes){if(depth>64||--nodes<0)throw new InvalidDataException("JOURNAL.OBSERVATION.MSGPACK_COMPLEXITY");if(r.NextMessagePackType==MessagePackType.Array){var n=r.ReadArrayHeader();if(n>8192)throw new InvalidDataException("JOURNAL.OBSERVATION.COLLECTION_BOUND");for(var i=0;i<n;i++)Skip(ref r,depth+1,ref nodes);}else if(r.NextMessagePackType==MessagePackType.Map){var n=r.ReadMapHeader();if(n>8192)throw new InvalidDataException("JOURNAL.OBSERVATION.COLLECTION_BOUND");for(var i=0;i<n;i++){Skip(ref r,depth+1,ref nodes);Skip(ref r,depth+1,ref nodes);}}else r.Skip();}
 public static bool IsSourceMetadataRow(string table,JsonElement row,EsDailySessionEntityId session,NativeJournalInstrumentSource? instrument=null)
 {
  string S(string key)=>row.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()!:"";
  bool SourceType(string type)=>type.Split(',')[0] is "TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionStateSnapshottedEvent" or "TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyFramesObservedEvent";
  return table switch{
   "public.event_log"=>true, // Every payload separately decoded above, not inferred from this table name.
   "public.event_name_id"=>SourceType(S("eventtypename")),
   "public.event_stream_id"=>S("eventstream")==session.CommandStream,
   "public.command_log"=>S("actorname")==new ActivateEsDailySessionCommand().RouteTo.ToString()&&S("commandname") is "ActivateEsDailySessionCommand" or "ObserveEsDailyFramesCommand"&&S("streamid")==session.CommandStream,
   "public.event_projector_state"=>S("actorname")=="EsDailyStrategySessionCommandActor"&&S("projectorname")=="EsDailySessionEventProjector",
   "public.event_projector_stream_checkpoint"=>S("projectorname")=="EsDailySessionEventProjector",
   "public.event_projector_outbox"=>S("projectorname")=="EsDailySessionEventProjector"&&SourceType(S("eventtypename")),
   "public.event_aggregate_checkpoint"=>true, // FK event ID must identify a source event; checked by SQL FK + all source events above.
   "securities.securities_reference_identity"=>instrument is not null&&IsReferenceIdentity(row,session,instrument),
   "securities.securities_reference_version"=>instrument is not null&&IsReferenceVersion(row,session,instrument),
   "securities.futures_contract" or "securities.futures_contract_by_symbol"=>S("contractid")==session.Contract&&S("symbol")=="ES",
   _=>false
  };
 }
 static string Quote(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}


