using System.Text.Json;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class ArtifactAndPartitionTests
{
    static Manifest ManifestFixture()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        long N(DateOnly date,int h,int minute=0)=>(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(h,minute)),zone).Ticks-DateTime.UnixEpoch.Ticks)*100;
        var roles=new[]{"HmmTraining","HeadTraining","Validation","Test"};
        return new("HMM-C2-Pilot/v1","SimulatedClosePlusOneSecond","fixture",Enumerable.Range(0,4).Select(i=>
        {var d=new DateOnly(2025,11,3+i);return new Session(d,roles[i],"ES20251219",294973,N(d.AddDays(-1),18),N(d,9,30),N(d,15,55),N(d,17),new('a',64),new('b',64),"fixture calendar");}).ToArray());
    }
    [Fact]public void PartitionsRejectDuplicatesRoleLeakageOverlapsAndWrongUtcOffset()
    {
        var m=ManifestFixture();m.Validate();
        Assert.Throws<InvalidDataException>(()=>(m with{Sessions=[m.Sessions[0],m.Sessions[0],..m.Sessions.Skip(1)]}).Validate());
        var swapped=m.Sessions.ToArray();swapped[0]=swapped[0] with{Role="Test"};
        Assert.Throws<InvalidDataException>(()=>(m with{Sessions=swapped}).Validate());
        var bad=m.Sessions.ToArray();bad[2]=bad[2] with{StartNs=bad[2].StartNs+3_600_000_000_000};
        Assert.Throws<InvalidDataException>(()=>(m with{Sessions=bad}).Validate());
        bad=m.Sessions.ToArray();bad[1]=bad[1] with{CalendarEvidence=""};
        Assert.Throws<InvalidDataException>(()=>(m with{Sessions=bad}).Validate());
    }
    static ResearchArtifact Artifact()
    {
        var p=new HmmParameters([.5,.3,.2],[[.8,.15,.05],[.15,.75,.1],[.1,.2,.7]],
            Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(1.0/6,6).ToArray()).ToArray(),
            Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(.2,5).ToArray()).ToArray(),
            Enumerable.Range(0,3).Select(_=>new double[7]).ToArray(),Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(1.0,7).ToArray()).ToArray());
        var h=new HeadFit(-.2,Enumerable.Range(0,22).Select(i=>i*.01).ToArray(),1,5,.3,1e-8,true);
        var split=JsonSerializer.Serialize(ManifestFixture());
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(split)));
        return new("FuturesItiHmmResearch/v1",hash,new('b',64),new('c',64),Environment.Version.ToString(),11,ParameterData.From(p),
            new double[7],Enumerable.Repeat(1.0,7).ToArray(),HeadSchema.Names.ToArray(),HeadSchema.Names.Skip(2).Concat(["rawDi","elapsed"]).ToArray(),
            new(new double[9],Enumerable.Repeat(1.0,9).ToArray(),HeadSchema.Continuous.ToArray()),
            new(new double[11],Enumerable.Repeat(1.0,11).ToArray(),HeadSchema.DirectContinuous.ToArray()),h,h,0,.7,["fixture|"+new string('d',64)],
            split,"fixture protocol",["direction","adx_1m","adx_change_1m","di_balance_1m","ema_20_50_gap","ema_50_200_gap","elapsed"],
            ["DC","Extreme","Reversal","OvershootExtended","OvershootReversal","Trending"],
            ["StronglyBullish","StronglyBearish","RangeboundCandidate","Transitional","Unknown"]);
    }
    [Fact]public void FullArtifactRoundTripPreservesFilteringTransformsAndHeadScores()
    {
        var a=Artifact();var path=Path.Combine(Path.GetTempPath(),$"hmm-research-{Guid.NewGuid():N}.json");
        try
        {
            a.Save(path);var b=ResearchArtifact.Load(path);
            var x=new HmmObservation(0,0,[1,.3,.01,.4,2,3,0]);
            var first=new HmmForwardFilter(a.Parameters.Model()).Observe(a.Transform(x));
            var second=new HmmForwardFilter(b.Parameters.Model()).Observe(b.Transform(x));
            Assert.Equal(first.Alpha,second.Alpha);
            var head=HeadSchema.Compose(first.Alpha.ToArray(),0,0,1,x.Continuous.ToArray(),[1,1.03125,0,0,1]);
            Assert.Equal(OutcomeHead.Logit(a.Head,a.HeadTransform.Apply(head)),OutcomeHead.Logit(b.Head,b.HeadTransform.Apply(head)));
            var direct=HeadSchema.Direct(head,.4,0);
            Assert.Equal(OutcomeHead.Logit(a.Direct,a.DirectTransform.Apply(direct)),OutcomeHead.Logit(b.Direct,b.DirectTransform.Apply(direct)));
            Assert.Equal(a.SplitManifestJson,b.SplitManifestJson);
        }
        finally{File.Delete(path);}
    }
    [Fact]public void IncompatibleArtifactsFailInsteadOfPublishingFallbackProbability()
    {
        var a=Artifact();a.Validate();
        Assert.Throws<InvalidDataException>(()=>(a with{Schema="future"}).Validate());
        Assert.Throws<InvalidDataException>(()=>(a with{Head=a.Head with{Converged=false}}).Validate());
        var names=a.HeadColumns.ToArray();(names[0],names[1])=(names[1],names[0]);
        Assert.Throws<InvalidDataException>(()=>(a with{HeadColumns=names}).Validate());
        Assert.Throws<InvalidDataException>(()=>(a with{EventVocabulary=["wrong","Extreme","Reversal","OvershootExtended","OvershootReversal","Trending"]}).Validate());
        Assert.Throws<ArgumentException>(()=>(a with{HeadTransform=a.HeadTransform with{Scales=new double[9]}}).Validate());
        Assert.Throws<ArgumentException>(()=>OutcomeHead.Logit(a.Head,[double.NaN]));
    }
    [Fact]public void FutureLabelsAndCensoringCannotChangeEarlierForecastFeaturesOrScores()
    {
        var a=Artifact();var id=Guid.Parse("84e74977-ed4a-4610-8b7c-e46f092131b8");const long at=1_800_000_000_000_000_000;
        var e=new ReplayEvent("file:1","s","s",at,5808,0,1,[1,.3,.01,.4,2,3,0],Enumerable.Repeat(true,7).ToArray(),0,id,true,[1,1.03125,0,0,1],null,
            new(8,30,20,10,new(29,40,10,30,1),at,at,at),new(1,2,5808,5808,5808,8,0,1.6,5808,null),
            new(5808,8,new(5808,5800,5800,false,false),5816.25m),null);
        // Same timestamp, but source row 1 precedes terminal row 2: it remains a valid preterminal forecast/training snapshot.
        Filtered Run(int? label)=>CausalReplayFilter.Filter(new([e],[new(id,"s",1,at,at,label,label is null?"Gap":"Resolved","file:1","file:2")],1,1,"file","warm"),
            a.Parameters.Model(),a.HmmMeans,a.HmmScales).Single();
        var zero=Run(0);var one=Run(1);var censored=Run(null);
        Assert.Equal(zero.Forward.Alpha,one.Forward.Alpha);Assert.Equal(zero.Forward.Alpha,censored.Forward.Alpha);
        Assert.Equal(zero.CausalHead,one.CausalHead);Assert.Equal(zero.CausalHead,censored.CausalHead);
        Assert.Null(censored.HeadRow);Assert.Equal(0,zero.HeadRow!.Label);Assert.Equal(1,one.HeadRow!.Label);
        Assert.Equal(OutcomeHead.Logit(a.Head,a.HeadTransform.Apply(zero.CausalHead!)),OutcomeHead.Logit(a.Head,a.HeadTransform.Apply(censored.CausalHead!)));
    }
}
