using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
namespace Ifm.SnapshotNativeRawTickStore;

public sealed record NativeTickStoreSqlQualification(string Scope,bool AcceptedSqlComponentOnly,
 NativeTickStoreReadback Positive,NativeTickStoreReadback Restored,bool DuplicateWasIdempotent,
 bool ChangedTradeColumnRejected,bool ConflictingOriginalEventRejected,string NativeSourceProof,string FinancialMutationProof);

/// <summary>Root-invoked qualification over an already authenticated fresh private database. This
/// method is never called by a strategy/driver. Source DTOs are controlled input, not native evidence.</summary>
public static class NativeTickStoreSqlQualifier
{
 public static async Task<NativeTickStoreSqlQualification> RunAsync(SnapshotBoundPostgres db,NativeTickStoreScope scope,
  NativeTickStoreLimits limits,TimeProvider physical,FuturesTickTradeDataInsertedEvent trade,FuturesTickQuoteDataInsertedEvent quote,CancellationToken token)
 {
  var writer=new NativePostgresTickWriter(db,scope,limits,physical);
  await writer.WriteTradeAsync(trade,token);await writer.WriteQuoteAsync(quote,token);
  var first=await writer.VerifyCommittedAsync(token);
  await writer.WriteTradeAsync(trade,token);await writer.WriteQuoteAsync(quote,token);
  var duplicate=await writer.VerifyCommittedAsync(token);
  if(first.Events!=2||first.QuoteCells!=quote.QuoteCount||first.ActualSourceStateSha256!=duplicate.ActualSourceStateSha256||writer.CommittedReceipts.Length!=2)
   throw new InvalidDataException("RAW_TICK.QUALIFICATION_DUPLICATE_OR_ORIGINAL_COUNTS");
  await db.ExecuteOnceAsync(async(tx,ct)=>await tx.ExecuteAsync("UPDATE public.harness_native_tick_events SET price=price+1 WHERE run_id=$1 AND generation=$2 AND event_kind=1 AND event_id=$3",[scope.RunId,scope.Generation,trade.Id],ct),token);
  var altered=false;
  try{await writer.WriteTradeAsync(trade,token);}catch(InvalidDataException error)when(error.Message=="RAW_TICK.COMMITTED_COLUMN_READBACK_MISMATCH"){altered=true;}
  // Restore only the deliberately corrupted controlled source column, never any financial table.
  await db.ExecuteOnceAsync(async(tx,ct)=>await tx.ExecuteAsync("UPDATE public.harness_native_tick_events SET price=$1 WHERE run_id=$2 AND generation=$3 AND event_kind=1 AND event_id=$4",[trade.TradeData.Price,scope.RunId,scope.Generation,trade.Id],ct),token);
  var conflict=false;
  try{await writer.WriteTradeAsync(trade with{TradeData=trade.TradeData with{PriceRaw=trade.TradeData.PriceRaw+1}},token);}
  catch(InvalidDataException error)when(error.Message=="RAW_TICK.CONFLICTING_ORIGINAL_EVENT"){conflict=true;}
  var restored=await writer.VerifyCommittedAsync(token);
  if(!altered||!conflict||restored.ActualSourceStateSha256!=first.ActualSourceStateSha256)throw new InvalidDataException("RAW_TICK.QUALIFICATION_NEGATIVE_OR_RESTORATION_FAILED");
  return new("Controlled normalized source DTOs; genuine owned PostgreSQL writer/readback only",true,first,restored,true,altered,conflict,"NotAssessed.NoNativeInvocation","NotAssessed.RequiresIndependentBeforeAfterFinancialObservation");
 }
}
