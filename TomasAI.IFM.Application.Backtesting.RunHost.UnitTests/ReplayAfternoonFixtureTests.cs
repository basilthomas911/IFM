using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayAfternoonFixtureTests
{
    [Theory]
    [InlineData(ReplaySingleActorQualification.AfternoonBullFadeProfit,true,true,false)]
    [InlineData(ReplaySingleActorQualification.AfternoonBullFadeLoss,true,false,false)]
    [InlineData(ReplaySingleActorQualification.AfternoonBearExtensionProfit,false,true,false)]
    [InlineData(ReplaySingleActorQualification.AfternoonBearExtensionLoss,false,false,false)]
    [InlineData(ReplaySingleActorQualification.AfternoonBullFadeProfitQualified,true,true,true)]
    [InlineData(ReplaySingleActorQualification.AfternoonBullFadeLossQualified,true,false,true)]
    [InlineData(ReplaySingleActorQualification.AfternoonBearExtensionProfitQualified,false,true,true)]
    [InlineData(ReplaySingleActorQualification.AfternoonBearExtensionLossQualified,false,false,true)]
    public void Native_afternoon_fixture_reaches_its_real_policy_and_normal_target_or_stop(string name,bool bull,bool profit,bool full)
    {
        var start=new DateTime(2026,11,4,18,full?0:25,0,DateTimeKind.Utc);var date=DateOnly.FromDateTime(start);
        long Ns(DateTime time)=>(time-DateTime.UnixEpoch).Ticks*100;
        var epoch=Guid.NewGuid();
        var dates=Enumerable.Range(-5,5).Select(date.AddDays).ToArray();
        var history=dates.Select(day=>new EsDailyHistorySession { Date=day,Eligible=true,CompletionEventId=Guid.NewGuid(),
            CompletedThroughNs=Ns(day.ToDateTime(new(21,0),DateTimeKind.Utc)),Waves=[new(bull?EsDailyHistoryClock.Bull:EsDailyHistoryClock.Bear,bull?1:-1,1,2,bull,true)] }).ToArray();
        var state=new EsDailySessionDefinition { Id=new(Guid.NewGuid(),date,"ES20261218","RawWithInitialBarCalibration.v1"),
            Activation=new() { SourceEpoch=epoch,RthOpenUtc=date.ToDateTime(new(14,30),DateTimeKind.Utc),
                FlattenUtc=date.ToDateTime(new(20,55),DateTimeKind.Utc),MorningBear=new(),
                History=new(new(Guid.NewGuid(),"RawWithInitialBarCalibration.v1"),0,full?history:[],[]),PriorEligibleSessions=full?dates:[],Guard=new() } };
        var knots=bull ? new Dictionary<int,decimal> { [300]=6000,[360]=5985,[420]=6000,[480]=6010.25m,[540]=profit?6005:6020.25m }
            : new Dictionary<int,decimal> { [300]=6000,[360]=5985,[420]=5982,[450]=5979,[460]=5976,[470]=5973,[480]=5969.75m,[540]=profit?5962.25m:5984.75m };
        var detector=new EsDailyOriginalAsymmetricDetector();decimal held=6000;var direction=1;
        if(full)knots=knots.ToDictionary(x=>x.Key+1500,x=>x.Value);
        EsDailyPositionMonitoring? monitoring=null;EsDailyEntryDecision? decision=null;
        for(var second=1;second<(full?2100:600);second++)
        {
            var at=start.AddSeconds(second);decimal price;
            if(knots.TryGetValue(second,out var next)) { if(next!=held) direction=next>held?1:-1;held=next;price=held; }
            else price=held-direction*.25m*((second/15+second/60)%2);
            var indicators=new EsDailyIndicatorEvidence { EmaEventId=Guid.NewGuid(),AtrEventId=Guid.NewGuid(),
                BarEndNs=Ns(start),PublishedNs=Ns(start),Ema20=bull?6000:6002,Ema50=bull?5990:6010,Ema200=bull?5980:6020,Atr14=2.5 };
            state=EsDailySessionCalculation.Observe(state,new(second,Ns(at),price,10,indicators),detector);
            if(monitoring is not null && monitoring.ExitReason is null)
                monitoring=EsDailyMonitoring.Observe(monitoring,new(epoch,"ES20261218",date,second,Ns(at),price,10));
            if(decision is null && state.Decisions.FirstOrDefault(x=>x.Accepted) is {} accepted)
            {
                decision=accepted;Assert.Equal(full?1980:480,second);Assert.Equal(ReplaySingleActorQualification.ExpectedPolicy(name),accepted.Policy);
                if(full)
                {
                    Assert.True(accepted.Pressure.Qualified);Assert.True(accepted.Pressure.HistoryQualified);
                    Assert.Equal(1800,accepted.Pressure.CoverageSeconds);Assert.Equal(1,accepted.Pressure.Activity);
                    Assert.Equal(bull?"BaselineOutsideFailureState":"BaselinePressureCompatible",accepted.Reason);
                }
                var evidence=new EsDailyEntryEvidence { Decision=accepted,SourceEpoch=epoch,SessionId=state.Id,
                    EntryWindowEndUtc=date.ToDateTime(new(20,bull?0:45),DateTimeKind.Utc),FlattenAtUtc=state.Activation.FlattenUtc };
                monitoring=EsDailyMonitoring.Start(evidence,Guid.NewGuid(),price,Ns(at)+20_001_000,second+1,accepted.TrailDistance,true,evidence.FlattenAtUtc,1);
            }
        }
        Assert.NotNull(decision);Assert.NotNull(monitoring);
        Assert.Equal(profit?"PLAN.ES_DAILY.PRICE_TARGET":"PLAN.ES_DAILY.TRAILING_STOP",monitoring.ExitReason);
        Assert.True(ReplaySingleActorQualification.MatchesOutcome(name,profit?1:-1,monitoring.ExitReason));
        Assert.False(ReplaySingleActorQualification.MatchesOutcome(name,profit?-1:1,monitoring.ExitReason));
        Assert.False(ReplaySingleActorQualification.MatchesOutcome(name,profit?1:-1,"PLAN.ES_DAILY.SESSION_FLATTEN"));
    }
}
