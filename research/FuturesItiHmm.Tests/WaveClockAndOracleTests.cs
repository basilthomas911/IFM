using TomasAI.IFM.Research.FuturesItiHmm.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class WaveClockAndOracleTests
{
    const long Start=1_800_000_000_000_000_000;
    const string Contract="ES20261218";
    static readonly DateOnly Date=new(2026,11,27);
    static DailyItiAtrThreshold Atr(double d=2)=>new(Contract,d,QualifiedIndicators.Utc(Start),QualifiedIndicators.Utc(Start),1);
    internal static FuturesItiSignalV2ReadModel Dc(int sign,decimal price=100,decimal threshold=2)
    {
        var atr=Atr((double)threshold);
        ResearchDetector.Advance(Contract,Date,Start,price+threshold,atr,null,out var state);
        if(sign>0){ResearchDetector.Advance(Contract,Date,Start,price-threshold,atr,state,out var down);state=down;}
        ResearchDetector.Advance(Contract,Date,Start,price,atr,state,out var dc);return dc;
    }
    static IndicatorSnapshot Indicators(decimal change=0)=>new(2,101,100,99,new(29,25,10,30,change),Start,Start,Start);
    static ReplayEvent Event(FuturesItiSignalV2ReadModel dc,long row=1,long ns=Start)=>new("hash:"+row,"s","s",ns,(decimal)dc.IntrinsicPrice,
        ResearchDetector.Canonical(dc.IntrinsicTimeMode)!.Value,dc.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1,
        [dc.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1,.3,0,.4,.5,.5,0],Enumerable.Repeat(true,7).ToArray(),0,null,false,null,null,
        Indicators(),new(dc.IntrinsicTimeGroupId,(int)dc.IntrinsicTimeMode,dc.TrendPrice,dc.TrendExtreme,dc.TrendReversal,dc.Threshold,dc.BandLevel,dc.BandSize,dc.BandAnchorPrice,dc.DailyAtr),null,null);
    static ReplayTick Tick(long row,decimal price,long ns)=>new(ns,ns,row,price,1,1,1,0,84,row);
    static DynamicClock Clock()=>new(WaveRevisionTests.Model(),new double[7],Enumerable.Repeat(1.0,7).ToArray(),[.3,.4,.3]);
    [Theory] [InlineData(1,98,100)] [InlineData(-1,100,102)]
    public void OracleInitialTriggersMatchNativeEnrich(int sign,double down,double up)
    {var dc=Dc(sign);Assert.Equal(down,dc.DownTrendTrigger);Assert.Equal(up,dc.UpTrendTrigger);}
    [Fact] public void PriceOnlyTickHoldsAlphaButUpdatesCurrentInputsAgeAndGeometry()
    {
        var dc=Dc(1);var e=Event(dc);var wave=new ResearchEpisode(Contract,e.Id,1,100,2,Start,Start+60_000_000_000,Atr());wave.Advance(Start,100);
        var clock=Clock();var a=clock.Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators(),dc,e,e,wave),Start)!;
        wave.Advance(Start+100_000_000,100.25m);
        var frame=ReplayFrame.Create(Tick(2,100.25m,Start+100_000_000),Indicators(.1m),dc,e,null,wave);
        var b=clock.Observe(frame,Start)!;
        Assert.Equal(a.Alpha,b.Alpha);Assert.Equal(1,clock.Count);Assert.True(a.Dc);Assert.False(b.Dc);Assert.False(b.Native);
        Assert.Equal(.1,b.EventAge,12);Assert.Equal(.001,b.Raw[2],12);Assert.Equal(0,b.LastEmission[2]);Assert.NotEqual(a.Geometry[1],b.Geometry[1]);
        Assert.Throws<InvalidDataException>(()=>clock.Observe(frame with{AcceptedEvent=e},Start));
        // Eventual label/censoring is absent from the feature calculation.
        Assert.Equal(b.Features(HeadFamily.GHMM),clock.Observe(frame with{ClosedWave=new(Guid.NewGuid(),"s",1,Start,Start,null,"Gap","x",null)},Start)!.Features(HeadFamily.GHMM));
    }
    [Fact] public void SameTickOldTerminalAndNewDcKeepNewAnchorAndAdvanceExactlyOnce()
    {
        var up=Dc(1);var oldEvent=Event(up);var old=new ResearchEpisode(Contract,oldEvent.Id,1,100,2,Start,Start+60_000_000_000,Atr());old.Advance(Start,100);
        var clock=Clock();clock.Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators(),up,oldEvent,oldEvent,old),Start);
        var ns=Start+1_000_000_000;Assert.True(ResearchDetector.Advance(Contract,Date,ns,98,Atr(),up,out var down));
        old.Advance(ns,98,down.IntrinsicTimeMode,-1,down.BandLevel);Assert.NotNull(old.Resolution);
        var nextEvent=Event(down,2,ns);var next=new ResearchEpisode(Contract,nextEvent.Id,-1,98,2,ns,Start+60_000_000_000,Atr());next.Advance(ns,98);
        var closed=new ReplayWave(old.Id,"s",1,Start,ns,0,"StopFirst",old.DcSourceId,nextEvent.Id);
        var snapshot=clock.Observe(ReplayFrame.Create(Tick(2,98,ns),Indicators(),down,nextEvent,nextEvent,next,closed),Start)!;
        Assert.Equal(next.Id.ToString(),snapshot.Wave);Assert.True(snapshot.Dc);Assert.Equal(2,snapshot.HmmCount);Assert.Equal(-1,snapshot.Direction);
        Assert.Equal(nextEvent.Id,closed.TerminalSourceId);Assert.NotEqual(closed.Id.ToString(),snapshot.Wave);
    }
    [Fact] public void NoEventStopProducesNoForecastOrArtificialHMMUpdate()
    {
        var dc=Dc(1,100,2.1m);var e=Event(dc);var w=new ResearchEpisode(Contract,e.Id,1,100,2.1m,Start,Start+60_000_000_000,Atr(2.1));w.Advance(Start,100);
        var clock=Clock();clock.Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators(),dc,e,e,w),Start);
        w.Advance(Start+100,97.75m);Assert.Equal("StopFirst",w.Resolution!.Reason);
        Assert.Null(clock.Observe(ReplayFrame.Create(Tick(2,97.75m,Start+100),Indicators(),dc,e,null,null),Start));Assert.Equal(1,clock.Count);
    }
    [Fact] public void SamplingUnionDeduplicatesFlagsAndUsesRealTicksWithoutInventingGaps()
    {
        var dc=Dc(1);var e=Event(dc);var wave=new ResearchEpisode(Contract,e.Id,1,100,2,Start,Start+60_000_000_000,Atr());wave.Advance(Start,100);
        var snap=Clock().Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators(),dc,e,e,wave),Start)!;var sampler=new SnapshotUnion();
        var flags=sampler.Select(snap);Assert.True(flags.HasFlag(SampleReason.Dc));Assert.True(flags.HasFlag(SampleReason.Native));Assert.True(flags.HasFlag(SampleReason.Second));
        Assert.Equal(SampleReason.None,sampler.Select(snap));
        var near=snap with{Source="hash:2",Order=2,Dc=false,Native=false,AtNs=Start+100,Geometry=[.1,.1,1,1,.8],
            Price=102,WaveGeometry=new(100,2,new(102,101.8m,101.75m,true,false),102.25m)};
        flags=sampler.Select(near);Assert.True(flags.HasFlag(SampleReason.TargetTick));Assert.True(flags.HasFlag(SampleReason.StopTick));
        Assert.False(flags.HasFlag(SampleReason.Second));
        var repeat=near with{Source="hash:3",Order=3};Assert.Equal(SampleReason.None,sampler.Select(repeat));
        var later=repeat with{Source="hash:4",Order=4,AtNs=Start+7_000_000_000};Assert.Equal(SampleReason.Second,sampler.Select(later));
    }
    [Fact] public void MissingCurrentIndicatorsDoNotFabricateAZeroScore()
    {
        var dc=Dc(1);var e=Event(dc);var w=new ResearchEpisode(Contract,e.Id,1,100,2,Start,Start+60_000_000_000,Atr());w.Advance(Start,100);
        var clock=Clock();Assert.Null(clock.Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators() with{Ema200=null},dc,e,e,w),Start));
        Assert.Equal(1,clock.Count);Assert.Equal(1,clock.Unavailable);
        Assert.Equal(1,clock.UnavailableReasons["IndicatorsUnavailable"]);
    }
    [Fact] public void NoMemoryPosteriorUsesOccupancyAtEachNativeEventAndHoldsBetweenThem()
    {
        var state=Dc(1);var first=Event(state);var wave=new ResearchEpisode(Contract,first.Id,1,100,2,Start,Start+60_000_000_000,Atr());wave.Advance(Start,100);
        var clock=Clock();var a=clock.Observe(ReplayFrame.Create(Tick(1,100,Start),Indicators(),state,first,first,wave),Start)!;
        double[] expected=[.15/.22,.04/.22,.03/.22];for(int i=0;i<3;i++)Assert.Equal(expected[i],a.NoMemoryAlpha[i],12);
        var ns=Start+1_000_000_000;Assert.True(ResearchDetector.Advance(Contract,Date,ns,100.5m,Atr(),state,out var trending));
        Assert.Equal(IntrinsicTimeModeType.Trending,trending.IntrinsicTimeMode);wave.Advance(ns,100.5m);
        var e=Event(trending,2,ns);var b=clock.Observe(ReplayFrame.Create(Tick(2,100.5m,ns),Indicators(),trending,e,e,wave),Start)!;
        expected=[.03/.29,.20/.29,.06/.29];for(int i=0;i<3;i++)Assert.Equal(expected[i],b.NoMemoryAlpha[i],12);
        Assert.True(b.Alpha.Zip(b.NoMemoryAlpha,(x,y)=>Math.Abs(x-y)).Max()>1e-4);
        wave.Advance(ns+1,100.5m);var held=clock.Observe(ReplayFrame.Create(Tick(3,100.5m,ns+1),Indicators(),trending,e,null,wave),Start)!;
        Assert.Equal(b.NoMemoryAlpha,held.NoMemoryAlpha);Assert.Equal(2,held.HmmCount);
    }
    [Fact] public void StaticHittingOracleSolvedByIndependentLinearSystem()
    {
        // Gauss-Jordan solution to p_i=.5*p_(i-1)+.5*p_(i+1), p0=0,p8=1.
        var a=new double[7,8];for(int i=0;i<7;i++){a[i,i]=1;if(i>0)a[i,i-1]=-.5;if(i<6)a[i,i+1]=-.5;else a[i,7]=.5;}
        for(int k=0;k<7;k++){var d=a[k,k];for(int j=k;j<8;j++)a[k,j]/=d;for(int i=0;i<7;i++)if(i!=k){var f=a[i,k];for(int j=k;j<8;j++)a[i,j]-=f*a[k,j];}}
        for(int i=1;i<=7;i++){Assert.Equal(i/8.0,a[i-1,7],12);Assert.Equal(a[i-1,7],OutcomeMath.Sigmoid(Math.Log(i)-Math.Log(8-i)),12);}
    }
    [Theory] [InlineData(1,.35)] [InlineData(1,.5)] [InlineData(1,.65)]
    [InlineData(-1,.35)] [InlineData(-1,.5)] [InlineData(-1,.65)]
    public void IndependentBackwardProbabilityMatchesAll4096NativePaths(int sign,double upProbability)
    {
        double total=0;
        for(int path=0;path<(1<<12);path++)
        {
            var state=Dc(sign);var episode=new ResearchEpisode(Contract,"oracle",sign,100,2,Start,Start+12_000_000_001,Atr());episode.Advance(Start,100);
            decimal price=100;double mass=1;
            for(int step=0;step<12;step++)
            {
                var up=(path&(1<<step))!=0;mass*=up?upProbability:1-upProbability;price+=up?.25m:-.25m;
                if(episode.Resolution is not null)continue;
                var ns=Start+(step+1)*1_000_000_000L;var emitted=ResearchDetector.Advance(Contract,Date,ns,price,Atr(),state,out var next);if(emitted)state=next;
                episode.Advance(ns,price,emitted?next.IntrinsicTimeMode:null,emitted?(next.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1):null,emitted?next.BandLevel:null);
            }
            if(episode.Resolution?.Label==1)total+=mass;
        }
        // Independent quarter-point integer-state DP; no detector/episode/training/head helpers.
        var memo=new Dictionary<(int,int,int,int,int,bool,int,int),double>();
        double Back(int left,int price,int extreme,int reversal,int anchor,int virtualExtreme,bool tight,int reverseTrigger)
        {
            if(left==0)return 0;var key=(left,price,extreme,reversal,anchor,tight,virtualExtreme,reverseTrigger);
            if(memo.TryGetValue(key,out var result))return result;
            double Branch(int next)
            {
                var ve=sign>0?Math.Max(virtualExtreme,next):Math.Min(virtualExtreme,next);var latched=tight||sign*(ve-400)>=4;
                var stop=ve-sign*(latched?4:8);if(sign*(next-stop)<=0)return 0;
                if(sign>0?next<=reverseTrigger:next>=reverseTrigger)return 0;
                var ex=extreme;var rev=reversal;var an=anchor;var trigger=reverseTrigger;bool publish=false,extension=false;
                if(sign>0)
                {
                    if(next-400>8&&next>=extreme+1.6){extension=true;publish=true;}
                    else if(next-400>8&&next<=reversal-1.6){rev=next;publish=true;}
                    else if(Math.Abs(next-anchor)>=1.6)publish=true;
                }
                else
                {
                    if(next<=extreme-1.6||next<extreme&&Math.Abs(next-anchor)>=1.6){ex=next;rev=next;trigger=next+8;publish=true;extension=400-next>8;}
                    else if(next>=reversal+1.6){rev=next;publish=true;}
                    else if(Math.Abs(next-anchor)>=1.6)publish=true;
                }
                if(extension)return 1;if(publish)an=next;
                return Back(left-1,next,ex,rev,an,ve,latched,trigger);
            }
            result=upProbability*Branch(price+1)+(1-upProbability)*Branch(price-1);memo[key]=result;return result;
        }
        var expected=Back(12,400,400,400,400,400,false,sign>0?392:408);
        Assert.InRange(total,0,1);Assert.Equal(expected,total,12);
    }
}
