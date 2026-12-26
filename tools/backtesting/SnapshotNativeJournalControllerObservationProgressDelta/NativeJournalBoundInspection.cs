using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotNativeJournalControllerObservation;
// Mechanical copy of sealed V3 bounded SQL scan; actual row/event/sequence validators are reused
// directly from that immutable assembly. The caller supplies an ALREADY authenticated readonly
// transaction, so marker/system/principal checks and all rows share the same physical connection.
internal static class NativeJournalBoundInspection
{
 const int MaximumTables=128,MaximumRows=32768,MaximumRowBytes=4194304,MaximumTotalBytes=134217728;
 internal static async Task<SourceJournalDatabaseObservation> InspectAsync(NpgsqlConnection db,NpgsqlTransaction tx,string database,string principal,EsDailySessionEntityId session,Guid journalEpoch,Guid nativeEpoch,NativeJournalInstrumentSource instrument,CancellationToken ct)
 {
  var names=new List<(string Schema,string Name)>();
  await using(var command=new NpgsqlCommand("SELECT schemaname,tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1,2 LIMIT 129",db,tx))await using(var r=await command.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))names.Add((r.GetString(0),r.GetString(1)));}
  if(names.Count>MaximumTables)throw new InvalidDataException("JOURNAL.OBSERVATION.TABLE_BOUND");
  var tables=new List<SourceJournalTableObservation>();var diagnostics=new List<string>();var events=new List<SourceJournalEventObservation>();long total=0,rows=0;var unknown=false;var finance=false;
  foreach(var (schema,name) in names){ct.ThrowIfCancellationRequested();var key=schema+"."+name;if(!NativeJournalDeclaredSchema.ContainsTable(key)){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("UnexpectedTable:"+key);}using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long count=0;
   var sql=$"SELECT octet_length(to_jsonb(t)::text),CASE WHEN octet_length(to_jsonb(t)::text)<={MaximumRowBytes} THEN to_jsonb(t)::text ELSE NULL END FROM {Quote(schema)}.{Quote(name)} t ORDER BY to_jsonb(t)::text LIMIT {MaximumRows+1}";
   await using var command=new NpgsqlCommand(sql,db,tx);await using var r=await command.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct)){if(++rows>MaximumRows||r.GetInt32(0)>MaximumRowBytes||(total+=r.GetInt32(0))>MaximumTotalBytes||r.IsDBNull(1))throw new InvalidDataException("JOURNAL.OBSERVATION.ROW_BYTE_BOUND");var json=r.GetString(1);var bytes=Encoding.UTF8.GetBytes(json);digest.AppendData(BitConverter.GetBytes(bytes.Length));digest.AppendData(bytes);count++;
    using var doc=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=64});if(!NativeJournalPostgresObservation.IsSourceMetadataRow(key,doc.RootElement,session,instrument)){unknown=true;if(diagnostics.Count<64)diagnostics.Add("UnclassifiedRow:"+key);}
   }
   tables.Add(new(key,count,Convert.ToHexStringLower(digest.GetHashAndReset())));
  }
  if(names.Contains(("public","event_log"))){
   const string sql="SELECT l.eventversion,l.streamversion,n.eventtypename,l.eventpayload,s.eventstream FROM public.event_log l JOIN public.event_name_id n USING(eventnameid) JOIN public.event_stream_id s USING(eventstreamid) ORDER BY l.eventversion LIMIT 32769";
   await using var command=new NpgsqlCommand(sql,db,tx);await using var r=await command.ExecuteReaderAsync(ct);
   long decodedRows=0;while(await r.ReadAsync(ct)){decodedRows++;if(decodedRows>MaximumRows)throw new InvalidDataException("JOURNAL.OBSERVATION.EVENT_BOUND");var version=r.GetInt64(0);var revision=r.GetInt64(1);var type=r.GetString(2);var data=(byte[])r[3];if(r.GetString(4)!=session.CommandStream){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("ForeignEventStream");}
    try{events.Add(NativeJournalPostgresObservation.ValidateSourceEvent(version,revision,type,data,session,journalEpoch,nativeEpoch));}catch(InvalidDataException error){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add(error.Message);}
   }
   if(decodedRows!=tables.Single(t=>t.Table=="public.event_log").Rows){unknown=true;finance=true;diagnostics.Add("UnresolvedEventCatalogOrStream");}
  }
  if(events.Select(e=>e.Id).Distinct().Count()!=events.Count||!events.Select(e=>e.StreamVersion).SequenceEqual(Enumerable.Range(1,events.Count).Select(i=>(long)i))){unknown=true;finance=true;diagnostics.Add("DuplicateOriginalIdOrNoncontiguousSourceRevision");}
  var sequences=new List<SourceJournalSequenceObservation>();
  await using(var command=new NpgsqlCommand("SELECT schemaname,sequencename,start_value,increment_by FROM pg_sequences WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1,2 LIMIT 129",db,tx))await using(var r=await command.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))sequences.Add(new(r.GetString(0)+"."+r.GetString(1),r.GetInt64(2),r.GetInt64(3),0,false));}
  if(sequences.Count>128)throw new InvalidDataException("JOURNAL.OBSERVATION.SEQUENCE_BOUND");
  for(var i=0;i<sequences.Count;i++){var item=sequences[i];var parts=item.Name.Split('.');await using var command=new NpgsqlCommand($"SELECT last_value,is_called FROM {Quote(parts[0])}.{Quote(parts[1])}",db,tx);await using var r=await command.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))throw new InvalidDataException("JOURNAL.OBSERVATION.SEQUENCE_MISSING");item=item with{LastValue=r.GetInt64(0),Called=r.GetBoolean(1)};sequences[i]=item;if(!NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(item)){unknown=true;finance=true;if(diagnostics.Count<64)diagnostics.Add("UnclassifiedOrAdvancedSequence:"+item.Name);}}
  // Unknown dimensions remain represented in the fingerprint and force rejection. The empty
  // financial dimension is asserted only after every actual mixed event and table row classified.
  var financialHash=unknown||finance?Hash(JsonSerializer.SerializeToUtf8Bytes(new{Unknown=true,Tables=tables,Events=events,Sequences=sequences})):Hash("[]"u8.ToArray());
  return new(database,principal,!unknown&&!finance,unknown,finance,financialHash,tables.ToArray(),events.ToArray(),diagnostics.ToArray()){Sequences=sequences.ToArray()};
 }
 static string Quote(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}
