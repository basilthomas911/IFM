using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace Ifm.SnapshotPreparationController;

public sealed record PreparationTableObservation(string Table,long Rows,string Sha256);
public sealed record PreparationEventObservation(long Version,long Revision,string Type,string Stream,string EncodedSha256);
public sealed record PreparationSequenceObservation(string Name,long Start,long Increment,long Last,bool Called);
public sealed record PreparationDatabaseIdentity(string Database,string Principal,string SystemIdentifier,bool ReadOnly,
 bool Administrator,bool Recovery,string DatabaseMarker,string DatabaseOwner,string RuntimeMarker,int RuntimeLimit,
 bool RuntimeSuperuser,bool RuntimeCreateDatabase,bool RuntimeCreateRole,bool RuntimeReplication,int BackendPid);
public sealed record PreparationAdministrativeObservation(Guid RunId,long ControlGeneration,string SourceRecipeSha256,
 bool Complete,bool HasFinancialEffects,string FinancialStateSha256,PreparationDatabaseIdentity Identity,
 long TotalRows,long ObservedBytes,PreparationTableObservation[] Tables,PreparationEventObservation[] Events,
 PreparationSequenceObservation[] Sequences,string[] Diagnostics)
 {public string ObservationPurpose{get;init;}="InitialOrRunning";public WorkerProcessIdentity? OriginalChildObservedAbsent{get;init;}public long? RuntimeSessionsObserved{get;init;}}

