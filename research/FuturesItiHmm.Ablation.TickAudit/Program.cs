using System.Text.Json;
using TomasAI.IFM.Research.FuturesItiHmm;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

if(args.Length==1&&args[0]=="--self-test")return TickAudit.SelfTest();
if(args.Length!=4){Console.Error.WriteLine("Usage: <experiment.json> <existing-snapshot-and-model-root> <four-variant-result-root> <new-output-root>; --self-test");return 2;}
return TickAudit.Run(args[0],args[1],args[2],args[3]);

internal static class TickAudit
{
    static readonly string[] Variants=["G","GEMA","GADX","GBoth"];
    static readonly JsonSerializerOptions Json=WaveExperiment.Json;
    sealed record Model(FeatureTransform Transform,HeadFit Fit);
    sealed record VariantModels(string Variant,double Lambda,Dictionary<string,Model> Folds,Model Final,string SourceHash);
    sealed record Day(string SourceHash,ReplayWave[] Waves);
    sealed record ModelReport(string Variant,MetricSums Metrics,CalibrationBin[] Calibration,
        IReadOnlyDictionary<string,MetricSums> BySession,IReadOnlyDictionary<string,MetricInterval> Intervals,
        MetricInterval? BrierImprovementVersusGeometry,object ProbabilityShiftVersusGeometry);
    sealed class Shift
    {
        public long Count,Up,Down;public double Sum,SumAbsolute,SumP;public readonly List<double> Absolute=[];
        public void Add(double p,double g){var d=p-g;Count++;Sum+=d;SumP+=p;SumAbsolute+=Math.Abs(d);Absolute.Add(Math.Abs(d));if(d>1e-10)Up++;if(d< -1e-10)Down++;}
        public object Report(){var a=Absolute.ToArray();Array.Sort(a);double? Q(double p){if(a.Length==0)return null;var x=p*(a.Length-1);int i=(int)x;return a[i]+(x-i)*(a[Math.Min(i+1,a.Length-1)]-a[i]);}
            return new{Count,MeanProbability=Count>0?SumP/Count:(double?)null,MeanSignedShift=Count>0?Sum/Count:(double?)null,
                MeanAbsoluteShift=Count>0?SumAbsolute/Count:(double?)null,MedianAbsoluteShift=Q(.5),P90AbsoluteShift=Q(.9),P95AbsoluteShift=Q(.95),
                RaisedFraction=Count>0?(double)Up/Count:(double?)null,LoweredFraction=Count>0?(double)Down/Count:(double?)null};}
    }
    sealed record Point(string Source,long AtNs,decimal Price,bool Native,double EventAge,double StopClearance,double TargetGap,
        double[] Raw,IndicatorSnapshot Indicators,Dictionary<string,double> ValidationPredictions,Dictionary<string,double> FinalDevelopmentPredictions);
    sealed class Example
    {
        public required ReplayWave Wave {get;init;}
        public Point? First,Last,OneTickFromTarget,ClosestStop;
        public void Add(Point p){First??=p;Last=p;if(p.TargetGap<=.25)OneTickFromTarget=p;if(ClosestStop is null||p.StopClearance<ClosestStop.StopClearance)ClosestStop=p;}
    }
    public static double[] Features(string variant,DynamicSnapshot s)
    {
        double r=Math.Log(s.Geometry[0])-Math.Log(s.Geometry[1]);
        double a=s.Direction*s.Raw[4],b=s.Direction*s.Raw[5];
        double[] ema=[a,b,a>0&&b>0?1:0,a<0&&b<0?1:0];
        double[] adx=[s.Raw[1],s.Raw[2],s.Direction*s.Raw[3]];
        return variant switch{"G"=>[r],"GEMA"=>[r,..ema],"GADX"=>[r,..adx],"GBoth"=>[r,..ema,..adx],_=>throw new ArgumentException("Unknown ablation variant.")};
    }
    static double Predict(Model m,string variant,DynamicSnapshot s)=>OutcomeMath.Sigmoid(OutcomeHead.Logit(m.Fit,m.Transform.Apply(Features(variant,s))));
    static double Logit(Model m,string variant,DynamicSnapshot s)=>OutcomeHead.Logit(m.Fit,m.Transform.Apply(Features(variant,s)));
    static readonly Dictionary<string,int[]> Columns=new(){["G"]=[0],["GEMA"]=[0,1,2],["GADX"]=[0,1,2,3],["GBoth"]=[0,1,2,5,6,7]};

