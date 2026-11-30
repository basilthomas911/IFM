namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class OutcomeHeadTests
{
    static HeadRow[] Rows() => [new("a","s1",true,0,[-2,.2]),new("a","s1",false,0,[-1,.1]),
        new("b","s2",true,1,[1,.3]),new("c","s3",true,1,[2,.7])];
    [Theory] [InlineData(1000,0,1000)] [InlineData(-1000,1,1000)] [InlineData(1000,1,0)] [InlineData(-1000,0,0)]
    public void UnclippedLabelConditionalLoss(double z,int y,double expected) => Assert.Equal(expected,OutcomeMath.Loss(z,y),10);
    [Fact] public void GradientMatchesIndependentFiniteDifferencesAndInterceptIsUnpenalized()
    {
        var rows=Rows(); double[] t=[.2,-.3,.4]; const double lambda=.1;
        var actual=OutcomeHead.Evaluate(rows,t,lambda);
        double Independent(double[] theta)
        {
            double loss=0; double[] w=[.5,.5,1,1];
            for(int i=0;i<rows.Length;i++)
            { var z=theta[0]+theta[1]*rows[i].Features[0]+theta[2]*rows[i].Features[1];
                loss+=w[i]*(Math.Log(1+Math.Exp(z))-rows[i].Label*z)/3; }
            return loss+lambda/2*(theta[1]*theta[1]+theta[2]*theta[2]);
        }
        Assert.Equal(Independent(t),actual.Loss,12);
        for(int d=0;d<t.Length;d++)
        { var plus=(double[])t.Clone(); var minus=(double[])t.Clone(); plus[d]+=1e-6; minus[d]-=1e-6;
            Assert.InRange(Math.Abs((Independent(plus)-Independent(minus))/2e-6-actual.Gradient[d]),0,1e-5); }
        var more=OutcomeHead.Evaluate(rows,t,1); Assert.Equal(actual.Gradient[0],more.Gradient[0]);
        Assert.Equal(new double[]{.5,.5,1,1},OutcomeHead.WaveWeights(rows));
    }
    [Fact] public void LbfgsFitsBothClassesAndRejectsSingleClass()
    {
        var fit=OutcomeHead.Fit(Rows(),.1); Assert.True(fit.Converged); Assert.True(fit.GradientInfinity<=1e-6);
        Assert.True(OutcomeMath.Sigmoid(OutcomeHead.Logit(fit,[-2,.2]))<.5);
        Assert.True(OutcomeMath.Sigmoid(OutcomeHead.Logit(fit,[2,.7]))>.5);
        Assert.Throws<ArgumentException>(()=>OutcomeHead.Fit(Rows().Where(r=>r.Label==0).ToArray(),.1));
    }
    [Fact] public void LiteralSchemaAndDirectBaselinePreserveFeaturesAndSeparateTransforms()
    {
        var h=HeadSchema.Compose([.6,.3,.1],0,0,1,[1,.3,.02,.4,2,3,4],[1,1.03125,0,0,.9]);
        Assert.Equal(22,h.Length); Assert.Equal(.6,h[0]); Assert.Equal(1,h[2]); Assert.Equal(1,h[7]); Assert.Equal(.4,h[15]);
        var direct=HeadSchema.Direct(h,.4,4); Assert.Equal(22,direct.Length); Assert.Equal(h.Skip(2),direct.Take(20));
        Assert.Equal(.4,direct[20]); Assert.Equal(4,direct[21]);
        var training=new[]{new HeadRow("a","s",true,0,h),new HeadRow("b","s",true,1,h.Select(x=>x+1).ToArray())};
        var scaler=FeatureTransform.Fit(training,HeadSchema.Continuous); var scaled=scaler.Apply(h);
        Assert.Equal(h[0],scaled[0]); Assert.Equal(-1,scaled[8]);
        scaler.Apply(h.Select(x=>x+100).ToArray()); Assert.Equal(h[8]+.5,scaler.Means[0]);
    }
    [Fact] public void SuppliedThreeStateHeadFixtureMatchesAllThreeProbabilities()
    {
        var model=new HmmParameters([.5,.3,.2],[[.8,.15,.05],[.15,.75,.1],[.1,.2,.7]],
            [[.4,.025,.025,.025,.025,.5],[.2,.1625,.1625,.1625,.1625,.15],[.1,.2,.2,.2,.2,.1]],
            [[.5,.125,.125,.125,.125],[.3,.175,.175,.175,.175],[.2,.2,.2,.2,.2]],[[0],[1],[-1]],[[1],[1],[1]]);
        var filter=new HmmForwardFilter(model);
        var input=new[]{new HmmObservation(0,0,[.5]),new HmmObservation(5,0,[.8]),new HmmObservation(5,3,[-.2])};
        double[] sd=[1,1,.75],td=[1.03125,.65625,.90625],di=[.4,.5,.1];
        double[] expected=[.6753125998264115,.7280283308904112,.6802933103026851];
        for(int i=0;i<3;i++)
        { var a=filter.Observe(input[i]).Alpha; var z=-.2+a[0]-.5*a[1]+.4*sd[i]-.3*td[i]+.2*di[i]; Assert.InRange(Math.Abs(OutcomeMath.Sigmoid(z)-expected[i]),0,1e-10); }
    }
    [Fact] public void IndependentPanelFixtureAndEmptyPanels()
    {
        double Z(double p)=>Math.Log(p/(1-p));
        ScoredRow[] rows=[new("a","s1",false,0,[Z(.2)]),new("a","s1",false,0,[Z(.8)]),new("b","s2",false,1,[Z(.9)])];
        var m=ResearchMetrics.Panel(rows,0,false); Assert.Equal(2,m.Mass); Assert.Equal(.175,m.Brier!.Value,12);
        Assert.Equal(.5108256237659907,m.LogLoss!.Value,12); Assert.Equal(.30,m.Ece!.Value,12);
        Assert.Equal(3,m.Forecasts); Assert.Equal(2,m.Waves); Assert.Equal(10,m.Bins.Length);
        var empty=ResearchMetrics.Panel(rows,0,true); Assert.Equal("InsufficientEvidence",empty.Status); Assert.Null(empty.Brier);
        Assert.Equal("InsufficientUncertainty",ResearchMetrics.BootstrapBrierDifference([],1,true).Status);
    }
    [Fact] public void CalibrationBoundariesAndRepeatedSessionBlocksArePreserved()
    {
        double Z(double p)=>Math.Log(p/(1-p));
        ScoredRow[] rows=[new("a","s1",true,0,[-1000,0]),new("b","s1",true,0,[Z(.1),0]),
            new("c","s2",true,1,[Z(.9),0]),new("d","s2",true,1,[1000,0])];
        var p=ResearchMetrics.Panel(rows,0,true); Assert.Equal(1,p.Bins[0].Forecasts); Assert.Equal(1,p.Bins[1].Forecasts); Assert.Equal(2,p.Bins[9].Forecasts);
        var interval=ResearchMetrics.BootstrapBrierDifference(rows,1,true); Assert.Equal("DescriptiveSessionBootstrap",interval.Status);
        Assert.Equal(interval,ResearchMetrics.BootstrapBrierDifference(rows,1,true));
        Assert.InRange(interval.Lower!.Value,-.25,0); Assert.InRange(interval.Upper!.Value,-.25,0);
    }
    [Fact] public void LambdaSelectionUsesCommonDcAnchorsAndLargerLambdaTie()
    {
        var small=new HeadFit(0,[0],.001,1,0,0,true); var large=small with{Lambda=10};
        HeadRow[] anchors=[new("a","s",true,0,[1]),new("b","s",true,1,[1])];
        Assert.Equal(10,ResearchMetrics.Select([small,large],anchors).Lambda);
        Assert.Throws<InvalidOperationException>(()=>ResearchMetrics.Select([small],[]));
        Assert.Throws<InvalidOperationException>(()=>ResearchMetrics.Select([small],[anchors[0] with{DcAnchor=false}]));
    }
    [Fact] public void AllTenBinBoundariesAreExactAndDoNotUseEpsilon()
    {
        for(int i=0;i<10;i++)Assert.Equal(i,ResearchMetrics.BinIndex(i/10.0));
        Assert.Equal(9,ResearchMetrics.BinIndex(1));Assert.Equal(0,ResearchMetrics.BinIndex(Math.BitDecrement(.1)));
        Assert.Throws<ArgumentException>(()=>ResearchMetrics.BinIndex(double.NaN));
    }
    [Fact] public void BootstrapMatchesIndependentSessionTotalsWithUnevenWavesAndRepeatedBlocks()
    {
        var rows=new List<ScoredRow>();var masses=new double[9];var differences=new double[9];
        for(int s=0;s<9;s++)for(int w=0;w<s%3+1;w++)for(int n=0;n<w+1;n++)
        {
            double z=(s-4)*.2+n*.1;int y=s%2;
            rows.Add(new($"w{s}-{w}",$"s{s}",false,y,[z,-z]));
            var p=1/(1+Math.Exp(-z));var q=1/(1+Math.Exp(z));var weight=1.0/(w+1);
            masses[s]+=weight;differences[s]+=weight*((p-y)*(p-y)-(q-y)*(q-y));
        }
        var random=new Random(20261129);var samples=new double[2000];
        for(int b=0;b<2000;b++)
        {double mass=0,difference=0;for(int draw=0;draw<9;draw++){int s=random.Next(9);mass+=masses[s];difference+=differences[s];}samples[b]=difference/mass;}
        Array.Sort(samples);double Quantile(double p){double x=p*1999;int lo=(int)x;return samples[lo]+(x-lo)*(samples[lo+1]-samples[lo]);}
        var actual=ResearchMetrics.BootstrapBrierDifference(rows,1,false);
        Assert.Equal(Quantile(.025),actual.Lower!.Value,12);Assert.Equal(Quantile(.975),actual.Upper!.Value,12);
        var metrics=ResearchMetrics.BootstrapMetrics(rows,0,false);Assert.Equal(3,metrics.Count);
        Assert.All(metrics.Values,v=>{Assert.Equal("DescriptiveSessionBootstrap",v.Status);Assert.True(v.Lower<=v.Upper);});
    }
    [Fact]public void BrierPrecedesLogLossAndUnconvergedCandidatesCannotWin()
    {
        HeadRow[] anchors=Enumerable.Range(0,10).Select(i=>new HeadRow($"w{i}","s",true,i==9?1:0,[0])).ToArray();
        var a=new HeadFit(Math.Log(.00001/.99999),[0],1,1,0,0,true);
        var b=new HeadFit(Math.Log(.3/.7),[0],10,1,0,0,true);
        Assert.Equal(1,ResearchMetrics.Select([b,a],anchors).Lambda);
        Assert.Equal(10,ResearchMetrics.Select([b,a with{Converged=false}],anchors).Lambda);
        Assert.Throws<InvalidOperationException>(()=>ResearchMetrics.Select([a with{Converged=false}],anchors));
    }
}