/// <summary>Controller-only owned administrator observation; never registered with runtime actors.
/// All identity checks and original rows share one read-only transaction and original physical owner.</summary>
public sealed class PreparationAdministrativeObserver
{
 const int MaxTables=256,MaxRows=32768,MaxRowBytes=4194304,MaxTotalBytes=134217728;
 readonly string connection,administrator,system;readonly CaseResourcePlan plan;readonly CaseResourceBackendReceipt receipt;
 readonly AttemptSupervisor owner;readonly CaseAccessSession access;readonly Action fence;int calls;
 public PreparationAdministrativeObserver(string actualOwnedAdministratorDsn,string administrator,string systemIdentifier,
  CaseResourcePlan plan,CaseResourceBackendReceipt receipt,AttemptSupervisor originalOwner,CaseAccessSession controllerAccess,Action requireCurrent)
 {
  var b=new NpgsqlConnectionStringBuilder(actualOwnedAdministratorDsn);var target=plan.Validate();
  if(b.Host!="127.0.0.1"||b.Port!=15432||b.Database!=target.PostgresDatabase||b.Username!=administrator||b.Pooling||
   string.IsNullOrEmpty(b.Password)||string.IsNullOrWhiteSpace(systemIdentifier)||receipt.PostgresDatabase!=target.PostgresDatabase||receipt.RuntimePrincipal!=target.RuntimePrincipal||
   receipt.Claim.RunId!=plan.Attempt.RunId||receipt.Claim.Generation!=plan.Attempt.Generation||receipt.Claim.TargetRegistrySha256!=plan.TargetRegistrySha256||
   originalOwner.Snapshot().Identity.RunId!=plan.Attempt.RunId||originalOwner.Snapshot().Identity.Generation!=plan.Attempt.Generation||
   originalOwner.Profile.DatabaseConnections is <1 or >64)throw new InvalidDataException("PREPARATION.OBSERVER.OWNED_ADMIN_AND_ORIGINAL_OWNER_REQUIRED");
  connection=b.ConnectionString;this.administrator=administrator;system=systemIdentifier;this.plan=plan;this.receipt=receipt;
  owner=originalOwner;access=controllerAccess;fence=requireCurrent;
 }
 public Task<PreparationAdministrativeObservation> InspectAsync(Guid runId,long controlGeneration,string sourceRecipeSha256,CancellationToken token)
 {
  if(runId!=plan.Attempt.RunId||controlGeneration!=plan.Attempt.Generation||sourceRecipeSha256.Length!=64||
   !sourceRecipeSha256.All(char.IsAsciiHexDigitLower)||Interlocked.Increment(ref calls)>3)
   throw new InvalidDataException("PREPARATION.OBSERVER.EXACT_SCOPE_OR_READ_BOUND");
  return owner.RunIoAsync(ct=>ReadAsync(runId,controlGeneration,sourceRecipeSha256,ct),token);
 }
 public Task<PreparationAdministrativeObservation> InspectAfterJoinedAsync(WorkerProcessIdentity actualJoinedChild,Guid runId,long controlGeneration,string sourceRecipeSha256,CancellationToken token)
 {
  if(runId!=plan.Attempt.RunId||controlGeneration!=plan.Attempt.Generation||sourceRecipeSha256.Length!=64||!sourceRecipeSha256.All(char.IsAsciiHexDigitLower)||Interlocked.Increment(ref calls)>3||!owner.Snapshot().AdmissionClosed)
   throw new InvalidDataException("PREPARATION.OBSERVER.CLOSED_ORIGINAL_JOIN_SCOPE_REQUIRED");
  RequireOriginalChildAbsent(actualJoinedChild);fence();
  return owner.RunCleanupAsync(ct=>ReadAsync(runId,controlGeneration,sourceRecipeSha256,ct,actualJoinedChild),token);
 }
 public static void RequireOriginalChildAbsent(WorkerProcessIdentity child)
 {
  if(child.ProcessId<=0||child.ProcessStartedUtcTicks<=0||!Path.IsPathFullyQualified(child.ExecutablePath)||child.ExecutableSha256.Length!=64||!child.ExecutableSha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("PREPARATION.OBSERVER.ACTUAL_CHILD_IDENTITY_REQUIRED");
  try{using var p=Process.GetProcessById(child.ProcessId);if(p.StartTime.ToUniversalTime().Ticks!=child.ProcessStartedUtcTicks)return;if(!p.HasExited)throw new InvalidDataException("PREPARATION.OBSERVER.ORIGINAL_CHILD_STILL_LIVE");}
  catch(ArgumentException){return;}
 }
 async Task<PreparationAdministrativeObservation> ReadAsync(Guid run,long generation,string recipe,CancellationToken ct,WorkerProcessIdentity? joinedChild=null)
 {
  fence();var destination=$"postgres://127.0.0.1:15432/{plan.Validate().PostgresDatabase}/{administrator}";
  using var connect=access.Begin("postgres-admin",destination,"connect");connect.Fence();
  await using var db=new NpgsqlConnection(connection);await db.OpenAsync(ct);connect.Complete();
  await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
  using var read=access.Begin("postgres-admin",destination,"read");read.Fence();
  await using(var c=new NpgsqlCommand("SET TRANSACTION READ ONLY;SET LOCAL statement_timeout='15000ms'",db,tx))await c.ExecuteNonQueryAsync(ct);
  PreparationDatabaseIdentity identity;
  const string identitySql="SELECT current_database(),current_user,c.system_identifier::text,current_setting('transaction_read_only')='on',a.rolsuper,pg_is_in_recovery(),shobj_description(d.oid,'pg_database'),o.rolname,shobj_description(r.oid,'pg_authid'),r.rolconnlimit,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,pg_backend_pid() FROM pg_control_system() c CROSS JOIN pg_roles a CROSS JOIN pg_database d JOIN pg_roles o ON o.oid=d.datdba CROSS JOIN pg_roles r WHERE a.rolname=current_user AND d.datname=current_database() AND r.rolname=@runtime";
  await using(var c=new NpgsqlCommand(identitySql,db,tx)){c.Parameters.AddWithValue("runtime",receipt.RuntimePrincipal);await using var r=await c.ExecuteReaderAsync(ct);
   if(!await r.ReadAsync(ct))throw new InvalidDataException("PREPARATION.OBSERVER.IDENTITY_MISSING");
   identity=new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),r.IsDBNull(6)?"":r.GetString(6),r.GetString(7),r.IsDBNull(8)?"":r.GetString(8),r.GetInt32(9),r.GetBoolean(10),r.GetBoolean(11),r.GetBoolean(12),r.GetBoolean(13),r.GetInt32(14));
   if(await r.ReadAsync(ct))throw new InvalidDataException("PREPARATION.OBSERVER.MULTIPLE_IDENTITIES");}
  ValidateIdentity(identity,plan,receipt,administrator,system,owner.Profile.DatabaseConnections);
  long? runtimeSessions=null;
  if(joinedChild is not null){RequireOriginalChildAbsent(joinedChild);await using var c=new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename=@runtime",db,tx);c.Parameters.AddWithValue("runtime",receipt.RuntimePrincipal);runtimeSessions=(long)(await c.ExecuteScalarAsync(ct))!;if(runtimeSessions!=0)throw new InvalidDataException("PREPARATION.OBSERVER.RUNTIME_WRITERS_NOT_JOINED");}
  var names=new List<(string Schema,string Name)>();
  await using(var c=new NpgsqlCommand("SELECT schemaname,tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%' ORDER BY 1,2 LIMIT 257",db,tx))
  await using(var r=await c.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))names.Add((r.GetString(0),r.GetString(1)));}
  if(names.Count>MaxTables)throw new InvalidDataException("PREPARATION.OBSERVER.TABLE_BOUND");
  var tables=new List<PreparationTableObservation>();var events=new List<PreparationEventObservation>();var sequences=new List<PreparationSequenceObservation>();var diagnostics=new List<string>();
  long rows=0,bytes=0;bool unknown=false;var streamHeads=new Dictionary<string,long>(StringComparer.Ordinal);
  void Reject(string why){unknown=true;if(diagnostics.Count<64)diagnostics.Add(why);}
  foreach(var (schema,name) in names){var key=schema+"."+name;if(!PreparationMetadataPolicy.IsDeclaredTable(key))Reject("UnexpectedTable:"+key);
   using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long count=0;
   var sql=$"SELECT octet_length(to_jsonb(t)::text),CASE WHEN octet_length(to_jsonb(t)::text)<={MaxRowBytes} THEN to_jsonb(t)::text END FROM {Quote(schema)}.{Quote(name)} t ORDER BY to_jsonb(t)::text LIMIT {MaxRows+1}";
   await using var c=new NpgsqlCommand(sql,db,tx);await using var r=await c.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct)){if(++rows>MaxRows||r.GetInt32(0)>MaxRowBytes||(bytes+=r.GetInt32(0))>MaxTotalBytes||r.IsDBNull(1))throw new InvalidDataException("PREPARATION.OBSERVER.ROW_BYTE_BOUND");
    var raw=Encoding.UTF8.GetBytes(r.GetString(1));digest.AppendData(BitConverter.GetBytes(raw.Length));digest.AppendData(raw);count++;
    using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=64});if(!PreparationMetadataPolicy.IsMetadataRow(key,doc.RootElement,run,generation))Reject("UnclassifiedRow:"+key);
    if(key=="public.event_stream_id"){
     var stream=doc.RootElement.GetProperty("eventstream").GetString();var head=doc.RootElement.GetProperty("currentversion").GetInt64();
     if(stream is null||head<0||!streamHeads.TryAdd(stream,head))Reject("InvalidOrDuplicateEventStream");
    }}
   tables.Add(new(key,count,Convert.ToHexStringLower(digest.GetHashAndReset())));
  }
  if(names.Contains(("public","event_log"))){
   const string sql="SELECT l.eventversion,l.streamversion,n.eventtypename,l.eventpayload,s.eventstream FROM public.event_log l JOIN public.event_name_id n USING(eventnameid) JOIN public.event_stream_id s USING(eventstreamid) ORDER BY l.eventversion LIMIT 32769";
   await using var c=new NpgsqlCommand(sql,db,tx);await using var r=await c.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct)){if(events.Count>=MaxRows)throw new InvalidDataException("PREPARATION.OBSERVER.EVENT_BOUND");var version=r.GetInt64(0);var revision=r.GetInt64(1);var type=r.GetString(2);var data=(byte[])r[3];var stream=r.GetString(4);
    if(data.Length>MaxRowBytes||(bytes+=data.Length)>MaxTotalBytes)throw new InvalidDataException("PREPARATION.OBSERVER.EVENT_BYTE_BOUND");
    if(!PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,data,stream))Reject("UnclassifiedEvent:"+type);
    events.Add(new(version,revision,type,stream,Hash(data)));}
   if(events.Count!=tables.Single(x=>x.Table=="public.event_log").Rows)Reject("UnresolvedEventNameOrStream");
   foreach(var group in events.GroupBy(e=>e.Stream))if(!group.OrderBy(e=>e.Revision).Select(e=>e.Revision).SequenceEqual(Enumerable.Range(1,group.Count()).Select(i=>(long)i)))Reject("NoncontiguousEventStream");
   foreach(var (stream,head) in streamHeads)if(events.LongCount(e=>e.Stream==stream)!=head)Reject("ActualEventStreamHeadMismatch");
   if(events.Any(e=>!streamHeads.ContainsKey(e.Stream))||events.Select(e=>e.Version).Distinct().Count()!=events.Count)Reject("MissingStreamOrDuplicateGlobalVersion");
  }
  await using(var c=new NpgsqlCommand("SELECT schemaname,sequencename,start_value,increment_by FROM pg_sequences WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1,2 LIMIT 257",db,tx))
  await using(var r=await c.ExecuteReaderAsync(ct)){while(await r.ReadAsync(ct))sequences.Add(new(r.GetString(0)+"."+r.GetString(1),r.GetInt64(2),r.GetInt64(3),0,false));}
  if(sequences.Count>MaxTables)throw new InvalidDataException("PREPARATION.OBSERVER.SEQUENCE_BOUND");
  for(var i=0;i<sequences.Count;i++){var s=sequences[i];var parts=s.Name.Split('.');await using var c=new NpgsqlCommand($"SELECT last_value,is_called FROM {Quote(parts[0])}.{Quote(parts[1])}",db,tx);await using var r=await c.ExecuteReaderAsync(ct);
   if(!await r.ReadAsync(ct))throw new InvalidDataException("PREPARATION.OBSERVER.SEQUENCE_MISSING");s=s with{Last=r.GetInt64(0),Called=r.GetBoolean(1)};sequences[i]=s;
   if(!PreparationMetadataPolicy.IsAllowedSequence(s.Name,s.Start,s.Increment,s.Last,s.Called))Reject("UnclassifiedSequence:"+s.Name);}
  var financialHash=unknown?Hash(JsonSerializer.SerializeToUtf8Bytes(new{tables,events,sequences})):Hash("[]"u8.ToArray());
  var result=new PreparationAdministrativeObservation(run,generation,recipe,!unknown,unknown,financialHash,identity,rows,bytes,tables.ToArray(),events.ToArray(),sequences.ToArray(),diagnostics.ToArray()){ObservationPurpose=joinedChild is null?"InitialOrRunning":"AfterActualChildJoin_OriginalCleanupBudget",OriginalChildObservedAbsent=joinedChild,RuntimeSessionsObserved=runtimeSessions};
  read.Fence();await tx.CommitAsync(ct);read.Complete();fence();return result;
 }
 public static void ValidateIdentity(PreparationDatabaseIdentity actual,CaseResourcePlan plan,CaseResourceBackendReceipt receipt,string administrator,string system,int declaredRuntimeLimit=4)
 {
  var c=receipt.Claim;var marker=JsonSerializer.Serialize(new{Instance=c.InfrastructureInstance,RunId=c.RunId,Generation=c.Generation,TargetSha256=c.TargetRegistrySha256});
  RequireIdentity(actual,plan.Validate().PostgresDatabase,administrator,system,marker,receipt.RuntimePrincipal,declaredRuntimeLimit);
 }
 public static void RequireIdentity(PreparationDatabaseIdentity actual,string database,string administrator,string system,string marker,string runtimePrincipal,int declaredRuntimeLimit=4)
 {
  if(declaredRuntimeLimit is <1 or >64||actual.Database!=database||actual.Principal!=administrator||actual.SystemIdentifier!=system||!actual.ReadOnly||!actual.Administrator||actual.Recovery||actual.DatabaseMarker!=marker||actual.DatabaseOwner!=runtimePrincipal||actual.RuntimeMarker!=marker||actual.RuntimeLimit!=declaredRuntimeLimit||actual.RuntimeSuperuser||actual.RuntimeCreateDatabase||actual.RuntimeCreateRole||actual.RuntimeReplication||actual.BackendPid<=0)
   throw new InvalidDataException("PREPARATION.OBSERVER.OWNED_READONLY_IDENTITY_REQUIRED");
 }
 static string Quote(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
 static string Hash(byte[] data)=>Convert.ToHexStringLower(SHA256.HashData(data));
 public override string ToString()=>"Owned preparation readonly administrator observer; credentials redacted";
}