    public static int Run(string manifestPath,string snapshotRoot,string resultRoot,string output)
    {
        try
        {
            var experiment=JsonSerializer.Deserialize<WaveExperiment>(File.ReadAllBytes(manifestPath),Json)??throw new InvalidDataException("Missing experiment.");experiment.Validate();
            var adapter=WaveArtifact.Load(Path.Combine(snapshotRoot,"model.json"));
            var allowed=Path.GetFullPath(".test-results")+Path.DirectorySeparatorChar;output=Path.GetFullPath(output);
            if(!output.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output))throw new ArgumentException("Choose a new local .test-results directory.");
            var models=Variants.Select(v=>Load(resultRoot,v,experiment.Folds.Select(f=>f.Id).ToArray())).ToArray();
            Directory.CreateDirectory(output);
            Write(output,"protocol.json",new{ResearchOnly=true,Scope="Development forward-fold actual real-tick audit; not a fresh test",Clock=WaveProtocol.RealClock,
                InputManifestHash=MarketReplay.Hash(manifestPath),AdapterModelHash=MarketReplay.Hash(Path.Combine(snapshotRoot,"model.json")),
                Models=models.Select(m=>new{m.Variant,m.Lambda,m.SourceHash}),FeaturePolicy="Pure EMA stack and aligned gaps; ADX strength/change/aligned DI; no combined context or HMM head inputs"});
            var pooled=Variants.ToDictionary(v=>v,_=>new TickMetrics());var shifts=Variants.ToDictionary(v=>v,_=>new Shift());
            var bothVersusEma=new Shift();var bothVersusAdx=new Shift();
            var dcShifts=Variants.ToDictionary(v=>v,_=>new Shift());var laterShifts=Variants.ToDictionary(v=>v,_=>new Shift());
            var reports=new List<object>();var examples=new Dictionary<string,Example>();
            var cohorts=new Dictionary<string,Dictionary<string,TickMetrics>>();
            foreach(var fold in experiment.Folds)
            {
                var metrics=Variants.ToDictionary(v=>v,_=>new TickMetrics());var foldShifts=Variants.ToDictionary(v=>v,_=>new Shift());
                long ready=0,censored=0,unavailable=0,nativeUpdates=0;
                foreach(var date in fold.Validation)
                {
                    var session=experiment.Development.Single(s=>s.Date==date);var day=ReadDay(snapshotRoot,date);
                    var waves=day.Waves.ToDictionary(w=>w.Id.ToString(),StringComparer.Ordinal);
                    var selectedExamples=day.Waves.Where(w=>w.Session=="2025-11-24").OrderBy(w=>w.DcNs).Take(2).Select(w=>w.Id.ToString()).ToHashSet();
                    foreach(var wave in day.Waves.Where(w=>selectedExamples.Contains(w.Id.ToString())))examples.Add(wave.Id.ToString(),new(){Wave=wave});
                    var folder=Path.Combine(experiment.InputRoot,date.ToString("yyyy-MM-dd"));
                    if(MarketReplay.Hash(Path.Combine(folder,"trades-all.csv"))!=session.TickSha256||MarketReplay.Hash(Path.Combine(folder,"warmup-bars.csv"))!=session.WarmupSha256||day.SourceHash!=session.TickSha256)
                        throw new InvalidDataException("Source/session hash mismatch.");
                    var clock=new DynamicClock(adapter.Hmm.Model(),adapter.Means,adapter.Scales,adapter.Occupancy);
                    var replay=MarketReplay.Run(folder,session.Date,session.Contract,session.Instrument,session.StartNs,session.OpenNs,session.CutoffNs,session.EndNs,frame=>
                    {
                        var s=clock.Observe(frame,session.OpenNs);if(s is null)return;ready++;
                        var wave=waves[s.Wave];var logits=models.Select(m=>Logit(m.Folds[fold.Id],m.Variant,s)).ToArray();var probabilities=logits.Select(OutcomeMath.Sigmoid).ToArray();
                        if(wave.Label is {} y)
                        {
                            bothVersusEma.Add(probabilities[3],probabilities[1]);bothVersusAdx.Add(probabilities[3],probabilities[2]);
                            var cohortKeys=new[]{"Direction:"+s.Direction,"EMA:"+(s.Direction*s.Raw[4]>0&&s.Direction*s.Raw[5]>0?"Aligned":s.Direction*s.Raw[4]<0&&s.Direction*s.Raw[5]<0?"Opposed":"Mixed"),
                                "ADX:"+(s.Raw[1]<.2?"Below20":s.Raw[1]<.25?"20to25":"AtLeast25")};
                            for(int i=0;i<models.Length;i++)
                            {
                                var v=models[i].Variant;metrics[v].Add(s.Session,s.Wave,logits[i],y);pooled[v].Add(s.Session,s.Wave,logits[i],y);
                                shifts[v].Add(probabilities[i],probabilities[0]);foldShifts[v].Add(probabilities[i],probabilities[0]);
                                (s.Dc?dcShifts:laterShifts)[v].Add(probabilities[i],probabilities[0]);
                                foreach(var key in cohortKeys)
                                {
                                    if(!cohorts.TryGetValue(key,out var group))cohorts[key]=group=Variants.ToDictionary(name=>name,_=>new TickMetrics());
                                    group[v].Add(s.Session,s.Wave,logits[i],y);
                                }
                            }
                        }
                        else censored++;
                        if(examples.TryGetValue(s.Wave,out var example))
                        {
                            var validation=models.Select((m,i)=>(m.Variant,P:probabilities[i])).ToDictionary(x=>x.Variant,x=>x.P);
                            var final=models.ToDictionary(m=>m.Variant,m=>Predict(m.Final,m.Variant,s));
                            example.Add(new(s.Source,s.AtNs,s.Price,s.Native,s.EventAge,
                                (double)Math.Abs(s.Price-s.WaveGeometry.Stop.Stop),(double)Math.Abs(s.WaveGeometry.ProjectedExtension!.Value-s.Price),s.Raw,s.Indicators,validation,final));
                        }
                    });
                    if(replay.TickHash!=day.SourceHash)throw new InvalidDataException("Replay source changed.");
                    unavailable+=clock.Unavailable;nativeUpdates+=clock.Count;
                    Console.WriteLine($"Tick ablation {fold.Id} {date}: {clock.Count} native updates; cumulative {ready} ready ticks.");
                }
                reports.Add(new{fold.Id,ReadyTicks=ready,CensoredTicks=censored,Unavailable=unavailable,NativeUpdates=nativeUpdates,
                    Models=Variants.Select(v=>Report(v,metrics,foldShifts[v])).ToArray()});
            }
            Write(output,"real-tick-validation.json",new{Scope="Paired held-out forward development folds; selection still used these development folds, not an untouched test",
                Folds=reports,Pooled=Variants.Select(v=>Report(v,pooled,shifts[v])).ToArray(),
                MarginalAdds=new[]{Marginal("ADX added to GEMA","GEMA",bothVersusEma),Marginal("EMA added to GADX","GADX",bothVersusAdx)},
                DcProbabilityShifts=Variants.ToDictionary(v=>v,v=>dcShifts[v].Report()),LaterProbabilityShifts=Variants.ToDictionary(v=>v,v=>laterShifts[v].Report()),
                Cohorts=cohorts.OrderBy(k=>k.Key,StringComparer.Ordinal).Select(k=>new{Cohort=k.Key,Models=Variants.Select(v=>new{Variant=v,Metrics=k.Value[v].Total,Calibration=k.Value[v].Calibration}).ToArray()}).ToArray()});
            Write(output,"nov24-wave-examples.json",new{Scope="FoldValidationPredictions are F3-head validation forecasts; FinalDevelopmentPredictions are final in-sample refit illustrations. Neither is fresh validation.",
                Variants,Examples=examples.Values.Select(e=>new{e.Wave,e.First,e.Last,e.OneTickFromTarget,e.ClosestStop}).ToArray()});
            Write(output,"verification.json",new{Status="Passed",ResearchOnly=true,Variants,ValidationSessions=experiment.Folds.Sum(f=>f.Validation.Length),
                LabelledForecasts=pooled["G"].Total.Mass,CommonCohort=true,HMMInputsUsedInHeads=false,CombinedContextUsedInHeads=false});
            return 0;
            object Marginal(string name,string baseline,Shift shift)=>new{Name=name,Compared="GBoth",Baseline=baseline,
                BrierImprovement=pooled[baseline].Total.MeanBrier-pooled["GBoth"].Total.MeanBrier,
                LogLossImprovement=pooled[baseline].Total.MeanLoss-pooled["GBoth"].Total.MeanLoss,
                PairedBrierImprovementInterval=TickMetrics.PairedBrier(pooled["GBoth"],pooled[baseline]),ProbabilityShift=shift.Report()};
        }
        catch(Exception error)when(error is ArgumentException or IOException or InvalidOperationException or ArithmeticException or JsonException)
        {Console.Error.WriteLine($"TickAblationFailed: {error}");return 1;}
    }
    static ModelReport Report(string v,Dictionary<string,TickMetrics> metrics,Shift shift)
    {
        var m=metrics[v];return new(v,m.Total,m.Calibration,m.Sessions,
            new Dictionary<string,MetricInterval>{{"Brier",m.Bootstrap("Brier")},{"LogLoss",m.Bootstrap("LogLoss")},{"ECE",m.Bootstrap("ECE")}},
            v=="G"?null:TickMetrics.PairedBrier(m,metrics["G"]),shift.Report());
    }
    static Day ReadDay(string root,DateOnly date)
    {
        var files=Directory.GetFiles(root,$"snapshots-*-{date:yyyy-MM-dd}.json");if(files.Length!=1)throw new InvalidDataException("Expected one frozen snapshot source per session.");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(files[0]));var e=doc.RootElement;
        return new(e.GetProperty("SourceHash").GetString()!,JsonSerializer.Deserialize<ReplayWave[]>(e.GetProperty("Waves"),Json)!);
    }
    static VariantModels Load(string root,string variant,string[] folds)
    {
        var path=Path.Combine(root,variant,"result.json");using var doc=JsonDocument.Parse(File.ReadAllBytes(path));var e=doc.RootElement;
        if(e.GetProperty("Variant").GetString()!=variant)throw new InvalidDataException("Variant identity mismatch.");
        var lambda=e.GetProperty("SelectedLambda").GetDouble();var selected=new Dictionary<string,Model>();
        foreach(var f in e.GetProperty("SelectedFolds").EnumerateArray())selected.Add(f.GetProperty("Fold").GetString()!,ParseModel(f,variant,lambda));
        if(selected.Count!=folds.Length||folds.Any(f=>!selected.ContainsKey(f)))throw new InvalidDataException("Incomplete selected fold models.");
        return new(variant,lambda,selected,ParseModel(e.GetProperty("Final"),variant,lambda),MarketReplay.Hash(path));
    }
    static Model ParseModel(JsonElement e,string variant,double lambda)
    {
        var transform=JsonSerializer.Deserialize<FeatureTransform>(e.GetProperty("Transform"),Json)!;var fit=JsonSerializer.Deserialize<HeadFit>(e.GetProperty("Fit"),Json)!;
        int dimension=variant switch{"G"=>1,"GEMA"=>5,"GADX"=>4,"GBoth"=>8,_=>throw new ArgumentException("Invalid variant.")};
        if(!fit.Converged||fit.Lambda!=lambda||fit.Coefficients.Length!=dimension||fit.Coefficients[0]<0||!transform.Columns.SequenceEqual(Columns[variant]))
            throw new InvalidDataException("Model schema/constraint/fold-lambda invalid.");
        OutcomeHead.Logit(fit,transform.Apply(new double[dimension]));return new(transform,fit);
    }
    static void Write(string root,string name,object value)=>File.WriteAllText(Path.Combine(root,name),JsonSerializer.Serialize(value,Json));
    public static int SelfTest()
    {
        var s=new DynamicSnapshot("h:1","s",1,1,100,"w",true,true,1,"h:1",0,1,0,[1,.3,.01,.2,.5,.4,0],[],0,1,[.5,.1,1,.4,.7],[.2,.3,.5],[.2,.3,.5],null!,null!,[],[],0);
        void Equal(double[] a,double[] b){if(a.Length!=b.Length||a.Zip(b,(x,y)=>Math.Abs(x-y)).Any(x=>x>1e-12))throw new InvalidOperationException("Independent literal feature fixture mismatch.");}
        Equal(Features("G",s),[Math.Log(5)]);Equal(Features("GEMA",s),[Math.Log(5),.5,.4,1,0]);Equal(Features("GADX",s),[Math.Log(5),.3,.01,.2]);
        Equal(Features("GBoth",s),[Math.Log(5),.5,.4,1,0,.3,.01,.2]);
        Equal(Features("GEMA",s),Features("GEMA",s with{Raw=[1,.9,-.4,-.9,.5,.4,9],Context=4}));
        Equal(Features("GEMA",s with{Direction=-1}),[Math.Log(5),-.5,-.4,0,1]);
        Equal(Features("GEMA",s with{Raw=[1,.3,.01,.2,0,.4,0]}),[Math.Log(5),0,.4,0,0]);
        Console.WriteLine("Passed 7 independent literal feature, direction, equality and no-ADX-contamination checks.");return 0;
    }
}
