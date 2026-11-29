using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.IntegrationTesting;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.UI.Net.ViewModels.Portfolio;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Replays synthetic executions through independent cash, accounting, position and UI readers.</summary>
[Collection("PortfolioFinancialDatabase")]
public sealed class AccountReconciliationIntegrationTests(PortfolioEventStoreFixture fixture):IClassFixture<PortfolioEventStoreFixture>
{
    static readonly DateTime OpenAt=new(2026,11,12,15,0,0,DateTimeKind.Utc);
    static readonly DateTime MarkAt=new(2026,11,27,15,0,0,DateTimeKind.Utc);
    static readonly DateOnly Day=new(2026,11,12);
    static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,NumberHandling=JsonNumberHandling.AllowReadingFromString};
    sealed class Clock:IEmulatorClock {public DateTime UtcNow{get;set;}=OpenAt;}
    sealed record FundCase(int Id,string Name,decimal Capital,decimal Cash,decimal Realized,decimal Commission);
    sealed record LegCase(string Contract,int Quantity,decimal Multiplier,decimal Mark);
    sealed record FillCase(int Leg,int Quantity,decimal Price,decimal Commission);
    sealed record TradeCase(int TradeId,int FundId,bool Open,TradeStrategyKind Strategy,decimal ExpectedNetPnl,LegCase[] Legs,FillCase[] Opening,FillCase[] Closing);
    sealed record Scenario(FundCase[] Funds,TradeCase[] Trades,decimal Cash,decimal GrossRealized,decimal Commissions,
        decimal Unrealized,decimal MarketValue,decimal NetPnl,decimal NetValue,int OpenTrades,int ClosedTrades,int NetContracts);
    static Guid Id(string text)=>new(SHA256.HashData(Encoding.UTF8.GetBytes("isolated-reconciliation:"+text))[..16]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recorded_cash_pnl_positions_and_reserves_agree_after_posting_replay_and_emulator_restart(bool expireReserve)
    {
        _=fixture;
        var connection=new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION"));
        connection.Port.Should().NotBe(5432,"this regression must never touch development trading data");
        connection.Database.Should().StartWith("ifm_eventlog_bench_");
        var scenarioText=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Reconciliation","scenario.json"));
        var scenario=JsonSerializer.Deserialize<Scenario>(scenarioText,Json)!;
        var book=await CreateBook(b=>b with{Funds=scenario.Funds.Select(f=>b.Funds[0] with{FundId=f.Id}).ToArray()});
        long revision=0;
        async Task Configure(LedgerConfigurationRequest body) {
            var command=LedgerConfigurationIntegrationTests.Command(book,revision,body);
            await new LedgerConfigurationStore(Transactions()).ConfigureAsync(command,command.Complete,FinancialCanonicalHash.Compute);
            revision++;
        }
        await Configure(new(){Action=LedgerConfigurationAction.AddAccountVersion,BookId=book.BookId,ExpectedVersion=0,
            Accounts=[new(104,1,"Asset",PostingSide.Debit,true,"settlement"),new(105,1,"Income",PostingSide.Credit,true,"realized")],Reason="Synthetic reconciliation accounts"});
        var settlement=RuleFor(LedgerTransactionKind.TradeSettlement,104,101);
        var realized=RuleFor(LedgerTransactionKind.RealizedPnl,104,105);
        await Configure(new(){Action=LedgerConfigurationAction.AddPostingRuleVersion,BookId=book.BookId,Rules=[settlement,realized],PeriodStart=new(2020,1,1),Reason="Synthetic reconciliation rules"});
        foreach(var fund in scenario.Funds) {
            var capital=Request(book,LedgerTransactionKind.DepositConfirmed,fund.Capital,revision);
            capital=capital with{Body=capital.Body with{FundId=fund.Id,AccountingDate=Day,ValueDate=Day}};
            await Post(capital with{InputSha256=FinancialCanonicalHash.Request(capital)});revision++;
        }
        var clock=new Clock();var emulatorStore=new InMemoryEmulatorLedgerStore();
        var emulatorScenario=new EmulatorScenario("RECONCILIATION-TEST","USD",1_000_000m,.65m,TimeSpan.FromSeconds(2),IsolationScope:"isolated-reconciliation");
        var emulator=new EmulatorLedger(emulatorScenario,clock,emulatorStore);
        var host=KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint>.StartShared();
        var tradeDb=host.GetRequiredService<IDbContextFactory>().TradeDb;
        var trades=new List<EstablishedTradeDefinition>();var positions=new List<StrategyPositionSnapshot>();
        foreach(var sample in scenario.Trades) {
            var id=new TradeEntityId(book.PortfolioId,sample.FundId,sample.TradeId+10000,sample.TradeId);
            var component=Id($"{sample.TradeId}:component");
            var legs=sample.Legs.Select((l,i)=>new TradeLegDefinition{TradeLegId=Id($"{sample.TradeId}:leg:{i}"),
                ContractId=l.Contract,ContractKey=l.Contract,AssetFamily=TradeAssetFamily.FuturesOption,SignedQuantity=l.Quantity,
                CashMultiplier=l.Multiplier,Expiry=DateOnly.ParseExact(l.Contract.Substring(6,8),"yyyyMMdd",CultureInfo.InvariantCulture)}).ToArray();
            ExecutionFillEvidence[] Fills(FillCase[] input,bool closing)=>input.Select((f,i)=>new ExecutionFillEvidence{
                ExecutionFillId=Id($"{sample.TradeId}:{closing}:fill:{i}"),ExecutionAttemptId=Id($"{sample.TradeId}:{closing}:attempt"),ComponentId=component,
                TradeLegId=legs[f.Leg].TradeLegId,ContractId=legs[f.Leg].ContractId,SignedQuantity=f.Quantity,Price=f.Price,Commission=f.Commission,
                FilledAtUtc=OpenAt.AddMinutes(closing?1:0),ExternalExecutionId=$"RECON-{sample.TradeId}-{closing}-{i}"}).ToArray();
            var opening=Fills(sample.Opening,false);var closing=Fills(sample.Closing,true);
            var trade=new EstablishedTradeDefinition{Id=id,AssetFamily=TradeAssetFamily.FuturesOption,StrategyKind=sample.Strategy,SourceComponentId=component,
                ExecutionAttemptId=opening[0].ExecutionAttemptId,Status=EstablishedTradeStatus.Open,Legs=legs,OriginalFills=opening,
                OpeningValue=opening.Sum(f=>f.SignedQuantity*f.Price*50),OpeningCommission=opening.Sum(f=>f.Commission),EstablishedAtUtc=OpenAt,EvidenceRevision=1};
            var machine=new StrategyPositionActorStateMachine();
            machine.Open(trade,StrategyPositionId.Create(id,sample.Strategy).PositionId,OpenAt).Accepted.Should().BeTrue();
            foreach(var (fills,isClosing) in new[]{(opening,false),(closing,true)}) {
                if(fills.Length==0)continue;
                foreach(var fill in fills) {
                    clock.UtcNow=fill.FilledAtUtc;
                    var request=new FrameworkOrderRequest(emulatorScenario.AccountAlias,fill.ExternalExecutionId,fill.ExecutionFillId,component,
                        FrameworkOrderShape.FuturesOutright,false,[new(fill.TradeLegId,fill.ContractId,fill.SignedQuantity,null,null,null,50)],
                        Math.Sign(fill.SignedQuantity)*fill.Price,Math.Sign(fill.SignedQuantity)*fill.Price,Math.Sign(fill.SignedQuantity)*fill.Price,
                        .001m,clock.UtcNow.AddMinutes(1),"synthetic","isolated",0,0);
                    emulator.Place(request);
                    emulator.TryMatch(fill.ExternalExecutionId,[new(fill.ContractId,fill.Price,fill.Price,10,10,clock.UtcNow,1,1)]).Should().BeTrue();
                    emulator.TryMatch(fill.ExternalExecutionId,[new(fill.ContractId,fill.Price,fill.Price,10,10,clock.UtcNow,1,2)]).Should().BeFalse("filled replay must not duplicate execution cash");
                }
                var orderLegs=isClosing?legs.Select(l=>l with{SignedQuantity=-l.SignedQuantity}).ToArray():legs;
                var order=new TradeOrderDefinition{Id=new(id.PortfolioId,id.FundId,id.OrderId+(isClosing?1:0)),Revision=1,ValueDate=Day,
                    PositionType=isClosing?TradeOrderPositionType.Closing:TradeOrderPositionType.Opening,
                    Components=[new(){ComponentId=component,ReservedTradeId=id.TradeId,StrategyKind=sample.Strategy,Legs=orderLegs}]};
                var config=new FinancialPostingConfiguration(book.BookId,sample.FundId,book.Funds.Single(f=>f.FundId==sample.FundId).Reference,
                    [settlement,Rule(LedgerTransactionKind.Commission),realized],true,Day);
                var basis=opening.GroupBy(f=>f.TradeLegId).ToDictionary(g=>g.Key,g=>g.Sum(f=>f.SignedQuantity*f.Price*50));
                var batch=BrokerExecutionAccountingModel.Create(new(config,order,fills,"synthetic-reconciliation",DateTime.UtcNow,basis));
                var operation=Guid.NewGuid();var at=DateTime.UtcNow;
                var command=new PostFundTransactionsCommand{CommandId=operation,OperationId=operation,PortfolioId=book.PortfolioId,EntityId=new(book.PortfolioId),
                    Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,book.PortfolioId.ToString()),
                    ExpectedFinancialRevision=revision,RequestedAtUtc=at,ExpiresAtUtc=at.AddMinutes(2),Access=new("reconciliation-test",["PortfolioAdministrator"]),Body=batch};
                command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
                var prepared=batch.Items.Select(item=>new PreparedLedgerPosting(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),item)).ToArray();
                Task<LedgerPostingBatchCompletedEvent> Apply()=>new GeneralLedgerStore(Transactions()).PostAsync(command,prepared,
                    (body,rule,prior,original,remaining)=>LedgerPostingModel.Calculate(body,rule,prior,original,remaining),command.Complete);
                var first=await Apply();(await Apply()).Id.Should().Be(first.Id);revision++;
            }
            if(closing.Length>0) {
                machine.Close(closing,OpenAt.AddMinutes(1)).Accepted.Should().BeTrue();
                trade=trade with{Status=EstablishedTradeStatus.Closed,ClosingFills=closing,EvidenceRevision=2};
            }
            var position=machine.Current!;
            if(sample.Open) {
                // These are retained synthetic expiry marks, including zero. They are not executable quotes.
                var marked=position.Legs.Select(l=>l with{CurrentPrice=sample.Legs.Single(x=>x.Contract==l.ContractId).Mark}).ToArray();
                position=position with{Legs=marked,AsOfUtc=MarkAt,ValueDate=new(2026,11,27),Phase=StrategyPositionPhase.MarkToMarket,
                    PositionSequence=2,HistoryPositionSequence=2,HistoryAsOfUtc=MarkAt,
                    MarketValue=marked.Sum(l=>l.SignedQuantity*l.CurrentPrice),UnrealizedPnl=marked.Sum(l=>l.SignedQuantity*(l.CurrentPrice-l.OpeningPrice))};
            }
            position=StrategyPositionHistoryProjection.EnrichPosition(position,trade);
            position.HistoryValuation!.NetPnl.Should().Be(sample.ExpectedNetPnl,$"trade {sample.TradeId} must match the independent regression amount");
            position.IsOpen.Should().Be(sample.Open);trades.Add(trade);positions.Add(position);
            await tradeDb.UpsertEstablishedTradeAsync(trade);
            await tradeDb.UpsertStrategyPositionAsync(position);
        }
        // A real working reserve must be exercised before proving that expiry/cancellation releases it.
        clock.UtcNow=MarkAt;
        const string stale="RECON-UNFILLED-2402";
        emulator.Place(new(emulatorScenario.AccountAlias,stale,Id("reserve-attempt"),Id("reserve-component"),FrameworkOrderShape.FuturesOutright,false,
            [new(Id("reserve-leg"),"SIM-UNFILLED",1,null,null,null,50)],10,10,10,.25m,clock.UtcNow.AddMinutes(1),"synthetic","isolated",5945,5945));
        emulator.Snapshot().AvailableFunds.Should().Be(scenario.Cash-5945);
        var observations=emulatorStore.Load()!.Observations.Length;
        if(expireReserve) {
            clock.UtcNow=clock.UtcNow.AddMinutes(2);
            emulator.Snapshot().AvailableFunds.Should().Be(scenario.Cash);
            emulator.TryMatch(stale,[new("SIM-UNFILLED",10,10,1,1,clock.UtcNow,1,1)]).Should().BeFalse();
        }
        emulator.Cancel(new(emulatorScenario.AccountAlias,stale,Id("cancel"),1));
        emulatorStore.Load()!.Observations.Skip(observations).Should().NotContain(o=>o.Kind==FrameworkObservationKind.Execution || o.Kind==FrameworkObservationKind.Commission);
        var hash=emulator.LedgerHash;emulator=new EmulatorLedger(emulatorScenario,clock,emulatorStore);emulator.LedgerHash.Should().Be(hash);
        var snapshot=emulator.Snapshot();snapshot.CashBalance.Should().Be(scenario.Cash);snapshot.AvailableFunds.Should().Be(scenario.Cash);
        var quantities=positions.Where(p=>p.IsOpen).SelectMany(p=>p.Legs).GroupBy(l=>l.ContractId).Select(g=>(Contract:g.Key,Qty:g.Sum(l=>l.SignedQuantity))).Where(p=>p.Qty!=0).ToDictionary(p=>p.Contract,p=>p.Qty);
        snapshot.Positions.ToDictionary(p=>p.ContractId,p=>p.SignedQuantity).Should().BeEquivalentTo(quantities);
        quantities.Should().HaveCount(scenario.NetContracts);positions.Count(p=>p.IsOpen).Should().Be(scenario.OpenTrades);
        positions.Count(p=>!p.IsOpen).Should().Be(scenario.ClosedTrades);
        positions.Sum(p=>p.RealizedPnl*50).Should().Be(scenario.GrossRealized);
        positions.Sum(p=>p.UnrealizedPnl*50).Should().Be(scenario.Unrealized);
        var market=positions.Where(p=>p.IsOpen).Sum(p=>p.MarketValue*50);market.Should().Be(scenario.MarketValue);
        (snapshot.CashBalance+market).Should().Be(scenario.NetValue);
        positions.Sum(p=>p.HistoryValuation!.NetPnl).Should().Be(scenario.NetPnl);
        var broker=new BrokerAccountSnapshotEvidence{AccountAlias=snapshot.AccountAlias,Currency=snapshot.Currency,CashBalance=snapshot.CashBalance,
            AvailableFunds=snapshot.AvailableFunds,Complete=snapshot.Complete,NewRiskAllowed=snapshot.NewRiskAllowed,Generation=snapshot.Generation,
            SourceSequence=snapshot.SourceSequence,AsOfUtc=snapshot.AsOfUtc,Positions=snapshot.Positions.Select(p=>new BrokerAccountPositionEvidence{
                ContractId=p.ContractId,SignedQuantity=p.SignedQuantity,AveragePrice=p.AveragePrice}).ToArray()};
        await AssertFinancialReadsAndExport(book,scenario,scenarioText,revision,broker,trades.ToArray(),positions.ToArray());
    }

    static LedgerPostingRule RuleFor(LedgerTransactionKind kind,int debit,int credit) {
        var rule=new LedgerPostingRule(Id("rule:"+kind),1,"",kind,new(debit,1),new(credit,1),true);
        return rule with{ContentHash=FinancialCanonicalHash.Compute(rule)};
    }

    static async Task AssertFinancialReadsAndExport(FinancialBookConfiguration book,Scenario scenario,string scenarioText,long revision,
        BrokerAccountSnapshotEvidence broker,EstablishedTradeDefinition[] trades,StrategyPositionSnapshot[] positions)
    {
        var query=new FinancialQueryStore(Transactions());
        var rows=await Transactions().ExecuteOnceAsync((db,ct)=>db.QueryAsync("""
            SELECT b.account_id,b.fund_id,b.balance,coalesce(sum(e.debit-e.credit),0)
            FROM portfolio_financial.ledger_account_balance b LEFT JOIN portfolio_financial.ledger_entry e
              ON e.book_id=b.book_id AND e.account_id=b.account_id AND e.fund_id=b.fund_id AND e.currency=b.currency
            WHERE b.book_id=$1 GROUP BY b.account_id,b.fund_id,b.balance;
            """,[book.BookId],r=>(Account:r.GetInt32(0),Fund:r.GetInt32(1),Balance:r.GetDecimal(2),Entries:r.GetDecimal(3)),ct));
        rows.Should().OnlyContain(r=>r.Balance==r.Entries);rows.Where(r=>r.Account==101).Sum(r=>r.Balance).Should().Be(scenario.Cash);
        (-rows.Where(r=>r.Account==105).Sum(r=>r.Balance)).Should().Be(scenario.GrossRealized);
        rows.Where(r=>r.Account==103).Sum(r=>r.Balance).Should().Be(scenario.Commissions);
        var badJournals=await Transactions().ExecuteOnceAsync((db,ct)=>db.ScalarAsync("SELECT count(*) FROM (SELECT journal_id FROM portfolio_financial.ledger_entry WHERE book_id=$1 GROUP BY journal_id HAVING sum(debit)<>sum(credit)) t",[book.BookId],ct));
        badJournals.Should().Be(0L);
        var output=Environment.GetEnvironmentVariable("IFM_RECONCILIATION_EXPORT");
        if(!string.IsNullOrEmpty(output))Directory.CreateDirectory(output);
        void Export<T>(string name,T value) {if(!string.IsNullOrEmpty(output))File.WriteAllBytes(Path.Combine(output,name+".msgpack"),MessagePackBinarySerializer.Shared.Serialize(value));}
        Export("broker",broker);Export("trades",trades);Export("positions",positions);
        var portfolio=new PortfolioReadModel{PortfolioId=book.PortfolioId,PortfolioVersion=1,Name="Isolated Reconciliation Portfolio",OperatingState=TomasAI.IFM.Domain.Portfolio.Shared.Contracts.PortfolioOperatingState.Active};
        Export("portfolio",portfolio);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var producer=new NatsActorProducer(new NatsProducerOptions{Url=DomainActorIntegrationInfrastructureFixture.NatsUrl},NullLogger.Instance);
        await producer.StartAsync(new(ActorType.Query,"ReconciliationUi"+Guid.NewGuid().ToString("N")),deadline.Token);
        try {
            var api=new PortfolioFinancialApi(producer);
            foreach(var expected in trades) {
                var tradeRead=await new EstablishedTradeQueryApi(producer).GetAsync(expected.Id,expected.StrategyKind,deadline.Token);
                var positionRead=await new StrategyPositionQueryApi(producer).GetCurrentAsync(StrategyPositionId.Create(expected.Id,expected.StrategyKind),expected.StrategyKind,deadline.Token);
                tradeRead.Success.Should().BeTrue(tradeRead.ErrorMessage);tradeRead.Value.Should().NotBeNull("every established trade must have a visible projection");
                positionRead.Success.Should().BeTrue(positionRead.ErrorMessage);positionRead.Value.Should().NotBeNull("every trade must have its corresponding UI position projection");
                var sample=scenario.Trades.Single(t=>t.TradeId==expected.Id.TradeId);
                positionRead.Value!.HistoryValuation!.NetPnl.Should().Be(sample.ExpectedNetPnl);
                positionRead.Value.ContractCashMultiplier.Should().Be(50);
                tradeRead.Value!.Legs.Should().OnlyContain(l=>l.CashMultiplier==50);
            }
            foreach(var fund in scenario.Funds) {
                var scope=new FinancialReadScope{PortfolioId=book.PortfolioId,FundId=fund.Id,Access=new("reconciliation",["PortfolioAdministrator"])};
                var balances=await api.GetAccountBalancesAsync(scope,new(),deadline.Token);balances.Success.Should().BeTrue(balances.ErrorMessage);
                balances.Value!.FinancialRevision.Should().Be(revision);balances.Value.Value!.AvailableCash.Should().Be(fund.Cash);
                using var ui=new FundMetricsViewModel(api);await ui.LoadAsync(book.PortfolioId,fund.Id,new(2026,1,1),new(2026,12,31)).WaitAsync(deadline.Token);
                ui.Report!.PnlAmount.Should().Be(fund.Realized);ui.Report.TradeCommission.Should().Be(fund.Commission);
                var reservations=await query.ReadAsync(scope,new GetFundReservationsPageRequest(100));reservations.Value!.Items.Should().BeEmpty();
                var transactions=await query.ReadAsync(scope,new GetFundTransactionsPageRequest(100));
                Export($"balances-{fund.Id}",balances.Value.Value);Export($"metrics-{fund.Id}",ui.Report);
                Export($"reservations-{fund.Id}",reservations.Value);Export($"transactions-{fund.Id}",transactions.Value);
                Export($"fund-{fund.Id}",new FundMandateReadModel{PortfolioId=book.PortfolioId,FundId=fund.Id,FundMandateVersion=1,Name=fund.Name,
                    OperatingState=TomasAI.IFM.Domain.Portfolio.Shared.Contracts.FundOperatingState.Active});
            }
        } finally {await producer.StopAsync(CancellationToken.None);}
        if(!string.IsNullOrEmpty(output)) {
            await File.WriteAllTextAsync(Path.Combine(output,"expected.json"),scenarioText);
            await File.WriteAllTextAsync(Path.Combine(output,"metadata.json"),JsonSerializer.Serialize(new{portfolioId=book.PortfolioId,financialRevision=revision,observedUtc=MarkAt}));
        }
    }
}
