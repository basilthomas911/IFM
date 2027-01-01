using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;
namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

internal sealed record StoneXProjectionProofResult(int FinancialSourceEvents,int AcceptedPostings,int PartialRealizations,
 bool PartialProjectionPrefixVerified,bool ExactBusinessRowsRestored,bool SourcePayloadsUnchanged,bool DuplicateReplayUnchanged,string SourceState,string TargetState);

internal static class StoneXFinancialProjectionProof
{
 internal static async Task<StoneXProjectionProofResult> RebuildAndVerifyAsync(StoneXFinancialTestContext c)
 {
  StoneXFinancialTestSupport.DemandOwnedDatabase();
  var connection=Environment.GetEnvironmentVariable("IFM_STONEX_PROJECTION_CONNECTION");
  if(string.IsNullOrWhiteSpace(connection))throw new InvalidOperationException("Explicit empty projection target required.");
  var expectedTarget=Environment.GetEnvironmentVariable("IFM_STONEX_PROJECTION_DATABASE");
  if(string.IsNullOrWhiteSpace(expectedTarget))throw new InvalidOperationException("Root-owned projection database identity is required.");
  var targetConnection=new NpgsqlConnectionStringBuilder(connection);var sourceConnection=new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_STONEX_POSTGRES_TEST_CONNECTION")!);
  if(targetConnection.Database!=expectedTarget||targetConnection.Host!=sourceConnection.Host||targetConnection.Port!=sourceConnection.Port||targetConnection.Database==sourceConnection.Database||
   !Regex.IsMatch(targetConnection.Database??"","^ifm_eventlog_bench_[a-f0-9]{12}_synthetic_host$"))throw new InvalidOperationException("Projection rebuild requires a distinct root-owned loopback test database.");
  var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,connection,"System.Data.Postgres");
  await new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();var target=new PostgresEventTransaction(settings,timeProvider:c.Clock);
  await new PortfolioFinancialSchema(target).InitializeAsync();
  await target.ExecuteAsync((db,ct)=>db.ExecuteAsync(TomasAI.IFM.Application.Storage.PortfolioDb.Schema.PortfolioSchemaDb.CreateStatement,[],ct));
  var targetCount=Convert.ToInt64(await target.ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT count(*) FROM event_log;",[],ct)),CultureInfo.InvariantCulture);
  Assert.Equal(0,targetCount);
  var cut=Convert.ToInt64(await c.Transactions.ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT coalesce(max(eventversion),0) FROM event_log;",[],ct)),CultureInfo.InvariantCulture);
  var sourceEvents=new List<IEvent>();
  await foreach(var e in new FinancialEventLogReader(c.Transactions).ReadAsync(cut,new HashSet<int>{c.Book.PortfolioId},true))sourceEvents.Add(e);
  Assert.NotEmpty(sourceEvents);var hashes=await SourceHashesAsync(c.Transactions,cut);var before=await BusinessRowsAsync(c.Transactions,c.Book);
  var initialBook=new PortfolioFinancialStore(target);
  await initialBook.CreateBookAsync(c.Book,c.InitialAccounts,c.InitialRules,new(2020,1,1),new(2099,12,31));
  // Only immutable source tables are transferred. No financial projection/balance table is seeded.
  await target.ExecuteAsync((db,ct)=>db.ExecuteAsync("DELETE FROM event_name_id WHERE NOT EXISTS(SELECT 1 FROM event_log);",[],ct));
  foreach(var table in new[]{"event_stream_id","event_name_id","event_log"})
  {
   var json=await c.Transactions.ExecuteAsync((db,ct)=>db.ScalarAsync($"SELECT coalesce(jsonb_agg(to_jsonb(t)),'[]'::jsonb)::text FROM {table} t"+(table=="event_log"?" WHERE eventversion<=$1":"")+";",table=="event_log"?[cut]:[],ct));
   await target.ExecuteAsync((db,ct)=>db.ExecuteAsync($"INSERT INTO {table} SELECT * FROM jsonb_populate_recordset(NULL::{table},$1::jsonb);",[json],ct));
  }
  var configuration=new LedgerConfigurationProjection(target);var ledger=new LedgerFinancialProjection(target);var grants=new EsDailyStandingGrantStore(target);var intents=new BrokerAccountingIntentStore(target);
  var partialPrefixes=0;
  async Task Replay(bool initial)
  {
   foreach(var e in sourceEvents)
   {
    switch(e)
    {
     case LedgerConfigurationCompletedEvent v:await configuration.ReplayAsync(v);break;
     case LedgerPostingCompletedEvent v:await ledger.ReplayAsync(v);break;
     case LedgerPostingBatchCompletedEvent v:await ledger.ReplayAsync(v);break;
     case EsDailyStandingGrantIssuedEvent v:await grants.ReplayAsync(v);break;
     case EsDailyStandingGrantRetiredEvent v:await grants.ReplayAsync(v);break;
     case BrokerAccountingIntentCapturedEvent v:await intents.ReplayAsync(v);break;
     default:throw new InvalidDataException("Unexpected financial source event in StoneX-only qualification: "+e.GetType().Name);
    }
    if(initial)
    {
     var facts=e switch{LedgerPostingCompletedEvent v=>v.ProjectionFacts?.Items??[],LedgerPostingBatchCompletedEvent v=>v.ProjectionFacts?.Items??[],_=>Array.Empty<AcceptedLedgerPosting>()};
     foreach(var fact in facts.Where(f=>f.Request.PositionRealization is{} r&&r.ClosedContracts<r.PriorContracts))
     {
      var matched=fact.Request.PositionRealization!;
      Assert.Equal(-12600m,fact.RemainingUnrealized);Assert.NotNull(fact.ValuationSourceSequence);
      var actual=await target.ExecuteAsync((db,ct)=>db.QueryAsync("SELECT amount,source_sequence FROM portfolio_financial.ledger_valuation WHERE book_id=$1 AND fund_id=$2 AND position_key=$3;",[c.Book.BookId,c.Book.Funds[0].FundId,$"{matched.OpeningOrderId}:{fact.Request.Source.TradeId}"],r=>(Amount:r.GetDecimal(0),Sequence:r.GetInt64(1)),ct));
      Assert.Equal(-12600m,Assert.Single(actual).Amount);Assert.Equal(fact.ValuationSourceSequence,actual[0].Sequence);partialPrefixes++;
     }
    }
   }
  }
  await Replay(true);Assert.True(partialPrefixes>0);Assert.Equal(before,await BusinessRowsAsync(target,c.Book));
  var targetBook=await new PortfolioFinancialStore(target).ReadBookAsync(c.Book.PortfolioId);Assert.NotNull(targetBook);
  var restoredGrant=await grants.FindActiveAsync(c.Book.PortfolioId,c.Grant.GrantId,default);Assert.NotNull(restoredGrant);Assert.Equal(c.Grant.GrantId,restoredGrant.GrantId);Assert.Equal(c.Grant.OwnerGeneration,restoredGrant.OwnerGeneration);
  await Replay(false);Assert.Equal(before,await BusinessRowsAsync(target,c.Book));Assert.Equal(hashes,await SourceHashesAsync(c.Transactions,cut));
  var sourceState=await StateAsync(c.Transactions,c.Book.PortfolioId);var targetState=await StateAsync(target,c.Book.PortfolioId);Assert.Equal("Active",sourceState);Assert.Equal(sourceState,targetState);
  var accepted=sourceEvents.SelectMany(e=>e switch{LedgerPostingCompletedEvent v=>v.ProjectionFacts?.Items??[],LedgerPostingBatchCompletedEvent v=>v.ProjectionFacts?.Items??[],_=>Array.Empty<AcceptedLedgerPosting>()}).ToArray();
  var partial=accepted.Count(p=>p.Request.PositionRealization is{} r&&r.ClosedContracts<r.PriorContracts);Assert.True(partial>0);
  return new(sourceEvents.Count,accepted.Length,partial,true,true,true,true,sourceState,targetState);
 }
 static async Task<string> SourceHashesAsync(IPostgresEventTransaction tx,long cut)
 {
  var rows=await tx.ExecuteAsync((db,ct)=>db.QueryAsync("SELECT eventversion,eventpayload FROM event_log WHERE eventversion<=$1 ORDER BY eventversion;",[cut],r=>(Id:r.GetInt64(0),Bytes:r.GetFieldValue<byte[]>(1)),ct));
  return string.Join("\n",rows.Select(r=>r.Id.ToString(CultureInfo.InvariantCulture)+":"+Convert.ToHexStringLower(SHA256.HashData(r.Bytes))));
 }
 static async Task<string> StateAsync(IPostgresEventTransaction tx,int portfolio)=>(string)(await tx.ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT operating_state FROM portfolio_financial.financial_authority WHERE portfolio_id=$1;",[portfolio],ct)))!;
 static Task<string> BusinessRowsAsync(IPostgresEventTransaction tx,FinancialBookConfiguration book)=>tx.ExecuteAsync(async(db,ct)=>
 {
  var parts=new List<string>();
  foreach(var table in new[]{"ledger_transaction","ledger_journal","ledger_entry","ledger_account_balance","financial_encumbrance","financial_source_receipt","ledger_valuation"})
  {
   var rows=await db.QueryAsync($"SELECT (to_jsonb(t)-'created_transaction_id')::text FROM portfolio_financial.{table} t WHERE book_id=$1 ORDER BY (to_jsonb(t)-'created_transaction_id')::text;",[book.BookId],r=>r.GetString(0),ct);
   parts.Add(table+":"+string.Join("|",rows));
  }
  return string.Join("\n",parts);
 });
}
