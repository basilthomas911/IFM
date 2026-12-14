using System.Text.Json;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class WaveRevisionTests
{
    internal static HmmParameters Model()=>new([.3,.4,.3],[[.8,.1,.1],[.1,.8,.1],[.1,.1,.8]],
        [[.5,.1,.1,.1,.1,.1],[.1,.1,.1,.1,.1,.5],[.1,.1,.2,.2,.2,.2]],
        Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(.2,5).ToArray()).ToArray(),
        Enumerable.Range(0,3).Select(_=>new double[7]).ToArray(),Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(1.0,7).ToArray()).ToArray());
    static WaveRow Row(string w,string id,long order,bool dc,int y,double stop,double target,double p=0)
        =>new(w,"s",id,order,dc,false,y,stop,target,[p]);
    static HeadRow H(double x,int y)=>new("w"+x+y,"s",false,y,[x]);
    [Fact] public void PhaseWeightsHaveIndependentKnownValuesAndOneMassPerWave()
    {
        WaveRow[] rows=[Row("a","1",1,true,0,1,1),Row("a","2",2,false,0,1,.1),Row("a","3",3,false,0,1,.1),
            Row("a","4",4,false,0,1,1),Row("b","5",5,false,1,.1,1)];
        Assert.Equal(new[]{.5,.125,.125,.25,1},WaveProtocol.Weights(rows,true));
        Assert.Equal(new[]{1,.25,.25,.5,1},WaveProtocol.Weights(rows,false));
        Assert.Equal(new[]{1.0},WaveProtocol.Weights(rows.Take(1).ToArray(),true));
    }
    [Theory] [InlineData(.1,.1,WaveCell.BothNear)] [InlineData(.1,.100001,WaveCell.StopNear)]
    [InlineData(.100001,.1,WaveCell.TargetNear)] [InlineData(.100001,.100001,WaveCell.Interior)]
    public void CellEqualitiesAreExact(double s,double t,WaveCell expected)=>Assert.Equal(expected,WaveProtocol.Cell(s,t));
    [Fact] public void InvalidGeometryDuplicateAndChronologyAreRejected()
    {
        Assert.Throws<ArgumentException>(()=>WaveProtocol.Cell(0,1));
        Assert.Throws<ArgumentException>(()=>WaveProtocol.Cell(double.NaN,1));
        var r=Row("w","1",1,true,0,1,1);
        Assert.Throws<ArgumentException>(()=>WaveProtocol.Weights([r,r],true));
        Assert.Throws<ArgumentException>(()=>WaveProtocol.Weights([r,r with{Dc=false,Source="2",Order=1}],true));
    }
    [Fact] public void IndependentMetricFixtureAndSplittingAnIdenticalObservationPreserveMetrics()
    {
        WaveRow[] rows=[Row("a","1",1,false,0,1,.1,.2),Row("a","2",2,false,0,1,.1,.8),
            Row("a","3",3,false,0,1,1,.6),Row("b","4",4,false,1,.1,1,.1)];
        var w=WaveProtocol.Weights(rows,false);var metric=new TickMetrics();
        for(int i=0;i<rows.Length;i++)metric.Add("s",rows[i].Wave,Logit(rows[i].Features[0]),rows[i].Label,w[i]);
        Assert.Equal(.58,metric.Total.MeanBrier,12);Assert.Equal(Math.Log(5),metric.Total.MeanLoss,12);Assert.Equal(.725,metric.Total.Ece,12);
        var split=new TickMetrics();for(int i=0;i<rows.Length;i++)
        {split.Add("s",rows[i].Wave,Logit(rows[i].Features[0]),rows[i].Label,w[i]/2);split.Add("s",rows[i].Wave,Logit(rows[i].Features[0]),rows[i].Label,w[i]/2);}
        Assert.Equal(metric.Total.MeanBrier,split.Total.MeanBrier,12);
        Assert.Equal(.335,(metric.Total.MeanBrier+.09)/2,12);
        Assert.Equal(.9830564281864164,(metric.Total.MeanLoss-Math.Log(.7))/2,12);
    }
    [Fact] public void PhasePopulationDiffersFromRealTickPopulation()
    {
        WaveRow[] rows=[Row("yes","1",1,false,1,1,1),Row("yes","2",2,false,1,1,.1),Row("no","3",3,false,0,1,1)];
        var w=WaveProtocol.Weights(rows,false);Assert.Equal(1.0/3,w[0]/(w[0]+w[2]),12);
        Assert.Equal(.5,(rows[0].Label+rows[2].Label)/2.0);
    }
    [Fact] public void WeightedPopulationTransformUsesTrainingWeightsAndConstantFloor()
    {
        var transform=WaveProtocol.Transform([H(0,0),H(4,1)],[3,1],[0]);
        Assert.Equal(1,transform.Means[0]);Assert.Equal(Math.Sqrt(3),transform.Scales[0],12);
        Assert.Equal(1e-6,WaveProtocol.Transform([H(3,0),H(3,1)],[1,1],[0]).Scales[0]);
    }
    [Fact] public void GeometryFeaturesHaveExactDimensionsTransformsAndAge()
    {
        double[] raw=[1,.3,.01,.2,.4,.5,Math.Log(3)];double[] geo=[.5,.1,1,.6,.8];
        foreach(var family in WaveProtocol.Simplicity)
        {
            var values=WaveProtocol.Geometry(family,[.2,.3,.5],5,3,1,raw,geo,4,false);
            Assert.Equal(WaveProtocol.Dimension(family),values.Length);
            if(family==HeadFamily.GHMM){Assert.Equal(Math.Log(5),values[0],12);Assert.Equal(Math.Log(3),values[20]);Assert.Equal(Math.Log(5),values[21]);Assert.Equal(0,values[22]);Assert.Equal(.2,values[23]);}
        }
        Assert.Equal(11,WaveProtocol.Continuous(HeadFamily.GHMM).Length);
    }
    [Fact] public void IndependentFiniteDifferencesMatchWeightedGradientAndInterceptIsUnpenalized()
    {
        HeadRow[] rows=[H(-2,0),H(.4,1),H(1,0),H(3,1)];double[] w=[.5,1,.5,1];double[] theta=[.2,.7];
        var result=WeightedHead.Evaluate(rows,w,theta,.1);
        for(int j=0;j<2;j++){var plus=(double[])theta.Clone();var minus=(double[])theta.Clone();plus[j]+=1e-6;minus[j]-=1e-6;
            var numerical=(WeightedHead.Evaluate(rows,w,plus,.1).Loss-WeightedHead.Evaluate(rows,w,minus,.1).Loss)/2e-6;
            Assert.InRange(Math.Abs(numerical-result.Gradient[j]),0,1e-5);}
        Assert.Equal(WeightedHead.Evaluate(rows,w,theta,10).Gradient[0],result.Gradient[0],12);
        Assert.Equal(1000,OutcomeMath.Loss(1000,0),12);Assert.Equal(1000,OutcomeMath.Loss(-1000,1),12);
    }
    [Fact] public void ProjectedFitMatchesIndependentOneDimensionalOptimum()
    {
        HeadRow[] rows=[H(-1,0),H(1,1)];double[] w=[1,1];
        // Symmetry fixes intercept=0; solve lambda*a=sigmoid(-a) by independent bisection.
        double lo=0,hi=10;for(int i=0;i<100;i++){var mid=(lo+hi)/2;if(.1*mid<1/(1+Math.Exp(mid)))lo=mid;else hi=mid;}
        var fit=WeightedHead.Fit(rows,w,.1,true);
        Assert.True(fit.Fit.Converged);Assert.InRange(Math.Abs(fit.Fit.Coefficients[0]-(lo+hi)/2),0,2e-5);
        Assert.InRange(Math.Abs(fit.Fit.Intercept),0,1e-10);
        var linear=WeightedHead.Fit(rows,w,.1,false);Assert.InRange(Math.Abs(linear.Fit.Coefficients[0]-fit.Fit.Coefficients[0]),0,2e-5);
    }
    [Fact] public void ActiveConstraintKktAndNonconvergenceAreHandled()
    {
        var negative=WeightedHead.Fit([H(-1,1),H(1,0)],[1,1],.1,true);
        Assert.True(negative.Fit.Converged);Assert.Equal(0,negative.Fit.Coefficients[0]);
        var positive=WeightedHead.Fit([H(-1,0),H(1,1)],[1,1],.1,true,0);
        Assert.False(positive.Fit.Converged);Assert.Equal("MaximumIterations",positive.Status);Assert.True(positive.ProjectedGradient>0);
        Assert.Throws<ArgumentException>(()=>WeightedHead.Fit([H(1,1)],[1],.1,true));
    }
    [Fact] public void ConditionalGeometryMonotonicityDoesNotRequireAlphaInfluence()
    {
        double P(double s,double t)=>OutcomeMath.Sigmoid(.2+2*(Math.Log(s)-Math.Log(t)));
        Assert.True(P(1,.1)>P(1,.2));Assert.True(P(.1,1)<P(.2,1));
        double[] raw=[1,.3,.01,.2,.4,.5,0],geo=[.5,.1,1,.6,.8];
        Assert.Equal(WaveProtocol.Geometry(HeadFamily.GDirect,[1,0,0],0,0,1,raw,geo,0,true),WaveProtocol.Geometry(HeadFamily.GDirect,[0,1,0],0,0,1,raw,geo,0,true));
        Assert.NotEqual(WaveProtocol.Geometry(HeadFamily.GHMM,[1,0,0],0,0,1,raw,geo,0,true),WaveProtocol.Geometry(HeadFamily.GHMM,[0,1,0],0,0,1,raw,geo,0,true));
        raw[1]=.8;var highAdx=WaveProtocol.Geometry(HeadFamily.GDirect,[1,0,0],0,0,1,raw,geo,0,true);
        Assert.Equal(.8,highAdx[10]); // Influence is a learned coefficient, not an enforced positive sign.
    }
    static FoldScore F(string id,double b=.2,bool valid=true)=>new(id,valid,b,.5,b,.5);
    [Fact] public void AnyFoldFailureExcludesCandidateAndFamilyChampionsTuneIndependently()
    {
        var a=new CandidateScore(HeadFamily.GHMM,.1,[F("a",.1),F("b",.1,false),F("c",.1)]);
        var b=new CandidateScore(HeadFamily.GHMM,1,[F("a",.21),F("b",.21),F("c",.21)]);
        var c=new CandidateScore(HeadFamily.GDirect,.01,[F("a"),F("b"),F("c")]);
        var result=WaveSelection.Select([a,b,c],["a","b","c"]);
        Assert.Equal(HeadFamily.GDirect,result.Winner!.Family);Assert.Equal(1,result.Champions.Single(x=>x.Family==HeadFamily.GHMM).Lambda);
        Assert.Equal("NoEligibleCandidate",WaveSelection.Select([a],["a","b","c"]).Status);
        Assert.Equal("InsufficientValidation",WaveSelection.Select([b],["a","b","c"],false).Status);
    }
    [Fact] public void SelectionTieOrderAndMissingFoldsAreDeterministic()
    {
        FoldScore[] scores=[F("a"),F("b"),F("c")];
        var result=WaveSelection.Select([new(HeadFamily.GHMM,10,scores),new(HeadFamily.GDirect,.1,scores),new(HeadFamily.GDirect,1,scores)],["a","b","c"]);
        Assert.Equal(HeadFamily.GDirect,result.Winner!.Family);Assert.Equal(1,result.Winner.Lambda);
        Assert.Equal("NoEligibleCandidate",WaveSelection.Select([new(HeadFamily.GHMM,1,scores[..2])],["a","b","c"]).Status);
    }
    [Fact] public void FrozenGainAndFlatnessRulesHaveExactBoundaries()
    {
        FoldScore[] m=[F("a",.1),F("b",.1),F("c",.2)],c=[F("a",.2),F("b",.2),F("c",.19)];
        Assert.True(WaveSelection.RepeatableGain(m,c,F("test",.1),F("test",.2)));
        Assert.False(WaveSelection.RepeatableGain(m,c,F("test",.2),F("test",.2)));
        Assert.False(WaveSelection.RepeatableGain(m,c,F("test",.1) with{TickLogLoss=.7},F("test",.2)));
        Assert.Equal("NoDynamicUsefulness",WaveSelection.Variation([0,.01,.02]));
        Assert.Equal("InsufficientDynamicEvidence",WaveSelection.Variation([]));
        Assert.Equal("Nonflat",WaveSelection.Variation([.011,.02,.03]));
        Assert.Equal("Insufficient evidence",WaveSelection.Conclusion(false,true,true,"Nonflat"));
        Assert.Equal("No demonstrated advantage",WaveSelection.Conclusion(true,true,true,"NoDynamicUsefulness"));
    }
    [Fact] public void StreamingMetricsAndBootstrapPreserveRepeatedBlocksAndTickMass()
    {
        var metric=new TickMetrics();var control=new TickMetrics();
        for(int i=0;i<30;i++){var session=i<20?"a":"b";metric.Add(session,"w"+i%4,Logit(.2),i%2);control.Add(session,"w"+i%4,Logit(.5),i%2);}
        Assert.Equal(30,metric.Total.Mass);Assert.Equal(.34,metric.Total.MeanBrier,12);Assert.Equal(.3,metric.Total.Ece,12);
        Assert.Equal(metric.Total.MeanBrier,TickMetrics.Combine([metric.Sessions["a"],metric.Sessions["a"]]).MeanBrier,12);
        Assert.Equal(metric.Bootstrap("Brier"),metric.Bootstrap("Brier"));
        Assert.Equal("DescriptiveSessionBootstrap",TickMetrics.PairedBrier(metric,control).Status);
        Assert.Equal("InsufficientUncertainty",new TickMetrics().Bootstrap("Brier").Status);
    }
    [Fact] public void VersionTwoExperimentRejectsReusedHoldoutAndBadFolds()
    {
        var path=Find("research/pilots/dynamic-v2/experiment.json");var e=JsonSerializer.Deserialize<WaveExperiment>(File.ReadAllText(path),WaveExperiment.Json)!;e.Validate();
        Assert.Equal("UnseenDataUnavailable",e.FreshStatus);
        Assert.Throws<InvalidDataException>(()=>(e with{Schema="FuturesItiHmmResearch/v1"}).Validate());
        var test=e.Development[^1] with{Date=e.Development[^1].Date.AddMonths(1)};
        Assert.Throws<InvalidDataException>(()=>(e with{Test=[test],FreshStatus="FrozenUninspected"}).Validate());
        var folds=(DevelopmentFold[])e.Folds.Clone();folds[0]=folds[0] with{Head=folds[0].Hmm};
        Assert.Throws<InvalidDataException>(()=>(e with{Folds=folds}).Validate());
    }
    [Fact] public void VersionTwoArtifactRoundTripAndConstraintRejection()
    {
        var artifact=Artifact();var json=JsonSerializer.Serialize(artifact,WaveExperiment.Json);
        var clone=JsonSerializer.Deserialize<WaveArtifact>(json,WaveExperiment.Json)!;clone.Validate();
        Assert.Equal(OutcomeHead.Logit(artifact.Champions[0].Fit,[2]),OutcomeHead.Logit(clone.Champions[0].Fit,[2]));
        Assert.Throws<InvalidDataException>(()=>(clone with{Schema="FuturesItiHmmResearch/v1"}).Validate());
        Assert.Throws<InvalidDataException>(()=>(clone with{Champions=[clone.Champions[0] with{Fit=clone.Champions[0].Fit with{Coefficients=[-1]}}]}).Validate());
        Assert.Throws<InvalidDataException>(()=>(clone with{SourceHashes=[]}).Validate());
    }
    [Fact] public void StatePermutationWithReparameterizedReferenceCoefficientsPreservesScores()
    {
        // Permutation [old2,old0,old1]; old1 becomes the omitted/reference state.
        double b=.4,c0=.7,c1=-.2;double[] alpha=[.2,.3,.5];
        var old=b+c0*alpha[0]+c1*alpha[1];
        var permuted=b+c1+(0-c1)*alpha[2]+(c0-c1)*alpha[0];
        Assert.Equal(old,permuted,12);
    }
    [Fact] public void EmptyMetricsAreExplicitlyUnavailableAndCalibrationRetainsEmptyBins()
    {
        var m=new TickMetrics();Assert.Equal("InsufficientEvidence",m.Total.Status);Assert.Null(m.Total.ReportedBrier);
        Assert.All(m.Calibration,b=>Assert.Null(b.MeanProbability));
        m.Add("s","w",1000,0);Assert.Equal(1000,m.Total.MeanLoss);Assert.Equal(1,m.Calibration[9].Forecasts);
        Assert.Equal(0,m.Calibration[0].Forecasts);
    }
    [Fact] public void MissingControlCannotProduceFavorableConclusion()
    {
        Assert.Equal("Insufficient evidence",WaveSelection.Conclusion(true,false,true,"Nonflat"));
        Assert.Equal("Favorable exploratory signal",WaveSelection.Conclusion(true,true,true,"Nonflat"));
        Assert.Equal("Insufficient evidence",WaveSelection.Conclusion(true,true,true,"InsufficientDynamicEvidence"));
    }
    [Fact] public void ParallelLossMatchesIndependentSerialArithmeticAndIsRepeatable()
    {
        var rows=Enumerable.Range(0,4096).Select(i=>new HeadRow("w"+i,"s",false,i%3==0?1:0,
            Enumerable.Range(0,25).Select(j=>Math.Sin(i*.01+j)).ToArray())).ToArray();
        var w=Enumerable.Range(0,rows.Length).Select(i=>1.0+(i%7)).ToArray();var theta=Enumerable.Range(0,26).Select(i=>i*.01).ToArray();
        double mass=w.Sum(),expectedLoss=0;var gradient=new double[26];
        for(int n=0;n<rows.Length;n++)
        {
            double z=theta[0];for(int j=0;j<25;j++)z+=theta[j+1]*rows[n].Features[j];
            var p=1/(1+Math.Exp(-z));expectedLoss+=w[n]/mass*(Math.Log(1+Math.Exp(z))-rows[n].Label*z);
            var residual=w[n]/mass*(p-rows[n].Label);gradient[0]+=residual;
            for(int j=0;j<25;j++)gradient[j+1]+=residual*rows[n].Features[j];
        }
        for(int j=1;j<26;j++){expectedLoss+=.05*theta[j]*theta[j];gradient[j]+=.1*theta[j];}
        var actual=WeightedHead.Evaluate(rows,w,theta,.1);var again=WeightedHead.Evaluate(rows,w,theta,.1);
        Assert.Equal(expectedLoss,actual.Loss,12);Assert.Equal(actual.Loss,again.Loss);
        for(int j=0;j<26;j++){Assert.Equal(gradient[j],actual.Gradient[j],12);Assert.Equal(actual.Gradient[j],again.Gradient[j]);}
    }
    internal static WaveArtifact Artifact()=>new(WaveProtocol.Schema,new('a',64),new('b',64),new('c',64),ParameterData.From(Model()),
        new double[7],Enumerable.Repeat(1.0,7).ToArray(),[.3,.4,.3],47,Environment.Version.ToString(),HeadFamily.GOnly,
        [new(HeadFamily.GOnly,["logRatio"],new([0],[1],[0]),new(.1,[1],.1,1,.4,0,true))],["source|"+new string('a',64)],WaveProtocol.SnapshotClock,WaveProtocol.Weighting,WaveProtocol.RealClock);
    internal static string Find(string relative, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var p=new DirectoryInfo(Path.GetDirectoryName(source)!);while(p is not null){var f=Path.Combine(p.FullName,relative);if(File.Exists(f))return f;p=p.Parent;}
        throw new FileNotFoundException(relative);
    }
    static double Logit(double p)=>Math.Log(p)-Math.Log(1-p);
}
