using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using System.Collections.Immutable;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplaySingleActorPreparationTests
{
    [Theory]
    [InlineData(6015,false)]
    [InlineData(6015.25,true)]
    public void Morning_bear_fixture_establishes_a_real_native_downward_dc_before_its_crossing(decimal high,bool expectedDc)
    {
        var detector=new TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model.EsDailyOriginalAsymmetricDetector();
        var date=new DateOnly(2026,11,4);var start=new DateTime(2026,11,4,14,25,1,DateTimeKind.Utc);
        var native=detector.Advance("ES20261218",date,start,6000,15,null);
        native=detector.Advance("ES20261218",date,start.AddMinutes(6),(double)high,15,native)??native;
        native=detector.Advance("ES20261218",date,start.AddMinutes(7),6000,15,native)??native;
        Assert.Equal(expectedDc,native is { IntrinsicTimeMode:TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeModeType.TrendDirectionChanged,
            IntrinsicTimeTrend:TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeTrendType.DownTrend });
        if(expectedDc)
        {
            native=detector.Advance("ES20261218",date,start.AddMinutes(8),5992.5,15,native)??native;
            native=detector.Advance("ES20261218",date,start.AddMinutes(9),5984.5,15,native)??native;
            Assert.Equal(TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeModeType.TrendOvershootExtended,native!.IntrinsicTimeMode);
        }
    }
    [Theory]
    [InlineData(50000,25000,1,5,2500,true)]
    [InlineData(49999,25000,1,5,2500,false)]
    [InlineData(50000,25000,1,2,2500,false)]
    [InlineData(50000,25000,1,5,1000,false)]
    [InlineData(50000,25000,2,5,2500,false)]
    public void Morning_bear_qualification_requires_explicit_twice_margin_funding_and_revised_loss_budget(
        decimal capital,decimal margin,int contracts,decimal percent,decimal budget,bool valid)
    {
        var fraction=percent/100m;
        if(valid) ReplayMorningBearQualification.ValidateFunding(capital,margin,contracts,fraction,budget);
        else Assert.Throws<System.IO.InvalidDataException>(()=>ReplayMorningBearQualification.ValidateFunding(capital,margin,contracts,fraction,budget));
    }
    [Theory]
    [InlineData("MorningBullProfit.SingleActor.v1",398,"PLAN.ES_DAILY.NATIVE_EXTENSION",true)]
    [InlineData("MorningBullLoss.SingleActor.v1",-502,"PLAN.ES_DAILY.TRAILING_STOP",true)]
    [InlineData("MorningBearProfit.SingleActor.v1",398,"PLAN.ES_DAILY.NATIVE_EXTENSION",true)]
    [InlineData("MorningBearLoss.SingleActor.v1",-2002,"PLAN.ES_DAILY.TRAILING_DRAWDOWN",true)]
    [InlineData("MorningBearLoss.SingleActor.v1",-2002,"PLAN.ES_DAILY.NATIVE_EXTENSION",false)]
    [InlineData("MorningBearProfit.SingleActor.v1",-502,"PLAN.ES_DAILY.TRAILING_DRAWDOWN",false)]
    [InlineData("MorningBullProfit.SingleActor.v1",-502,"PLAN.ES_DAILY.TRAILING_STOP",false)]
    [InlineData("MorningBullLoss.SingleActor.v1",398,"PLAN.ES_DAILY.NATIVE_EXTENSION",false)]
    [InlineData("MorningBullLoss.SingleActor.v1",0,"PLAN.ES_DAILY.TRAILING_STOP",false)]
    [InlineData("MorningBullLoss.SingleActor.v1",-502,"PLAN.ES_DAILY.SESSION_FLATTEN",false)]
    [InlineData("MorningBullLoss.SingleActor.v1",-502,"ENTRY.PROTECTION.LATE_FILL",false)]
    [InlineData("Unknown",-502,"PLAN.ES_DAILY.TRAILING_STOP",false)]
    public void Completion_requires_the_named_outcome_and_normal_exit(string name,int net,string exit,bool expected)
        => Assert.Equal(expected,ReplaySingleActorQualification.MatchesOutcome(name,net,exit));
    [Theory]
    [InlineData("MorningBullProfit.SingleActor.v1",true)]
    [InlineData("MorningBullLoss.SingleActor.v1",true)]
    [InlineData("MorningBearProfit.SingleActor.v1",true)]
    [InlineData("MorningBullLoss.SingleActor.v2",false)]
    [InlineData(null,false)]
    public void Only_explicit_profit_and_loss_cases_use_single_actor_preparation(string? name,bool expected)
        => Assert.Equal(expected,ReplaySingleActorQualification.IsSupported(name));
    [Theory]
    [InlineData("MorningBullProfit.SingleActor.v1","ES.Daily.MorningBull.GuardedEntry.v1")]
    [InlineData("MorningBullLoss.SingleActor.v1","ES.Daily.MorningBull.GuardedEntry.v1")]
    [InlineData("MorningBearProfit.SingleActor.v1","ES.Daily.MorningBear.ATR10.Drawdown2000.v1")]
    [InlineData("Unknown",null)]
    public void Named_case_pins_its_actual_published_policy(string name,string? policy)
        => Assert.Equal(policy,ReplaySingleActorQualification.ExpectedPolicy(name));
    [Fact]
    public async Task Replay_fill_accounting_requires_the_committed_financial_api_instead_of_direct_store_posting()
    {
        var clock=new ReplayTimeProvider(new(2026,11,4,14,25,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        var coverage=new TomasAI.IFM.Application.TradeBroker.Contracts.BrokerSubmissionRecovery("Replay",1,1,1,0,
            new("Replay","USD",50000,50000,true,true,1,clock.GetUtcNow().UtcDateTime,[]),[],[],[],[]);
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>new EsDailyFillAccounting(null!,null!,clock)
            .ReconcileAsync(new() { AccountAlias="Replay" },coverage,default));
        Assert.Equal("BACKTEST.FINANCIAL.COMMITTED_POSTING_API_REQUIRED",error.Message);
    }

    [Theory][InlineData("CME")][InlineData("XCME")]
    public void Standing_envelope_uses_the_exact_published_product_scope_for_all_four_policies(string exchange)
    {
        var underlying=FinancialScopeKeys.Underlying("ES",exchange,"USD");
        var prepared=Enum.GetValues<EsDailyStrategyKind>().Select(kind => {
            var catalog=EsDailyExecutionCatalog.Create(kind,42,exchange,new EsDailyStopRiskPolicy(1,.02m,2,2));
            var key=EsDailyPolicyIds.ExecutionDeployment(kind);
            var limits=ImmutableArray.Create(new CapacityLimit(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(701),
                CapacityMeasure.GrossNotional,CapacityUnit.Usd,500000,true),
                new CapacityLimit(CapacityScopeKind.Underlying,underlying,CapacityMeasure.Delta,CapacityUnit.NormalizedDelta,50,true));
            var authority=new RiskSizingAuthority(101,701,key,underlying,50000,50000,1000,limits,[],DateTime.UnixEpoch,DateTime.UnixEpoch.AddDays(1),"Emulator");
            return new EsDailyPublishedPortfolioRiskPolicy(Enum.Parse<EsDailyExecutionPolicy>(kind.ToString()),123,catalog.Risk.Serialize(),catalog.Risk.Hash(),authority,new());
        }).ToArray();
        var envelope=EsDailyPaperRoute.Envelope(prepared);
        Assert.Equal(underlying,Assert.Single(envelope.Exposures,x => x.ScopeKind==CapacityScopeKind.Underlying).ScopeKey);
        Assert.Equal(50,Assert.Single(envelope.Exposures,x => x.ScopeKind==CapacityScopeKind.Underlying).Amount);
        var mixed=prepared.ToArray();mixed[0]=mixed[0] with { SizingAuthority=mixed[0].SizingAuthority with { UnderlyingId="U1:ES|FOREIGN|USD" } };
        Assert.Throws<InvalidOperationException>(() => { _=EsDailyPaperRoute.Envelope(mixed); });
    }

    [Theory][InlineData(22998,50000)][InlineData(20998,48000)][InlineData(30000,50000)]
    public void Granted_sizing_restores_its_own_reserved_funding_without_spending_another_hold_or_raising_the_original_cash_cap(decimal free,decimal expected)
    {
        var snapshot=new FinancialAuthorityPreparationSnapshot(new() { PortfolioId=101,BookId=201 },10,2,"Active",
            new Dictionary<int,decimal> { [701]=free,[702]=123 });
        var grant=new EsDailyExecutionGrant { PortfolioId=101,FundId=701,BookId=201,AuthorityEpoch=2,GrantRevision=10,AvailableCash=50000,
            Envelope=new() { MarginFunding=25000,FeeReserve=2,VariationReserve=2000 } };
        var sized=EsDailyExecutionStage.WithinStandingGrant(snapshot,grant);
        Assert.Equal(expected,sized.AvailableCash[701]);
        Assert.Equal(123,sized.AvailableCash[702]);
        Assert.Equal(free,snapshot.AvailableCash[701]);
        foreach(var other in new[] { grant with { PortfolioId=102 },grant with { FundId=703 },grant with { BookId=202 },
            grant with { AuthorityEpoch=3 },grant with { GrantRevision=11 } })
            Assert.Throws<InvalidOperationException>(() => EsDailyExecutionStage.WithinStandingGrant(snapshot,other));
    }

    [Fact]
    public void Preparation_gate_holds_only_the_run_owned_first_assignment()
    {
        var run=Guid.NewGuid();
        var gate=new ReplaySingleActorActivationGate(run);
        var first=new EsDailyDeploymentDefinition(new(Guid.NewGuid()),1,
            new() { Portfolio=new() { ParameterSetId=run,Version=1 } },
            new() { Phase=EsDailyDeploymentPhase.Assigned },[]);
        Assert.True(gate.DeferActivation(first));
        Assert.False(gate.DeferActivation(first with { Request=first.Request with { Portfolio=first.Request.Portfolio with { Version=2 } } }));
        Assert.False(gate.DeferActivation(first with { Request=first.Request with { Portfolio=first.Request.Portfolio with { ParameterSetId=Guid.NewGuid() } } }));
        Assert.False(gate.DeferActivation(first with { Receipt=first.Receipt with { Phase=EsDailyDeploymentPhase.Activated } }));
    }

    [Fact]
    public void Replay_binding_rejects_a_physical_or_differently_bound_business_clock()
    {
        var clock=new ReplayTimeProvider(new(2026,11,4,14,25,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        var scheduler=Substitute.For<IReplayBusinessScheduler>();
        scheduler.BusinessClock.Returns(clock);
        Assert.Throws<InvalidOperationException>(() => new EsDailyReplayExecutionBinding(TimeProvider.System,scheduler,"Replay",101,701));
        var other=new ReplayTimeProvider(clock.GetUtcNow(),new(Guid.NewGuid(),1));
        Assert.Throws<InvalidOperationException>(() => new EsDailyReplayExecutionBinding(other,scheduler,"Replay",101,701));
        var binding=new EsDailyReplayExecutionBinding(clock,scheduler,"Replay",101,701);
        var plan=new EsDailyExecutionPlan("Replay",101,701,clock.Identity.RunId,1,new('a',64),123,new(2026,11,4),
            "ES20261218",[],Guid.NewGuid(),Guid.NewGuid(),1,"Replay") { Automatic=true,ExpectedAssignmentRevision=1 };
        Assert.Throws<InvalidOperationException>(() => binding.Bind(plan with { SetId=Guid.NewGuid() }));
        binding.Bind(plan);
        Assert.Same(plan,binding.Plan);
        Assert.Throws<InvalidOperationException>(() => binding.Bind(plan));
    }

    [Fact]
    public async Task Replay_session_cannot_start_without_its_business_scheduler()
    {
        var clock=new ReplayTimeProvider(new(2026,11,4,14,25,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        var error=await Assert.ThrowsAsync<InvalidOperationException>(() => EsDailyExecutionSession.StartAsync(
            profile:null!,grant:null!,attempt:Guid.NewGuid(),context:null!,bootstrap:null!,broker:null!,identifiers:null!,
            evaluator:null!,logger:null!,store:null!,recovery:null!,connection:null!,publishCommitted:(_,_)=>Task.CompletedTask,
            token:default,businessClock:clock));
        Assert.Equal("BACKTEST.EXECUTION.SCHEDULER_NOT_BOUND",error.Message);
    }
}
