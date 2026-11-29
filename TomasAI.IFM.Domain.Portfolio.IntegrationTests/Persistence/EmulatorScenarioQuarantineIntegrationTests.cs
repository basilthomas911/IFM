using FluentAssertions;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Application.Storage.TradePlanDb.Schema;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

[Collection("PortfolioFinancialDatabase")]
public sealed class EmulatorScenarioQuarantineIntegrationTests(PortfolioEventStoreFixture fixture) : IClassFixture<PortfolioEventStoreFixture>
{
    [Fact]
    public async Task Complete_scenario_reverses_every_account_preserves_originals_and_retries_without_double_posting()
    {
        _=fixture;
        var book=await CreateBook();
        var kinds=new[]{LedgerTransactionKind.TradeSettlement,LedgerTransactionKind.RealizedPnl,LedgerTransactionKind.Reversal};
        var rules=kinds.Select(kind=>new LedgerPostingRule(Guid.NewGuid(),1,"",kind,new(101,1),new(102,1),false))
            .Select(rule=>rule with{ContentHash=FinancialCanonicalHash.Compute(rule)}).ToArray();
        var configuration=LedgerConfigurationIntegrationTests.Command(book,0,new(){Action=LedgerConfigurationAction.AddPostingRuleVersion,
            BookId=book.BookId,Rules=rules,PeriodStart=new(2020,1,1),Reason="Isolated emulator quarantine regression"});
        await new LedgerConfigurationStore(Transactions()).ConfigureAsync(configuration,info=>configuration.Complete(info),FinancialCanonicalHash.Compute);
        var revision=1L;
        foreach(var (kind,amount) in new[]{(LedgerTransactionKind.TradeSettlement,100m),(LedgerTransactionKind.TradeSettlement,-110m),
            (LedgerTransactionKind.RealizedPnl,10m),(LedgerTransactionKind.Commission,1.30m)})
        {
            var command=Request(book,kind,amount,revision++);
            var rule=rules.SingleOrDefault(x=>x.Kind==kind)??Rule(kind);
            command=command with{Body=command.Body with{Source=command.Body.Source with{TradeId=3003,OrderId=3102},
                PostingRule=new(){RuleId=rule.RuleId,Version=rule.Version,ContentHash=rule.ContentHash}}};
            command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
            await Post(command);
        }
        var originals=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("""
            SELECT j.journal_id,j.journal_hash,sum(e.debit),t.payload::text
            FROM portfolio_financial.ledger_journal j JOIN portfolio_financial.ledger_transaction t USING(transaction_id)
            JOIN portfolio_financial.ledger_entry e USING(journal_id)
            WHERE j.book_id=$1 GROUP BY j.journal_id,t.payload ORDER BY j.journal_id;
            """,[book.BookId],row=>new EmulatorScenarioReversal.OriginalJournal(row.GetInt64(0),row.GetString(1),row.GetDecimal(2),
                Newtonsoft.Json.JsonConvert.DeserializeObject<LedgerPostingRequest>(row.GetString(3))!),token));
        var at=DateTime.UtcNow;var operation=Guid.NewGuid();
        var batch=EmulatorScenarioReversal.Create(originals,rules.Single(x=>x.Kind==LedgerTransactionKind.Reversal),operation,at);
        var reversal=new PostFundTransactionsCommand{CommandId=operation,OperationId=operation,PortfolioId=book.PortfolioId,EntityId=new(book.PortfolioId),
            Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,book.PortfolioId.ToString()),
            RequestedAtUtc=at,ExpiresAtUtc=at.AddMinutes(2),ExpectedFinancialRevision=revision,Body=batch,Access=new("integration",["PortfolioAdministrator"])};
        reversal=reversal with{InputSha256=FinancialCanonicalHash.Request(reversal)};
        var prepared=batch.Items.Select(item=>new PreparedLedgerPosting(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),item)).ToArray();
        Task<LedgerPostingBatchCompletedEvent> Apply()=>new GeneralLedgerStore(Transactions()).PostAsync(reversal,prepared,
            (body,rule,previous,lines,remaining)=>LedgerPostingModel.Calculate(body,rule,previous,lines,remaining),info=>reversal.Complete(info));
        var result=await Apply();(await Apply()).Id.Should().Be(result.Id);
        var balances=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("SELECT balance FROM portfolio_financial.ledger_account_balance WHERE book_id=$1;",[book.BookId],row=>row.GetDecimal(0),token));
        balances.Should().OnlyContain(value=>value==0);
        var counts=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("SELECT kind,count(*) FROM portfolio_financial.ledger_journal WHERE book_id=$1 GROUP BY kind;",[book.BookId],row=>(Kind:row.GetInt32(0),Count:row.GetInt64(1)),token));
        counts.Single(x=>x.Kind==(int)LedgerTransactionKind.Reversal).Count.Should().Be(4);
        var hashes=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("SELECT journal_hash FROM portfolio_financial.ledger_journal WHERE book_id=$1 AND kind<>10 ORDER BY journal_id;",[book.BookId],row=>row.GetString(0),token));
        hashes.Should().Equal(originals.Select(x=>x.JournalHash));
    }

    [Fact]
    public async Task Pending_quarantine_excludes_normal_trade_views_while_original_evidence_is_retained()
    {
        var id=Random.Shared.Next(100000,1000000000);
        await Transactions().ExecuteOnceAsync(async(db,token)=>
        {
            await db.ExecuteAsync(TradeSchemaDb.CreateStatement,[],token);
            await db.ExecuteAsync(TradePlanSchemaDb.CreateStatement,[],token);
            return true;
        });
        var connection=Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION") ?? "Host=localhost;Port=5432;Database=event-source-test-db";
        var settings=new TomasAI.IFM.Shared.Storage.DbConnectionSettings()
            .Add(TomasAI.IFM.Application.Storage.TradeDb.TradeDbContext.TradeDbConnection,connection,"System.Data.Postgres")
            .Add(TomasAI.IFM.Application.Storage.TradePlanDb.TradePlanDbContext.TradePlanDbConnection,connection,"System.Data.Postgres");
        var logger=Microsoft.Extensions.Logging.Abstractions.NullLogger<TomasAI.IFM.Framework.Storage.DbProvider>.Instance;
        // The same named additive objects used by normal startup must install the filters.
        await new TradeSchemaDb(settings,logger).CreateAsync(["emulator_scenario_quarantine"]);
        await new TradePlanSchemaDb(settings,logger).CreateAsync(["emulator_scenario_quarantine"]);
        await Transactions().ExecuteOnceAsync(async(db,token)=>
        {
            await db.ExecuteAsync(TradeSchemaDb.CreateStatement,[],token);
            await db.ExecuteAsync(TradePlanSchemaDb.CreateStatement,[],token);
            await db.ExecuteAsync("INSERT INTO trade.established_trade(portfolioid,fundid,orderid,tradeid,payload) VALUES($1,$1,$1,$1,$2);",[id,new byte[]{1,2,3}],token);
            var before=await db.ScalarAsync("SELECT count(*) FROM trade.established_trade_active WHERE portfolioid=$1;",[id],token);
            Convert.ToInt64(before).Should().Be(1);
            await db.ExecuteAsync("INSERT INTO trade.emulator_scenario_quarantine VALUES($1,$1,$1,$1,$2,$3,$4,'regression','Pending',now(),NULL);",[id,id+1,Guid.NewGuid(),new string('A',64)],token);
            Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM trade.established_trade_active WHERE portfolioid=$1;",[id],token)).Should().Be(0);
            Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM trade.established_trade WHERE portfolioid=$1;",[id],token)).Should().Be(1);
            await db.ExecuteAsync("INSERT INTO trade_plan.futures_trade_plan(portfolioid,fundid,orderid,tradeid,positionid,valuedate,planrevision,payload) VALUES($1,$1,$1,$1,$2,current_date,1,$3);",[id,Guid.NewGuid(),new byte[]{1,2,3}],token);
            Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM trade_plan.futures_trade_plan_active WHERE portfolioid=$1;",[id],token)).Should().Be(0);
            Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM trade_plan.futures_trade_plan WHERE portfolioid=$1;",[id],token)).Should().Be(1);
            await db.ExecuteAsync("UPDATE trade.emulator_scenario_quarantine SET state='Complete',receipt='{\"regression\":true}'::jsonb WHERE portfolioid=$1;",[id],token);
            Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM trade.established_trade_active WHERE portfolioid=$1;",[id],token)).Should().Be(0);
            return true;
        });
    }
}
