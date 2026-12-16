using NSubstitute;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Shared.Validation;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Controlled coordinator tests. Financial API replies are substituted;
/// native historical trading and ordinary financial preparation model are separate evidence.</summary>
public sealed class ReplayFinancialAuthorityMaintenanceTests
{
    sealed class BrokerStore : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner=new(); internal bool Missing;
        public EmulatorLedgerCheckpoint? Load()=>Missing?null:inner.Load();
        public void Save(EmulatorLedgerCheckpoint value)=>inner.Save(value);
    }
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly ReplayPortfolioFinancialInput Input;
        internal readonly ReplayTimeProvider Clock = new(new(2026,11,4,14,30,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly IPortfolioFinancialApi Financial=Substitute.For<IPortfolioFinancialApi>();
        internal readonly IPortfolioDbReadContext Database=Substitute.For<IPortfolioDbReadContext>();
        internal readonly BrokerStore Store=new();
        internal readonly EmulatorLedger Broker;
        internal readonly BacktestingEmulatorClock BrokerClock;
        internal readonly ReplayFinancialAuthorityMaintenance Owner;
        internal FinancialBookConfiguration Book;
        internal readonly List<ConfigureLedgerCommand> Commits=[];
        internal string Fault="";
        internal long Revision=5;
        internal decimal ObservedCash=50000;
        readonly Dictionary<Guid,LedgerConfigurationCompletedEvent> receipts=[];
        internal Fixture(bool schedule=true,bool four=false)
        {
            Input=ReplayPortfolioFinancialBaselineTests.Input(four);
            Barrier=new(Clock.Identity);Registry=new(Clock,Barrier);Scheduler=new(Clock,Barrier,Registry);
            var brokerClock=BrokerClock=new BacktestingEmulatorClock(Clock);
            Broker=new(brokerClock.CreateScenario(Input.Baseline.Ledger.Book!.ExecutionAccountReference,50000,1,TimeSpan.FromSeconds(2),futuresCashPolicy:EmulatorFuturesCashPolicies.IntradayEsVariationMargin,intradayFuturesMarginPerContractUsd:25000),brokerClock,Store);
            Broker.CommitBacktestingAccountRefresh(brokerClock);
            Book=Input.Baseline.Ledger.Book with{MigrationQualified=true,Funds=[Input.Baseline.Ledger.Book.Funds[0] with
                {CanSpend=true,Reference=new(){ValidUntilUtc=Clock.GetUtcNow().UtcDateTime.AddMinutes(5)}}]};
            Database.ReadBookAsync(101,Arg.Any<CancellationToken>()).Returns(_=>Task.FromResult<FinancialBookConfiguration?>(Book));
            Financial.GetAccountBalancesAsync(Arg.Any<FinancialReadScope>(),Arg.Any<GetAccountBalancesRequest>(),Arg.Any<CancellationToken>()).Returns(_=>
                new ServiceResult<FinancialRead<FinancialBalanceSnapshot>>(new FinancialRead<FinancialBalanceSnapshot>(FinancialReadStatus.Found,
                    new(201,"Active",[new(301,701,"USD",ObservedCash,0,Fault=="cash"?ObservedCash-1:ObservedCash)],0,ObservedCash,true),Revision,
                    Clock.GetUtcNow().UtcDateTime.AddSeconds(Fault=="stale"?-1:0))));
            Financial.PrepareFinancialAuthorityAsync(Arg.Any<FinancialReadScope>(),Arg.Any<PrepareFinancialAuthorityRequest>(),Arg.Any<CancellationToken>()).Returns(_=>
            {
                var at=Clock.GetUtcNow().UtcDateTime;var expiry=Fault=="expired"?at:at.AddMinutes(5);
                var reference=new FinancialAuthorityReference{ValidUntilUtc=expiry,SourceWatermark=$"actual-fixture-revision:{Revision}",ValuationWatermark=$"CashBasis:{Revision}"};
                var fund=Book.Funds[0] with{CanSpend=Fault!="disabled",Reference=reference,Deployments=Input.Baseline.Assignments.Select(assignment=>
                    new FinancialDeploymentAuthority(reference with{DeploymentKey=assignment.TradeStrategyFamily!.CatalogDeployment!},[],1000)).ToArray()};
                var draft=new FinancialAuthorityDraft(new(){Action=LedgerConfigurationAction.RefreshAuthority,BookId=201,
                    SourceCut=reference.SourceWatermark,Book=Book with{Funds=[fund],SourceWatermark=reference.SourceWatermark,ValuationWatermark=reference.ValuationWatermark}},[]);
                return new ServiceResult<FinancialRead<FinancialAuthorityDraft>>(new FinancialRead<FinancialAuthorityDraft>(FinancialReadStatus.Found,draft,Revision,at));
            });
            Financial.ConfigureAsync(Arg.Any<ConfigureLedgerCommand>(),Arg.Any<CancellationToken>()).Returns(call=>
            {
                var command=call.Arg<ConfigureLedgerCommand>();Commits.Add(command);
                Assert.Empty(new List<ValidationError>().ValidateCommandId(command.CommandId,command.CommandName).ValidateFinancialEntityId(command.EntityId,command.CommandName).ValidateLedgerConfiguration(command));
                Assert.Equal(ReplayFinancialAuthorityMaintenance.AuditReason,command.Body.Reason);
                Assert.Equal(LedgerConfigurationAction.RefreshAuthority,command.Body.Action);
                Assert.Equal(Revision,command.ExpectedFinancialRevision);
                Assert.Equal(FinancialCanonicalHash.Request(command),command.InputSha256);
                Book=command.Body.Book!;Revision++;
                receipts[command.OperationId]=new(){OperationId=command.OperationId,Receipt=new(command.OperationId,201,
                    LedgerConfigurationAction.RefreshAuthority,Revision,Clock.GetUtcNow().UtcDateTime,null,"Active")};
                return new ValueTask<ServiceResult<GuidResult>>(new ServiceResult<GuidResult>(new GuidResult(command.CommandId)));
            });
            Database.ReadOperationAsync<LedgerConfigurationCompletedEvent>(101,Arg.Any<Guid>(),Arg.Any<string?>(),Arg.Any<CancellationToken>())
                .Returns(call=>Task.FromResult(receipts.GetValueOrDefault(call.Arg<Guid>())));
            Owner=new(Clock,Barrier,Financial,Database,Broker,Store);
            if(schedule)Start();
        }
        internal void Start()=>Owner.Start(Input,Scheduler,()=>TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(Clock.GetUtcNow()));
        public async ValueTask DisposeAsync(){await Owner.DisposeAsync();Scheduler.Dispose();}
    }

    [Fact]
    public async Task Pinned_cash_check_joins_accounting_before_reading_balances_and_only_once_per_frame()
    {
        await using var f=new Fixture(schedule:false,four:true);var grant=Pin(f);var joined=0;
        f.ObservedCash=50001;
        f.Owner.Start(f.Input,f.Scheduler,()=>new(2026,11,4),grant,_=>
        {
            Assert.DoesNotContain(f.Financial.ReceivedCalls(),x=>x.GetMethodInfo().Name=="GetAccountBalancesAsync");
            joined++;f.ObservedCash=f.Broker.Snapshot().CashBalance;return Task.CompletedTask;
        });
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root)){await f.Owner.RefreshAsync(default);await f.Owner.RefreshAsync(default);}
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(1,joined);Assert.Equal(1,f.Owner.StandingGrantValidations);Assert.Empty(f.Commits);
    }

    [Fact]
    public async Task Pinned_cash_check_still_rejects_unreconciled_cash_after_accounting()
    {
        var f=new Fixture(schedule:false,four:true);var grant=Pin(f);f.ObservedCash=50001;
        f.Owner.Start(f.Input,f.Scheduler,()=>new(2026,11,4),grant,_=>Task.CompletedTask);
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))Assert.Contains("AUTHORITY_CASH_MISMATCH",(await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.RefreshAsync(default))).Message);
        root.CompleteAfterDurableEffectsRegistered();Assert.Empty(f.Commits);
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.DisposeAsync().AsTask());f.Scheduler.Dispose();
    }

    [Fact]
    public async Task Standing_authority_requires_its_accounting_owner()
    {
        await using var f=new Fixture(schedule:false,four:true);
        Assert.Throws<InvalidOperationException>(()=>f.Owner.Start(f.Input,f.Scheduler,()=>new(2026,11,4),Pin(f)));
        Assert.Empty(f.Scheduler.RegisteredOwners);
    }

    [Fact]
    public async Task Pinned_session_grant_is_checked_after_five_minutes_without_reconfiguring_its_reserved_authority()
    {
        await using var f=new Fixture(schedule:false,four:true);
        var grant=Pin(f);
        f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddMinutes(6));
        f.Broker.CommitBacktestingAccountRefresh(f.BrokerClock);
        f.Owner.Start(f.Input,f.Scheduler,()=>new(2026,11,4),grant,_=>Task.CompletedTask);
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root)) { await f.Owner.RefreshAsync(default);await f.Owner.RefreshAsync(default); }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(1,f.Owner.StandingGrantValidations);Assert.Equal(0,f.Owner.Renewals);
        Assert.Empty(f.Commits);
        Assert.DoesNotContain(f.Financial.ReceivedCalls(),x => x.GetMethodInfo().Name is "ConfigureAsync" or "PrepareFinancialAuthorityAsync");
    }

    [Theory][InlineData("epoch")][InlineData("expiry")][InlineData("deployment")]
    public async Task Pinned_session_authority_changes_fail_without_reconfiguration(string fault)
    {
        var f=new Fixture(schedule:false,four:true);var grant=Pin(f);
        f.Owner.Start(f.Input,f.Scheduler,()=>new(2026,11,4),grant,_=>Task.CompletedTask);
        f.Book=fault switch {
            "epoch" => f.Book with { AuthorityEpoch=2 },
            "expiry" => f.Book with { Funds=[f.Book.Funds[0] with { Reference=f.Book.Funds[0].Reference with { ValidUntilUtc=f.Clock.GetUtcNow().UtcDateTime.AddMinutes(5) } }] },
            _ => f.Book with { Funds=[f.Book.Funds[0] with { Deployments=f.Book.Funds[0].Deployments[..3] }] }
        };
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.RefreshAsync(default));
        root.CompleteAfterDurableEffectsRegistered();Assert.Empty(f.Commits);
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.DisposeAsync().AsTask());f.Scheduler.Dispose();
    }

    static EsDailyExecutionGrant Pin(Fixture f)
    {
        var reference=new FinancialAuthorityReference { AuthorityEpoch=1,SourceWatermark="pinned-sources",ValuationWatermark="pinned-cash",
            ValidUntilUtc=f.Clock.GetUtcNow().UtcDateTime.AddHours(8) };
        var authorities=f.Input.Baseline.Assignments.Select(x => reference with { DeploymentKey=x.TradeStrategyFamily!.CatalogDeployment! }).ToArray();
        f.Book=f.Book with { AuthorityEpoch=1,SourceWatermark=reference.SourceWatermark,ValuationWatermark=reference.ValuationWatermark,
            Funds=[f.Book.Funds[0] with { CanSpend=true,Reference=reference,Deployments=authorities.Select(x => new FinancialDeploymentAuthority(x,[],1000)).ToArray() }] };
        return new() { CommittedEventId=42,PortfolioId=101,FundId=701,BookId=201,AccountAlias=f.Book.ExecutionAccountReference,
            AuthorityEpoch=1,DeploymentAuthorities=authorities,ValidUntilUtc=reference.ValidUntilUtc };
    }

    [Fact]
    public async Task Expired_five_minute_authority_is_revalidated_and_committed_without_funding_or_ttl_extension()
    {
        await using var f=new Fixture(schedule:false);var oldExpiry=f.Book.Funds[0].Reference.ValidUntilUtc;
        var cash=f.Broker.Snapshot().CashBalance;var hash=f.Broker.LedgerHash;
        Assert.Empty(f.Financial.ReceivedCalls());Assert.Empty(f.Scheduler.RegisteredOwners);
        f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddMinutes(6));f.Start();
        Assert.Contains(ReplayFinancialAuthorityMaintenance.Owner,f.Scheduler.RegisteredOwners);
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))
        {
            Assert.True(oldExpiry<f.Clock.GetUtcNow().UtcDateTime);
            await f.Owner.RefreshAsync(default);await f.Owner.RefreshAsync(default);
            var request=Assert.Single(f.Commits);
            Assert.Equal(oldExpiry.AddMinutes(6),f.Book.Funds[0].Reference.ValidUntilUtc);
            Assert.Equal(5,request.ExpectedFinancialRevision);Assert.Equal(6,f.Owner.LastRenewal!.FinancialRevision);
            Assert.Equal(root.FrameId,MessageOrigins.Get(request)!.ReplayFrameId);
            Assert.Equal(f.Clock.GetUtcNow().UtcDateTime,request.RequestedAtUtc);
            Assert.Equal(1,f.Owner.Renewals);
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(cash,f.Broker.Snapshot().CashBalance);Assert.Equal(hash,f.Broker.LedgerHash);
        Assert.DoesNotContain(f.Financial.ReceivedCalls(),call=>call.GetMethodInfo().Name.Contains("PostFund",StringComparison.Ordinal));
    }

    [Fact]
    public async Task Renewal_after_actual_broker_roundtrip_validates_changed_cash_without_regranting_initial_capital()
    {
        await using var f=new Fixture();var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))
        {
            var account=f.Input.Baseline.Ledger.Book!.ExecutionAccountReference;
            FrameworkOrderRequest Order(bool close)=>new(account,close?"controlled-close":"controlled-open",Guid.NewGuid(),Guid.NewGuid(),
                FrameworkOrderShape.FuturesOutright,close,[new(Guid.NewGuid(),"ES20261218",close?-1:1,null,null,null,50)],
                close?-6009.75m:6002.25m,close?-6009.75m:6002.25m,close?-6009.75m:6002.25m,.25m,f.Clock.GetUtcNow().UtcDateTime.AddMinutes(1),"controlled approval","controlled reference",26001,0);
            EmulatorQuote Quote(decimal bid,decimal ask,long sequence)=>new("ES20261218",bid,ask,1,1,f.Clock.GetUtcNow().UtcDateTime,1,sequence,
                f.Clock.ClockDomainId+"/Databento/GLBX.MDP3/1/10252/controlled-renewal-test");
            Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch,f.Broker.Place(Order(false)).Outcome);
            Assert.Equal(1,f.Broker.PublishQuote(Quote(6002,6002.25m,1)));
            Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch,f.Broker.Place(Order(true)).Outcome);
            Assert.Equal(1,f.Broker.PublishQuote(Quote(6009.75m,6010,2)));
            Assert.Equal(50373,f.Broker.Snapshot().CashBalance);Assert.Empty(f.Broker.Snapshot().Positions);
            f.ObservedCash=50373;var hash=f.Broker.LedgerHash;
            await f.Owner.RefreshAsync(default);
            Assert.Single(f.Commits);Assert.Equal(LedgerConfigurationAction.RefreshAuthority,f.Commits[0].Body.Action);
            Assert.Equal(hash,f.Broker.LedgerHash);Assert.Equal(50373,f.Broker.Snapshot().CashBalance);
            Assert.DoesNotContain(f.Financial.ReceivedCalls(),call=>call.GetMethodInfo().Name.Contains("PostFund",StringComparison.Ordinal));
        }
        root.CompleteAfterDurableEffectsRegistered();
    }

    [Fact]
    public async Task Actual_logical_schedule_executes_before_frame_completion_and_disposal_retires_it()
    {
        var f=new Fixture();f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddMinutes(1));
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))await f.Scheduler.DispatchDueAsync(root,default);
        root.CompleteAfterDurableEffectsRegistered();Assert.Single(f.Commits);
        await f.DisposeAsync();Assert.DoesNotContain(ReplayFinancialAuthorityMaintenance.Owner,f.Scheduler.RegisteredOwners);
    }

    [Theory]
    [InlineData("cash")][InlineData("stale")][InlineData("expired")][InlineData("disabled")][InlineData("missing-broker")]
    public async Task Unqualified_current_sources_fail_closed_without_configure_or_funding(string fault)
    {
        var f=new Fixture();f.Fault=fault;f.Store.Missing=fault=="missing-broker";var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.RefreshAsync(default));
        root.CompleteAfterDurableEffectsRegistered();Assert.Empty(f.Commits);Assert.Equal(50000,f.Broker.Snapshot().CashBalance);
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Owner.DisposeAsync().AsTask());f.Scheduler.Dispose();
        // Explicitly observed failure remains a failure; no successful renewal is claimed.
    }
    [Fact]
    public async Task Disposal_cancels_and_joins_inflight_source_preparation_without_a_commit()
    {
        var f=new Fixture();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<ServiceResult<FinancialRead<FinancialAuthorityDraft>>> Block(CancellationToken token)
        { entered.SetResult();await Task.Delay(Timeout.Infinite,token);throw new InvalidOperationException("Unreachable"); }
        f.Financial.PrepareFinancialAuthorityAsync(Arg.Any<FinancialReadScope>(),Arg.Any<PrepareFinancialAuthorityRequest>(),Arg.Any<CancellationToken>())
            .Returns(call=>Block(call.Arg<CancellationToken>()));
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))
        {
            var refresh=f.Owner.RefreshAsync(default);await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await f.Owner.DisposeAsync();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>refresh);
        }
        root.CompleteAfterDurableEffectsRegistered();Assert.Empty(f.Commits);
        Assert.DoesNotContain(ReplayFinancialAuthorityMaintenance.Owner,f.Scheduler.RegisteredOwners);f.Scheduler.Dispose();
    }

    [Theory]
    [InlineData(22,30,4)][InlineData(23,6,5)]
    public async Task Closed_gap_and_new_Globex_session_use_actual_operational_date_and_current_sources(int hour,int minute,int expectedDay)
    {
        await using var f=new Fixture(schedule:false);
        f.Clock.AdvanceClockTo(new(2026,11,4,hour,minute,0,TimeSpan.Zero));f.Start();
        var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
        using(f.Registry.EnterRoot(root))await f.Owner.RefreshAsync(default);
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(new DateOnly(2026,11,expectedDay),f.Owner.LastRenewal!.ValueDate);
        Assert.Equal(f.Clock.GetUtcNow().UtcDateTime.AddMinutes(5),f.Owner.LastRenewal.ValidUntilUtc);
        Assert.Equal(50000,f.Broker.Snapshot().CashBalance);Assert.Single(f.Commits);
    }

}
