using Ifm.SnapshotFinancialPostgres;
using System.Collections.Immutable;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Projector;
namespace Ifm.SnapshotNativeRawTickStore;

public sealed record NativeTickCommitReceipt(Guid EventId,int Kind,string OriginalPayloadSha256,string SourceSha256,
 int OriginalQuoteCells,int CommittedRows,long RetainedBytes,DateTimeOffset ReadbackObservedAtUtc);
public sealed record NativeTickStoreReadback(string Schema,string Database,string Principal,Guid RunId,long Generation,
 int Events,int QuoteCells,long RetainedBytes,string ActualSourceStateSha256,DateTimeOffset ReadbackObservedAtUtc,string FinancialMutationProof);

/// <summary>Real owned-PG source writer. Success follows a completed commit AND a separate repeatable-read
/// comparison of every event column and original quote cell. No Scylla fallback or financial operations.</summary>
public sealed class NativePostgresTickWriter:INormalizedFuturesTickProjectionWriter
{
 readonly IPostgresEventTransaction db;readonly FinancialPostgresSourceProof? sourceProof;readonly NativeTickStoreScope scope;readonly NativeTickStoreLimits limits;readonly TimeProvider physical;
 readonly SemaphoreSlim serial=new(1,1);readonly Dictionary<(byte,Guid),(string Hash,int Rows,long Bytes)> reservations=[];
 readonly List<NativeTickCommitReceipt> receipts=[];int reservedRows;long reservedBytes;bool schemaReady;NativeTickColumn[]? shape;
 public NativePostgresTickWriter(SnapshotBoundPostgres verified,NativeTickStoreScope scope,NativeTickStoreLimits limits,TimeProvider physical)
 {
  limits.Validate();if(verified.VerifiedIdentity is not{} identity||verified.RunId!=scope.RunId||verified.Generation!=scope.Generation||identity.Database!=scope.Database||identity.Principal!=scope.Principal||physical is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
   throw new InvalidDataException("RAW_TICK.ACTUAL_VERIFIED_PRIVATE_POSTGRES_AND_PHYSICAL_OBSERVER_REQUIRED");
  db=verified;this.scope=scope;this.limits=limits;this.physical=physical;
 }
 /// <summary>Explicit established-work source. The sealed owner issues this proof only after actual
 /// verification; its exact transaction port retains original work/control/pool/budget checks.</summary>
 public NativePostgresTickWriter(FinancialPostgresSourceProof verified,NativeTickStoreScope scope,NativeTickStoreLimits limits,TimeProvider physical)
 {
  ArgumentNullException.ThrowIfNull(verified);limits.Validate();verified.Validate();var identity=verified.Identity;
  if(verified.RunId!=scope.RunId||verified.Generation!=scope.Generation||identity.Database!=scope.Database||identity.Principal!=scope.Principal||physical is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
   throw new InvalidDataException("RAW_TICK.ACTUAL_VERIFIED_PRIVATE_POSTGRES_AND_PHYSICAL_OBSERVER_REQUIRED");
  sourceProof=verified;db=verified.Transactions;this.scope=scope;this.limits=limits;this.physical=physical;
 }
 IPostgresEventTransaction VerifiedTransactions()
 {
  if(sourceProof is{} proof){proof.Validate();var identity=proof.Identity;
   if(!ReferenceEquals(db,proof.Transactions)||proof.RunId!=scope.RunId||proof.Generation!=scope.Generation||identity.Database!=scope.Database||identity.Principal!=scope.Principal)
    throw new InvalidDataException("RAW_TICK.ESTABLISHED_SOURCE_PROOF_CHANGED");}
  return db;
 }
 public NativeTickCommitReceipt[] CommittedReceipts{get{lock(receipts)return receipts.ToArray();}}
 public Task WriteTradeAsync(FuturesTickTradeDataInsertedEvent source,CancellationToken token)=>WriteAsync(NativeTickRecordFactory.Trade(scope,limits,source),token);
 public Task WriteQuoteAsync(FuturesTickQuoteDataInsertedEvent source,CancellationToken token)=>WriteAsync(NativeTickRecordFactory.Quote(scope,limits,source),token);
 async Task WriteAsync(NativeTickRecord row,CancellationToken token)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);
  try
  {
   _=VerifiedTransactions();
   var key=(row.Kind,row.Header.EventId);var bytes=NativeTickRecordFactory.RetainedBytes(row);var count=checked(1+row.Quotes.Length);
   if(reservations.TryGetValue(key,out var existing)){if(existing.Hash!=row.SourceSha256)throw new InvalidDataException("RAW_TICK.CONFLICTING_ORIGINAL_EVENT");}
   else{if(reservations.Count>=limits.MaximumRows||reservedRows>limits.MaximumRows-count||bytes>limits.MaximumTotalBytes-reservedBytes)throw new InvalidDataException("RAW_TICK.AGGREGATE_BOUND");reservations.Add(key,(row.SourceSha256,count,bytes));reservedRows+=count;reservedBytes+=bytes;}
   var columns=NativeTickSql.Columns(scope,row);var identity=Key(row);
   if(!schemaReady)
   {
    await VerifiedTransactions().ExecuteOnceAsync(async(tx,ct)=>
    {
     await tx.ExecuteAsync(NativeTickSql.CreateEvents(columns),[],ct);await tx.ExecuteAsync(NativeTickSql.CreateQuotes,[],ct);
     await RequireSchemaAsync(tx,NativeTickSql.Events,columns.Select(c=>(c.Name,c.SqlType)).ToArray(),ct);
     await RequireSchemaAsync(tx,NativeTickSql.Quotes,QuoteSchema,ct);
     var events=Convert.ToInt64(await tx.ScalarAsync("SELECT COUNT(*) FROM public.harness_native_tick_events",[],ct));
     var quotes=Convert.ToInt64(await tx.ScalarAsync("SELECT COUNT(*) FROM public.harness_native_quote_cells",[],ct));
     if(events!=0||quotes!=0)throw new InvalidDataException("RAW_TICK.FRESH_EMPTY_SOURCE_TABLES_REQUIRED");return true;
    },token).ConfigureAwait(false);shape=columns.Select(c=>c with{Value=null}).ToArray();schemaReady=true;
   }
   await VerifiedTransactions().ExecuteOnceAsync(async(tx,ct)=>
   {
    var added=await tx.ExecuteAsync(NativeTickSql.Insert(columns),columns.Select(c=>c.Value).ToArray(),ct);
    if(added is <0 or >1)throw new InvalidDataException("RAW_TICK.INSERT_COUNT");
    if(added==1&&row.Quotes.Length>0)
    {var changed=await tx.ExecuteAsync(NativeTickSql.InsertQuotes,QuoteParameters(row),ct);if(changed!=row.Quotes.Length)throw new InvalidDataException("RAW_TICK.COMPLETE_QUOTE_WRITE_REQUIRED");}
    return true;
   },token).ConfigureAwait(false);
   // SQL I/O returns an explicit observed semantic verdict. A bad committed row is rejected below,
   // after the physical read has joined; genuine SQL/transport errors still fault the owning supervisor.
   var mismatch=await VerifiedTransactions().ExecuteReadOnlySnapshotAsync(async(tx,ct)=>
   {
    var rows=await tx.QueryAsync(NativeTickSql.Select(columns),identity,r=>NativeTickSql.ReadColumns(r,columns.Length),ct);
    if(rows.Count!=1||columns.Where((c,i)=>!NativeTickSql.Equal(c.Value,rows[0][i])).Any())return "RAW_TICK.COMMITTED_COLUMN_READBACK_MISMATCH";
    var quotes=await tx.QueryAsync(NativeTickSql.SelectQuotes,identity,ReadQuote,ct);
    return !quotes.SequenceEqual(row.Quotes)?"RAW_TICK.COMMITTED_ORIGINAL_QUOTE_READBACK_MISMATCH":null;
   },token).ConfigureAwait(false);
   if(mismatch is not null)throw new InvalidDataException(mismatch);
   var receipt=new NativeTickCommitReceipt(row.Header.EventId,row.Kind,row.OriginalPayloadSha256,row.SourceSha256,row.Quotes.Length,count,bytes,physical.GetUtcNow());
   lock(receipts){if(!receipts.Any(r=>r.EventId==receipt.EventId&&r.Kind==receipt.Kind))receipts.Add(receipt);}
  }
  finally{serial.Release();}
 }
 /// <summary>Bounded independent committed-row reconstruction. No expected strategy/financial outputs
 /// are accepted. Unknown rows/schema, lost original bytes or incomplete receipts fail explicitly.</summary>
 public async Task<NativeTickStoreReadback> VerifyCommittedAsync(CancellationToken token)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);
  try
  {
   _=VerifiedTransactions();
   if(!schemaReady||shape is null)throw new InvalidOperationException("RAW_TICK.SOURCE_STORAGE_NOT_OBSERVED");
   return await VerifiedTransactions().ExecuteReadOnlySnapshotAsync(async(tx,ct)=>
   {
    await RequireSchemaAsync(tx,NativeTickSql.Events,shape.Select(c=>(c.Name,c.SqlType)).ToArray(),ct);await RequireSchemaAsync(tx,NativeTickSql.Quotes,QuoteSchema,ct);
    var eventCount=Convert.ToInt64(await tx.ScalarAsync("SELECT COUNT(*) FROM public.harness_native_tick_events",[],ct));
    var quoteCount=Convert.ToInt64(await tx.ScalarAsync("SELECT COUNT(*) FROM public.harness_native_quote_cells",[],ct));
    var total=Convert.ToInt64(await tx.ScalarAsync("SELECT COALESCE(SUM(retained_bytes),0) FROM public.harness_native_tick_events",[],ct));
    if(eventCount<1||eventCount>limits.MaximumRows||quoteCount>limits.MaximumRows-eventCount||total<1||total>limits.MaximumTotalBytes)throw new InvalidDataException("RAW_TICK.ACTUAL_READBACK_BOUND");
    var rows=await tx.QueryAsync("SELECT "+string.Join(',',shape.Select(c=>c.Name))+" FROM public.harness_native_tick_events ORDER BY event_kind,event_id LIMIT $1",[limits.MaximumRows+1],r=>NativeTickSql.ReadColumns(r,shape.Length),ct);
    NativeTickCommitReceipt[] actualReceipts;lock(receipts)actualReceipts=receipts.ToArray();
    if(rows.Count!=eventCount||actualReceipts.Length!=eventCount)throw new InvalidDataException("RAW_TICK.UNKNOWN_OR_INCOMPLETE_COMMIT");
    var hashes=new List<string>();long checkedBytes=0;var checkedQuotes=0;
    foreach(var values in rows)
    {
     ct.ThrowIfCancellationRequested();var record=NativeTickRecordFactory.ReconstructColumns(scope,limits,values);var expected=NativeTickSql.Columns(scope,record);
     if(expected.Where((c,i)=>!NativeTickSql.Equal(c.Value,values[i])).Any())throw new InvalidDataException("RAW_TICK.FULL_ORIGINAL_COLUMN_RECONSTRUCTION_FAILED");
     var receipt=actualReceipts.SingleOrDefault(r=>r.EventId==record.Header.EventId&&r.Kind==record.Kind);
     if(receipt is null||receipt.SourceSha256!=record.SourceSha256||receipt.OriginalPayloadSha256!=record.OriginalPayloadSha256)throw new InvalidDataException("RAW_TICK.COMMITTED_RECEIPT_IDENTITY_MISMATCH");
     var cells=await tx.QueryAsync(NativeTickSql.SelectQuotes,Key(record),ReadQuote,ct);
     if(!cells.SequenceEqual(record.Quotes))throw new InvalidDataException("RAW_TICK.FULL_ORIGINAL_QUOTE_RECONSTRUCTION_FAILED");
     checkedQuotes+=cells.Count;checkedBytes=checked(checkedBytes+NativeTickRecordFactory.RetainedBytes(record));
     hashes.Add(string.Join('|',record.Kind.ToString(CultureInfo.InvariantCulture),record.Header.EventId.ToString("D"),record.SourceSha256,record.OriginalPayloadSha256,cells.Count.ToString(CultureInfo.InvariantCulture)));
    }
    if(checkedQuotes!=quoteCount||checkedBytes!=total)throw new InvalidDataException("RAW_TICK.EXTRA_OR_INCOMPLETE_SOURCE_ROWS");
    var hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',hashes))));
    return new NativeTickStoreReadback("IFM.SP16.NormalizedTick.PostgresReadback.v1",scope.Database,scope.Principal,scope.RunId,scope.Generation,rows.Count,checkedQuotes,total,hash,physical.GetUtcNow(),"NotAssessed.BySourceWriter");
   },token).ConfigureAwait(false);
  }
  finally{serial.Release();}
 }
 object?[] Key(NativeTickRecord row)=>[scope.RunId,scope.Generation,(int)row.Kind,row.Header.EventId];
 object?[] QuoteParameters(NativeTickRecord row)
 {
  var q=row.Quotes;
  return [..Key(row),Enumerable.Range(0,q.Length).ToArray(),q.Select(x=>(long)x.SourceSequence).ToArray(),q.Select(x=>x.EventTimestampNanoseconds).ToArray(),q.Select(x=>x.ReceiveTimestampNanoseconds).ToArray(),q.Select(x=>(int)x.HeaderFlags).ToArray(),
   q.Select(x=>x.BidPriceRaw).ToArray(),q.Select(x=>x.BidPrice).ToArray(),q.Select(x=>(long)x.BidSize).ToArray(),q.Select(x=>(long)x.BidCount).ToArray(),q.Select(x=>x.AskPriceRaw).ToArray(),q.Select(x=>x.AskPrice).ToArray(),q.Select(x=>(long)x.AskSize).ToArray(),q.Select(x=>(long)x.AskCount).ToArray()];
 }
 static FuturesTickQuoteData ReadQuote(DbDataReader r)=>new(checked((uint)r.GetInt64(0)),r.GetInt64(1),r.GetInt64(2),checked((byte)r.GetInt32(3)),r.GetInt64(4),r.IsDBNull(5)?null:r.GetDecimal(5),checked((uint)r.GetInt64(6)),checked((uint)r.GetInt64(7)),r.GetInt64(8),r.IsDBNull(9)?null:r.GetDecimal(9),checked((uint)r.GetInt64(10)),checked((uint)r.GetInt64(11)));
 static readonly (string,string)[] QuoteSchema=[("run_id","uuid"),("generation","bigint"),("event_kind","integer"),("event_id","uuid"),("cell_index","integer"),("provider_sequence","bigint"),("event_ns","bigint"),("receive_ns","bigint"),("header_flags","integer"),("bid_price_raw","bigint"),("bid_price","numeric"),("bid_size","bigint"),("bid_count","bigint"),("ask_price_raw","bigint"),("ask_price","numeric"),("ask_size","bigint"),("ask_count","bigint")];
 static async Task RequireSchemaAsync(EnlistedEventTransaction tx,string table,(string,string)[] expected,CancellationToken token)
 {
  var actual=await tx.QueryAsync("SELECT attname,format_type(atttypid,atttypmod) FROM pg_attribute WHERE attrelid=$1::regclass AND attnum>0 AND NOT attisdropped ORDER BY attnum",[table],r=>(r.GetString(0),r.GetString(1)),token);
  if(!actual.SequenceEqual(expected))throw new InvalidDataException("RAW_TICK.EXACT_SOURCE_SCHEMA_REQUIRED");
 }
}

