using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

[Collection("PortfolioFinancialDatabase")]
public sealed class LegacyRealizationCashReclassificationIntegrationTests(PortfolioEventStoreFixture fixture) : IClassFixture<PortfolioEventStoreFixture>
{
    [Fact]
    public async Task Five_linked_corrections_reconcile_four_trades_preserve_income_fees_and_originals_and_replay_once()
    {
        _=fixture;var book=await CreateBook();long revision=0;
        async Task Configure(LedgerConfigurationRequest body)
        {
            var command=LedgerConfigurationIntegrationTests.Command(book,revision,body);
            await new LedgerConfigurationStore(Transactions()).ConfigureAsync(command,info=>command.Complete(info),FinancialCanonicalHash.Compute);
            revision++;
        }
        await Configure(new(){Action=LedgerConfigurationAction.AddAccountVersion,BookId=book.BookId,
            Accounts=[new(104,1,"Asset",PostingSide.Debit,true,"asset"),new(106,1,"RealizedPnl",PostingSide.Credit,true,"income")],Reason="Reconciliation regression chart"});
        LedgerPostingRule MakeRule(LedgerTransactionKind kind,int debit,int credit)
        {
            var rule=new LedgerPostingRule(Guid.NewGuid(),1,"",kind,new(debit,1),new(credit,1),true);
            return rule with{ContentHash=FinancialCanonicalHash.Compute(rule)};
        }
        var legacy=MakeRule(LedgerTransactionKind.RealizedPnl,101,106);
        var settlement=MakeRule(LedgerTransactionKind.TradeSettlement,104,101);
        await Configure(new(){Action=LedgerConfigurationAction.AddPostingRuleVersion,BookId=book.BookId,
            Rules=[legacy,settlement],PeriodStart=new(2020,1,1),Reason="Historical cash rule and signed settlement"});
        async Task<LedgerPostingCompletedEvent> Add(LedgerTransactionKind kind,decimal amount,int? trade=null)
        {
            var command=Request(book,kind,amount,revision);
            var rule=kind==LedgerTransactionKind.RealizedPnl?legacy:kind==LedgerTransactionKind.TradeSettlement?settlement:Rule(kind);
            command=command with{Body=command.Body with{
                Source=command.Body.Source with{TradeId=trade,OrderId=trade,SourceSequence=revision+1,
                    SourceContentHash=FinancialCanonicalHash.Compute(new{book.BookId,kind,amount,trade,revision})},
                PostingRule=new(){RuleId=rule.RuleId,Version=rule.Version,ContentHash=rule.ContentHash}}};
            var result=await Post(command with{InputSha256=FinancialCanonicalHash.Request(command)});revision++;return result;
        }
        await Add(LedgerTransactionKind.DepositConfirmed,10000);
        foreach(var (trade,income) in new[]{(1501,-347.50m),(2103,-17.50m),(2602,77.50m),(2802,12.50m)})
        {
            await Add(LedgerTransactionKind.TradeSettlement,-income,trade);
            await Add(LedgerTransactionKind.Commission,5.20m,trade);
            if(trade==2802){await Add(LedgerTransactionKind.RealizedPnl,-12.50m,trade);await Add(LedgerTransactionKind.RealizedPnl,25m,trade);}
            else await Add(LedgerTransactionKind.RealizedPnl,income,trade);
        }
        var originals=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("""
            SELECT j.journal_id,j.journal_hash,t.payload::text,
                COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=101),0),
                COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=104),0),
                COALESCE(sum(e.credit-e.debit) FILTER(WHERE e.account_id=106),0)
            FROM portfolio_financial.ledger_transaction t JOIN portfolio_financial.ledger_journal j USING(transaction_id)
            JOIN portfolio_financial.ledger_entry e USING(journal_id)
            WHERE t.book_id=$1 AND t.kind=8 GROUP BY j.journal_id,t.payload ORDER BY j.journal_id;
            """,[book.BookId],row=>new LegacyRealizationCashReclassification.OriginalJournal(row.GetInt64(0),row.GetString(1),
                Newtonsoft.Json.JsonConvert.DeserializeObject<LedgerPostingRequest>(row.GetString(2))!,row.GetDecimal(3),row.GetDecimal(4),row.GetDecimal(5)),token));
        originals.Should().HaveCount(5);
        var scope=new FinancialReadScope{PortfolioId=book.PortfolioId,FundId=book.Funds[0].FundId,Access=new("integration",["PortfolioAdministrator"])};
        var range=new GetFundPerformanceMetricsRequest(new(2026,1,1),DateOnly.FromDateTime(DateTime.UtcNow));
        var before=await new FinancialQueryStore(Transactions()).ReadAsync(scope,range);
        before.Value!.PnlAmount.Should().Be(-275);before.Value.TradeCommission.Should().Be(20.80m);
        var cashBefore=await Cash(book);cashBefore.Should().Be(9429.20m);
        await Configure(new(){Action=LedgerConfigurationAction.RetirePostingRule,BookId=book.BookId,Rules=[legacy],Reason="Retire legacy cash realization"});
        var current=legacy with{Version=2,Debit=new(104,1),ContentHash=""};current=current with{ContentHash=FinancialCanonicalHash.Compute(current)};
        await Configure(new(){Action=LedgerConfigurationAction.AddPostingRuleVersion,BookId=book.BookId,ExpectedVersion=1,
            Rules=[current],PeriodStart=new(2020,1,1),Reason="Realization clears asset basis"});
        var operation=Guid.NewGuid();var at=DateTime.UtcNow;
        var batch=LegacyRealizationCashReclassification.Create(originals,legacy,settlement,current,operation,at);
        var command=new PostFundTransactionsCommand{CommandId=operation,OperationId=operation,PortfolioId=book.PortfolioId,EntityId=new(book.PortfolioId),
            Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,book.PortfolioId.ToString()),
            RequestedAtUtc=at,ExpiresAtUtc=at.AddMinutes(2),ExpectedFinancialRevision=revision,Body=batch,Access=new("integration",["PortfolioAdministrator"])};
        command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
        var prepared=batch.Items.Select(item=>new PreparedLedgerPosting(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),item)).ToArray();
        Task<LedgerPostingBatchCompletedEvent> Apply()=>new GeneralLedgerStore(Transactions()).PostAsync(command,prepared,
            (body,rule,previous,lines,remaining)=>LedgerPostingModel.Calculate(body,rule,previous,lines,remaining),info=>command.Complete(info));
        var posted=await Apply();(await Apply()).Id.Should().Be(posted.Id);
        (await Cash(book)).Should().Be(9704.20m);((await Cash(book))-cashBefore).Should().Be(275);
        var after=await new FinancialQueryStore(Transactions()).ReadAsync(scope,range);after.Value.Should().Be(before.Value);
        var tradeStates=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("""
            SELECT e.trade_id,sum(e.debit-e.credit) FILTER(WHERE e.account_id=101),
                sum(e.debit-e.credit) FILTER(WHERE e.account_id=104),sum(e.credit-e.debit) FILTER(WHERE e.account_id=106),
                sum(e.debit-e.credit) FILTER(WHERE e.account_id=103)
            FROM portfolio_financial.ledger_entry e WHERE e.book_id=$1 AND e.trade_id IS NOT NULL
            GROUP BY e.trade_id;
            """,[book.BookId],row=>(Trade:row.GetInt32(0),Cash:row.GetDecimal(1),Asset:row.GetDecimal(2),Income:row.GetDecimal(3),Fee:row.GetDecimal(4)),token));
        tradeStates.Should().HaveCount(4);
        foreach(var state in tradeStates){state.Asset.Should().Be(0);state.Cash.Should().Be(state.Income-state.Fee);state.Fee.Should().Be(5.20m);}
        var hashes=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("SELECT journal_hash FROM portfolio_financial.ledger_journal WHERE book_id=$1 AND kind=8 ORDER BY journal_id;",
            [book.BookId],row=>row.GetString(0),token));hashes.Should().Equal(originals.Select(x=>x.JournalHash));
        var corrections=await Transactions().ExecuteOnceAsync((db,token)=>db.QueryAsync("SELECT related_journal_id FROM portfolio_financial.ledger_transaction WHERE operation_id=$1;",
            [operation],row=>row.GetInt64(0),token));corrections.Should().BeEquivalentTo(originals.Select(x=>x.JournalId));
    }
}
