using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Events;
using TomasAI.IFM.Domain.Portfolio.Shared.Fund.Events;
using TomasAI.IFM.Domain.Portfolio.Shared.FinancialPolicy.Events;
using TomasAI.IFM.Domain.Portfolio.Command.State;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;

using NSubstitute;
using NATS.Net;
using NATS.Client.Core;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Actual isolated PostgreSQL source/authority/risk admission, with
/// explicitly controlled50k/oneES inputs. This is not public historical trading proof.</summary>
[Collection("PortfolioFinancialDatabase"), Trait("Category","PortfolioFinancial"), Trait("Infrastructure","SelfContained")]
public sealed class FinancialAuthorityRenewalIntegrationTests(PortfolioEventStoreFixture fixture):IClassFixture<PortfolioEventStoreFixture>
{
    static readonly DateTime Now=new(2026,11,4,14,30,0,DateTimeKind.Utc);
    sealed class Clock:TimeProvider { internal DateTime At=Now;public override DateTimeOffset GetUtcNow()=>new(At); }
    [Fact]
    public async Task Expired_authority_is_renewed_from_real_committed_sources_and_spending_preserves_cash_and_working_obligations()
    {
        var scenario=Fixture();var clock=new Clock();
        var transactions=new PostgresEventTransaction(new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")??throw new InvalidOperationException("Isolated fixture required"),"System.Data.Postgres"),timeProvider:clock);
        await new PortfolioFinancialSchema(transactions).InitializeAsync();await PortfolioOrderCompositionIntegrationTests.InitializePortfolioSchema();
        await transactions.ExecuteAsync(async(db,token)=>
        {
            foreach(var stream in scenario.Events)
            {long revision=0;foreach(var value in stream.Value)await db.AppendAsync(new EnlistedEventAppend(stream.Key,value.CommandId,value.Value,revision++),token);}
            return true;
        });
        var book=scenario.Financial.Book;
        var ordinary=new PortfolioFinancialStore(transactions);
        await ordinary.CreateBookAsync(book,[new(101,1,"Cash",PostingSide.Debit,true,"cash"),new(102,1,"Equity",PostingSide.Credit,true,"equity"),new(103,1,"Expense",PostingSide.Debit,true,"expense")],
            [GeneralLedgerPostingIntegrationTests.Rule(LedgerTransactionKind.DepositConfirmed),GeneralLedgerPostingIntegrationTests.Rule(LedgerTransactionKind.Commission),GeneralLedgerPostingIntegrationTests.Rule(LedgerTransactionKind.RealizedPnl)],new(2026,1,1),new(2026,12,31));
        var opening=GeneralLedgerPostingIntegrationTests.Request(book,LedgerTransactionKind.DepositConfirmed,50000,0) with{RequestedAtUtc=clock.At,ExpiresAtUtc=clock.At.AddMinutes(2)};
        opening=opening with{Body=opening.Body with{AccountingDate=DateOnly.FromDateTime(clock.At),ValueDate=DateOnly.FromDateTime(clock.At),Source=opening.Body.Source with{OccurredAtUtc=clock.At}}};
        opening=opening with{InputSha256=FinancialCanonicalHash.Request(opening)};await new GeneralLedgerStore(transactions,timeProvider:clock).PostAsync(opening,
            [new(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),opening.Body)],
            (body,rule,prior,original,remaining)=>LedgerPostingModel.Calculate(body,rule,prior,original,remaining),opening.Complete);
        async Task<string> OriginalJournal()=>await transactions.ExecuteAsync(async(db,token)=>(string)(await db.ScalarAsync("SELECT jsonb_agg(to_jsonb(j) ORDER BY journal_id)::text FROM portfolio_financial.ledger_journal j WHERE book_id=3 AND kind=1;",[],token))!);
        var originalJournal=await OriginalJournal();
        var sources=new PortfolioEventStore(fixture.EventSourceDb,timeProvider:clock);
        var catalog=Substitute.For<IConfigurationDbContext>();
        catalog.GetStrategyCatalogAsync(scenario.Key,Arg.Any<CancellationToken>()).Returns(scenario.Catalog[scenario.Key]);
        var preparer=new FinancialAuthorityPreparation(new(transactions),sources,catalog,clock);
        var scope=new FinancialReadScope{PortfolioId=1,Access=new("controlled-authority",["PortfolioAdministrator"])};
        await using var bus=new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("financialauthority",includeCql:false);
        await bus.StartBrokerOnlyAsync();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var server=new NatsClient(bus.NatsUrl);await server.ConnectAsync();
        var route=new ActorSubject(ActorType.Command,ConfigureLedgerCommand.Actor,ConfigureLedgerCommand.Verb,"1");
        await using var subscription=await server.Connection.SubscribeCoreAsync<byte[]>(route.ToString(),serializer:new NatsByteArrayMessageSerializer());
        await server.Connection.PingAsync(deadline.Token);
        var producer=new NatsActorProducer(new NatsProducerOptions{Url=bus.NatsUrl},NullLogger.Instance);
        await producer.StartAsync(new(ActorType.Command,$"FinancialAuthorityFixture{Guid.NewGuid():N}"),deadline.Token);
        var context=Substitute.For<ICommandActorContext<LedgerConfigurationCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command,LedgerConfigurationCommandActor.ActorName));
        var container=Substitute.For<IContainerInstance>();context.Container.Returns(container);
        container.Resolve<ICommandAuditLogger>().Returns(new TomasAI.IFM.Application.EventSourcing.Command.CommandAuditCoordinator(fixture.EventSourceDb));
        var supervisor=Substitute.For<IActorSupervisor>();supervisor.CreateMailbox(context.ActorId).Returns(Substitute.For<IActorMailbox>());
        supervisor.GetProducer(context.ActorId).Returns(Substitute.For<IActorProducer>());
        var projector=Substitute.For<IEventProjector<LedgerConfigurationCommandActor>>();
        var owner=new LedgerConfigurationCommandActor(context,new(new LedgerConfigurationStore(transactions,timeProvider:clock),
            new PortfolioDbReadTestContext(ordinary),sources,projector,NullLogger<LedgerConfigurationCommandActor>.Instance,timeProvider:clock),NullLogger<LedgerConfigurationCommandActor>.Instance);
        await owner.StartAsync(supervisor,deadline.Token);
        var api=new PortfolioFinancialApi(producer,clock);
        async Task<ServiceResult<GuidResult>> Send(ConfigureLedgerCommand command)
        {
            var pending=api.ConfigureAsync(command,deadline.Token).AsTask();
            using var message=new NatsActorMessage(await subscription.Msgs.ReadAsync(deadline.Token));
            await owner.HandleMessageAsync(message,message.Subject.ThreadId,deadline.Token);
            return await pending.WaitAsync(deadline.Token);
        }
        try
        {
        async Task<(FinancialBookConfiguration Book,long Revision)> Renew()
        {
            var prepared=await preparer.PrepareAsync(scope,new(true),default);
            var command=LedgerConfigurationIntegrationTests.Command(book,prepared.FinancialRevision,prepared.Value!.Draft with{Reason="Renew current source-qualified controlled financial authority."}) with{RequestedAtUtc=clock.At,ExpiresAtUtc=clock.At.AddMinutes(1)};
            command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
            // Exercise the same normal API/MessagePack/NATS/command actor validation
            // and source-checked transaction that public maintenance uses.
            var rejectedId=Guid.NewGuid();
            var rejected=command with{CommandId=rejectedId,OperationId=rejectedId,Body=command.Body with{Reason=""}};
            rejected=rejected with{InputSha256=FinancialCanonicalHash.Request(rejected)};
            var invalid=await Send(rejected);invalid.Success.Should().BeFalse();invalid.ErrorMessage.Should().Contain("bounded audit reason");
            (await ordinary.ReadOperationAsync<LedgerConfigurationCompletedEvent>(1,rejected.OperationId)).Should().BeNull();
            var acceptedRefresh=await Send(command);acceptedRefresh.Success.Should().BeTrue(acceptedRefresh.ErrorMessage);
            var completed=(await ordinary.ReadOperationAsync<LedgerConfigurationCompletedEvent>(1,command.OperationId,command.InputSha256))!;
            return ((await ordinary.ReadBookAsync(1))!,completed.Receipt.FinancialRevision);
        }
        var initial=await Renew();initial.Book.Funds[0].Reference.ValidUntilUtc.Should().Be(Now.AddMinutes(5));
        clock.At=Now.AddMinutes(6);
        var request=PortfolioOrderCompositionIntegrationTests.Request(initial.Book);
        request=request with{RequestedAtUtc=clock.At,ExpiresAtUtc=clock.At.AddMinutes(1),Body=request.Body with
        {ValueDate=DateOnly.FromDateTime(clock.At),ValidUntilUtc=clock.At.AddMinutes(1),DeploymentKey=scenario.Key,RequiredCapital=25000,MaximumLoss=777,StressLoss=74000,Notional=370000,
            BrokerAccountAlias=book.ExecutionAccountReference,BrokerEnvironment=PortfolioBrokerEnvironment.Emulator,
            FuturesStopRisk=new(PortfolioFuturesStopRisk.Version,15,50,2,25,0,Guid.NewGuid(),2,new('a',64)),
            Components=request.Body.Components.Select(component=>component with{Legs=component.Legs.Select(leg=>leg with{CashMultiplier=50}).ToArray()}).ToArray()}};
        var stop=request.Body.FuturesStopRisk!;
        var funding=new PortfolioFuturesFunding(PortfolioFuturesFunding.Version,1,0,25000,25000,1,1000,
            stop.PolicyId,(int)stop.PolicyVersion,stop.PolicyHash,request.Body.EvidenceHash,book.ExecutionAccountReference,
            new(){EvidenceId=Guid.NewGuid(),Version=1,ContentHash=new('c',64),Source="IBKR-Emulator/GrossContractMargin/v1",Environment="Emulator",ObservedAtUtc=clock.At,ValidUntilUtc=request.Body.ValidUntilUtc},"").Seal();
        request=request with{Body=request.Body with{FuturesFunding=funding,RequiredCapital=funding.TotalCashFundingUsd}};
        request=request with{InputSha256=FinancialCanonicalHash.Request(request)};
        var risk=new PortfolioOrderCompositionStore(transactions,timeProvider:clock);
        var expired=await FluentActions.Awaiting(()=>risk.EvaluateAsync(request,PortfolioOrderCompositionIntegrationTests.Evaluate)).Should().ThrowAsync<FinancialOperationException>();
        expired.Which.Code.Should().Be(FinancialReasons.AuthorityRevoked);
        var fresh=await Renew();fresh.Book.Funds[0].Reference.ValidUntilUtc.Should().Be(clock.At.AddMinutes(5));
        fresh.Book.Funds[0].Reference.FinancialSnapshotHash.Should().NotBe(initial.Book.Funds[0].Reference.FinancialSnapshotHash);
        var accepted=await risk.EvaluateAsync(request,PortfolioOrderCompositionIntegrationTests.Evaluate);
        accepted.Receipt.Status.Should().Be(PortfolioOrderCompositionStatus.ExecuteTradeOrders);accepted.Receipt.TradeOrders.Should().ContainSingle();
        async Task<string> Capacity()=>await transactions.ExecuteAsync(async(db,token)=>(string)(await db.ScalarAsync("SELECT COALESCE(jsonb_agg(to_jsonb(c) ORDER BY scope_kind,scope_key,measure,unit),'[]'::jsonb)::text FROM portfolio_financial.capacity_usage c WHERE portfolio_id=1;",[],token))!);
        var capacity=await Capacity();
        using(var rows=System.Text.Json.JsonDocument.Parse(capacity))rows.RootElement.EnumerateArray().Should().Contain(row=>row.GetProperty("working").GetDecimal()>0);
        var draft=await preparer.PrepareAsync(scope,new(true),default);
        var changed=LedgerConfigurationIntegrationTests.Command(fresh.Book,draft.FinancialRevision-1,draft.Value!.Draft) with{RequestedAtUtc=clock.At,ExpiresAtUtc=clock.At.AddMinutes(1)};
        changed=changed with{InputSha256=FinancialCanonicalHash.Request(changed)};
        var conflict=await FluentActions.Awaiting(()=>new LedgerConfigurationStore(transactions,timeProvider:clock).ConfigureAsync(changed,changed.Complete,FinancialCanonicalHash.Compute)).Should().ThrowAsync<FinancialOperationException>();
        conflict.Which.Code.Should().Be(FinancialReasons.RevisionConflict);
        await Renew();(await Capacity()).Should().Be(capacity);
        var totals=await transactions.ExecuteAsync(async(db,token)=>(Journals:await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.ledger_journal WHERE book_id=3;",[],token),Cash:await db.ScalarAsync("SELECT balance FROM portfolio_financial.ledger_account_balance WHERE book_id=3 AND account_id=101 AND fund_id=2;",[],token)));
        totals.Journals.Should().Be(1L);Convert.ToDecimal(totals.Cash).Should().Be(50000);
        // Controlled confirmed cash movement, through the real posting store,
        // then actual API/actor authority renewal. No replacement capital grant.
        foreach(var movement in new[]{(LedgerTransactionKind.Commission,1m),(LedgerTransactionKind.RealizedPnl,375m),(LedgerTransactionKind.Commission,1m)})
        {
            var sourceBeforeMovement=await preparer.PrepareAsync(scope,new(true),default);
            var posting=GeneralLedgerPostingIntegrationTests.Request((await ordinary.ReadBookAsync(1))!,movement.Item1,movement.Item2,sourceBeforeMovement.FinancialRevision);
            posting=posting with{RequestedAtUtc=clock.At,ExpiresAtUtc=clock.At.AddMinutes(2),Body=posting.Body with{AccountingDate=DateOnly.FromDateTime(clock.At),ValueDate=DateOnly.FromDateTime(clock.At),Source=posting.Body.Source with{OccurredAtUtc=clock.At}}};
            posting=posting with{InputSha256=FinancialCanonicalHash.Request(posting)};
            await new GeneralLedgerStore(transactions,timeProvider:clock).PostAsync(posting,
                [new(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),posting.Body)],
                (body,rule,prior,original,remaining)=>LedgerPostingModel.Calculate(body,rule,prior,original,remaining),posting.Complete);
        }
        var changedCash=await Renew();changedCash.Book.Funds[0].Reference.FinancialSnapshotHash.Should().NotBe(fresh.Book.Funds[0].Reference.FinancialSnapshotHash);
        (await Capacity()).Should().Be(capacity);
        var afterProfit=await transactions.ExecuteAsync(async(db,token)=>(
            Capital:await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.ledger_journal WHERE book_id=3 AND kind=1;",[],token),
            Journals:await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.ledger_journal WHERE book_id=3;",[],token),
            Cash:await db.ScalarAsync("SELECT balance FROM portfolio_financial.ledger_account_balance WHERE book_id=3 AND account_id=101 AND fund_id=2;",[],token)));
        afterProfit.Capital.Should().Be(1L);afterProfit.Journals.Should().Be(4L);Convert.ToDecimal(afterProfit.Cash).Should().Be(50373);

        (await OriginalJournal()).Should().Be(originalJournal,"authority renewal cannot rewrite the original cash journal");
        }
        finally { await owner.StopAsync();await producer.StopAsync(); }
    }
    static Inputs Fixture()
    {
        var key = new CatalogKey(StrategyCatalogKind.Deployment, Guid.NewGuid(), 2); var family = new TradeStrategyFamilyReference(0, 0) { CatalogDeployment = key };
        var portfolio = new PortfolioAggregate(); var fund = new PortfolioFundAggregate(); var policy = new PortfolioFinancialPolicyAggregate();
        var envelope = new FundRiskEnvelopeReadModel
        {
            PortfolioId = 1,
            PortfolioVersion = 1,
            FundId = 2,
            FundMandateVersion = 1,
            EnvelopeId = Guid.NewGuid(),
            EnvelopeVersion = 4,
            CapacityState = FundCapacityState.Available,
            AllocatedCapital = 50000,
            AvailableCapital = 50000,
            MaximumRiskPerTrade = 1000,
            MaximumAggregateRisk = 4000,
            RemainingLossBudget = 5000,
            MaximumMargin = 25000,
            MaximumGrossNotional = 500000,
            MaximumContracts = 1,
            MaximumOpenPositions = 1,
            MaximumAbsoluteDelta = 100,
            EffectiveFromUtc = Now.AddHours(-1),
            ExpiresAtUtc = Now.AddHours(1),
            SourcePolicyId = 9,
            SourcePolicyVersion = 1
        };
        IPortfolioDomainEvent[] portfolioEvents = [new PortfolioCreatedEvent(Guid.NewGuid(),Guid.NewGuid(),1,Now,"fixture",new() { PortfolioId=1,PortfolioVersion=1,OperatingState=PortfolioOperatingState.Active,
            BrokerAccountRefs=["controlled-authority-account"],ActivePolicyId=9,ActivePolicyVersion=1,EffectiveFromUtc=Now.AddDays(-1) }),
            new FundAddedToPortfolioEvent(Guid.NewGuid(),Guid.NewGuid(),2,Now,"fixture",new(1,2)),new FundRiskEnvelopeDelegatedEvent(Guid.NewGuid(),Guid.NewGuid(),3,Now,"fixture",envelope)]; portfolio.Replay(portfolioEvents);
        IPortfolioFundDomainEvent[] fundEvents = [new FundMandateCreatedEvent(Guid.NewGuid(),Guid.NewGuid(),1,Now,"fixture",new() { PortfolioId=1,FundId=2,FundMandateVersion=1,Name="Test Fund",
            OperatingState=FundOperatingState.Active,UnderlyingUniverse=["ES"],PermittedTradeStrategyFamilies=[family],EffectiveFromUtc=Now.AddDays(-1) }),
            new FundTradeTemplateAssignedEvent(Guid.NewGuid(),Guid.NewGuid(),2,Now,"fixture",new() { PortfolioId=1,PortfolioVersion=1,FundId=2,FundMandateVersion=1,
                AssignmentVersion=3,TradeTemplateId=key.Id,TradeTemplateVersion=key.Version,TradeStrategyFamily=family,Enabled=true,UnderlyingUniverse=["ES"],EffectiveFromUtc=Now.AddDays(-1) })]; fund.Replay(fundEvents);
        IPortfolioFinancialPolicyDomainEvent[] policyEvents = [new PortfolioFinancialPolicyCreatedEvent(Guid.NewGuid(),Guid.NewGuid(),1,Now,"fixture",new() { PortfolioId=1,PolicyId=9,PolicyVersion=1,
            OperatingState=PortfolioFinancialPolicyState.Active,CapitalBase=50000,MaximumDeployableCapital=50000,MaximumRiskPerTrade=1000,MaximumAggregateRisk=10000,
            MaximumMargin=25000,MaximumGrossNotional=500000,MaximumOpenPositions=1,EffectiveFromUtc=Now.AddDays(-1),TradeFamilyLimits=[new() {
                CatalogDeployment=key,Enabled=true,MaximumRiskPerTrade=1000,MaximumAggregateRisk=6000,MaximumMargin=25000,MaximumGrossNotional=500000,MaximumOpenPositions=1 }] },Guid.NewGuid())]; policy.Replay(policyEvents);
        var financial = new FinancialAuthorityPreparationSnapshot(new()
        {
            BookId = 3,
            PortfolioId = 1,
            AccountingEntityId = Guid.NewGuid(),
            ExecutionAccountReference = "controlled-authority-account", Environment = "Emulator",
            MigrationQualified = true,
            Funds = [new() { FundId = 2 }]
        }, 5, 7, "NeedsRefresh", new Dictionary<int, decimal> { [2] = 50000 });
        var definition = new StoredStrategyCatalogDefinition(new() { Key = key, Code = "DEFAULT", Name = "Futures", Products = [new(1, "ES", "XCME", "USD")] }, new('A', 64), CatalogLifecycleStatus.Published, Now, "fixture", Now.AddDays(-1), "fixture", null, null);
        return new(financial, portfolio, new() { [2] = fund }, policy, new() { [key] = definition }, key,
            new() { ["Portfolio.1"] = portfolioEvents.Select(e=>(e.CommandId,(IEvent)e)).ToArray(), ["PortfolioFund.1.2"] = fundEvents.Select(e=>(e.CommandId,(IEvent)e)).ToArray(), ["PortfolioFinancialPolicy.1.9"] = policyEvents.Select(e=>(e.CommandId,(IEvent)e)).ToArray() });
    }
    sealed record Inputs(FinancialAuthorityPreparationSnapshot Financial, PortfolioAggregate Portfolio, Dictionary<int, PortfolioFundAggregate> Funds,
        PortfolioFinancialPolicyAggregate Policy, Dictionary<CatalogKey, StoredStrategyCatalogDefinition> Catalog, CatalogKey Key, Dictionary<string,(Guid CommandId,IEvent Value)[]> Events)
    {
        public FinancialAuthorityDraft Prepare() => FinancialAuthorityPreparationModel.Create(Financial, Portfolio, Funds, Policy, Catalog, true, Now);
    }
}
