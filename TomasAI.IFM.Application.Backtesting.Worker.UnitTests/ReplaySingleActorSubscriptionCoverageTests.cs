using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplaySingleActorSubscriptionCoverageTests
{
    static readonly DateTimeOffset At=new(2026,11,4,14,33,0,TimeSpan.Zero);
    static (ReplayNativeSessionCoverage Native,EsDailySingleActorEvidence Proof,ResultTradeFact Trade) Fixture()
    {
        var run=Guid.NewGuid();var open=Guid.NewGuid();var close=Guid.NewGuid();
        BrokerRecoveredSubmission Order(Guid operation,bool closing) => new(new("Replay",BrokerEnvironment.Emulator,operation.ToString(),operation,
            Guid.NewGuid(),BrokerOrderShape.FuturesOutright,closing,[],0,0,0,.25m,At.AddMinutes(2).UtcDateTime,"test","test",0,0),null,1,1,true,false);
        var orders=new[] { Order(open,false),Order(close,true) };
        var grant=new EsDailyExecutionGrant { GrantId=Guid.NewGuid(),CommittedEventId=42,ExactContract="ES20261218",Lane="Emulator/Replay/ES/Daily",AccountAlias="Replay" };
        var sources=orders.Select((x,i) => new EsDailyTradeExecutionChangedEvent { EventId=43+i,Transition=EsDailyExecutionTransition.Accepted,
            IntentId=x.Request.OperationId,BrokerOrderId=x.Request.BrokerOrderId }).ToArray();
        var proof=new EsDailySingleActorEvidence(grant,new(run,new(2026,11,4),grant.ExactContract,"controlled"),default!,sources,
            new("Replay",1,1,4,4,new("Replay","USD",50373,50373,true,true,1,At.AddMinutes(1).UtcDateTime,[]),orders,[],[],[]),[],"NormalExit",true);
        ResultFillFact Fill(Guid id,int quantity,DateTimeOffset time) => new(Guid.NewGuid(),id,Guid.NewGuid(),Guid.NewGuid(),id.ToString(),grant.ExactContract,quantity,quantity>0?6002.25m:6009.75m,1,time);
        var trade=new ResultTradeFact("actual-position","actual-trade",open,"MorningBull",grant.ExactContract,50,Guid.NewGuid(),Guid.NewGuid(),"controlled",new(2026,11,4),
            [Fill(open,1,At)],[Fill(close,-1,At.AddMinutes(1))]) { ExecutionContext=new() { ExitReason="NormalExit",Evidence=new Dictionary<string,string> { ["submissionRoute"]="SingleActor" } } };
        return(new(run,1,Guid.NewGuid(),grant.ExactContract,At.AddMinutes(-8),At.AddMinutes(5),100,new('a',64),true),proof,trade);
    }

    [Fact]
    public void Verified_execution_can_be_covered_by_its_actual_native_session_without_inventing_legacy_lease_owners()
    {
        var f=Fixture();var audit=ReplaySingleActorSubscriptionCoverage.Capture(f.Native,f.Proof,[f.Trade],1,1);
        Assert.True(audit.Reconciled);Assert.Equal("SingleActorNativeSession.v1",audit.Route);
        Assert.Equal(1,audit.ActualOpeningOrders);Assert.Equal(1,audit.ActualClosingOrders);
        Assert.Equal(new long[]{43,44},audit.OriginalActorSourceEventIds);
        Assert.Equal(f.Trade.OpeningWorkflowId,Assert.Single(audit.OpeningWorkflowIds));
    }

    [Theory][InlineData("foreign-run")][InlineData("foreign-contract")][InlineData("incomplete-native")]
    [InlineData("unretired")][InlineData("working-order")][InlineData("missing-source")][InlineData("missing-close")][InlineData("late-fill")]
    public void Flat_totals_cannot_hide_missing_native_or_original_execution_coverage(string fault)
    {
        var f=Fixture();var native=f.Native;var proof=f.Proof;var trade=f.Trade;
        if(fault=="foreign-run")native=native with { RunId=Guid.NewGuid() };
        if(fault=="foreign-contract")native=native with { Contract="ES20270319" };
        if(fault=="incomplete-native")native=native with { Completed=false };
        if(fault=="unretired")proof=proof with { Retired=false };
        if(fault=="working-order")proof=proof with { Broker=proof.Broker with { Orders=[proof.Broker.Orders[0],proof.Broker.Orders[1] with { Filled=false }] } };
        if(fault=="missing-source")proof=proof with { Sources=proof.Sources[..1] };
        if(fault=="missing-close")trade=trade with { ClosingFills=[] };
        if(fault=="late-fill")trade=trade with { ClosingFills=[trade.ClosingFills[0] with { FilledAtUtc=native.EndExclusiveUtc }] };
        Assert.False(ReplaySingleActorSubscriptionCoverage.Capture(native,proof,[trade],1,1).Reconciled);
    }
}
