using System.Text.Json;
using TomasAI.IFM.Research.FuturesItiHmm.IndicatorYear;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

public static class Evaluation
{
    public static void SelfTest()
    {
        var row=new ClockRow("s","w",1,2,100,true,true,1,0,1,"20>50>200",0,"e",2,1,0,
            [1,.3,.1,.2,.4,.5,.6],[1,.3,.1,.2,.4,.5,.6],[.4,.1,1,.5,.9],[.7,.2,.1],[.2,.3,.5],1,3,2,1,100,1,99,101,102,1);
        if(Math.Abs(row.Features(HeadFamily.GOnly)[0]-Math.Log(4))>1e-12)throw new Exception("Independent geometry ratio fixture failed.");
        if(!row.Features(HeadFamily.GDirect).SequenceEqual((row with{Alpha=[.1,.1,.8]}).Features(HeadFamily.GDirect)))throw new Exception("Direct head posterior isolation failed.");
        var direct=row.Features(HeadFamily.GDirect);var full=row.Features(HeadFamily.GHMM);var nm=row.Features(HeadFamily.GNoMemory);
        if(!full.Take(23).SequenceEqual(direct)||!nm.Take(23).SequenceEqual(direct)||full[23]!=.7||nm[23]!=.2)throw new Exception("Matched head feature fixture failed.");
        var coefficients=new double[25];coefficients[0]=1;coefficients[23]=2;coefficients[24]=-1;
        var model=new HeadModel(HeadFamily.GHMM,ForecastStages.Names(HeadFamily.GHMM),new([],[],[]),new(.1,coefficients,.01,1,0,0,true));
        if(Math.Abs(model.Logit(row)-(.1+Math.Log(4)+1.4-.2))>1e-12)throw new Exception("Independent head contribution arithmetic failed.");
        var stats=new MemoryStats();var memoryless=model with{Family=HeadFamily.GNoMemory};stats.Add(row,model,memoryless);
        if(Math.Abs(stats.AlphaL1Sum-1)>1e-12||stats.FixedHeadSwapSum<=0||Math.Abs(stats.FixedHeadSwapSum-stats.HeadDifferenceSum)>1e-12)throw new Exception("Posterior replacement memory decomposition failed.");
        var trajectory=new WaveTrajectory();trajectory.Add(row,[model]);trajectory.Add(row with{Alpha=[.9,.05,.05]},[model]);
        if(trajectory.Count!=2||trajectory.Initial[0]>=trajectory.Final[0]||trajectory.Min[0]!=trajectory.Initial[0]||trajectory.Max[0]!=trajectory.Final[0])throw new Exception("Whole-wave range accounting fixture failed.");
    }
    sealed class WaveTrajectory
    {
        public ClockRow? First,Last;public long Count;
        public readonly double[] Initial=new double[4],Final=new double[4],Min=new double[4],Max=new double[4];
        public void Add(ClockRow r,HeadModel[] models)
        {
            for(int i=0;i<models.Length;i++)
            {
                var p=OutcomeMath.Sigmoid(models[i].Logit(r));
                if(Count==0)Initial[i]=Min[i]=Max[i]=p;else{Min[i]=Math.Min(Min[i],p);Max[i]=Math.Max(Max[i],p);}Final[i]=p;
            }
            First??=r;Last=r;Count++;
        }
    }
    sealed class MemoryStats
    {
        public long Count;public double AlphaL1Sum,AlphaL1Max,HeadDifferenceSum,HeadDifferenceMax,FixedHeadSwapSum,FixedHeadSwapMax;
        public void Add(ClockRow row,HeadModel full,HeadModel memoryless)
        {
            var a=row.Alpha.Zip(row.NoMemoryAlpha,(x,y)=>Math.Abs(x-y)).Sum();
            var p=OutcomeMath.Sigmoid(full.Logit(row));var q=OutcomeMath.Sigmoid(memoryless.Logit(row));
            var swapped=OutcomeMath.Sigmoid(full.Logit(row with{Alpha=row.NoMemoryAlpha}));
            Count++;AlphaL1Sum+=a;AlphaL1Max=Math.Max(AlphaL1Max,a);HeadDifferenceSum+=Math.Abs(p-q);HeadDifferenceMax=Math.Max(HeadDifferenceMax,Math.Abs(p-q));
            FixedHeadSwapSum+=Math.Abs(p-swapped);FixedHeadSwapMax=Math.Max(FixedHeadSwapMax,Math.Abs(p-swapped));
        }
        public object Report()=>new{Count,MeanAlphaL1=Count>0?AlphaL1Sum/Count:(double?)null,MaxAlphaL1=AlphaL1Max,
            MeanAbsoluteFullVsRefittedNoMemoryProbability=Count>0?HeadDifferenceSum/Count:(double?)null,MaxFullVsRefittedNoMemoryProbability=HeadDifferenceMax,
            MeanAbsoluteFixedFullHeadAlphaSwap=Count>0?FixedHeadSwapSum/Count:(double?)null,MaxFixedFullHeadAlphaSwap=FixedHeadSwapMax,
            Interpretation="Fixed-head alpha swap isolates posterior effect; comparison with separately fitted no-memory head also includes refitting/lambda differences"};
    }
    sealed class TickGroup
    {
        public readonly Dictionary<HeadFamily,TickMetrics> Models=ForecastStages.Families.ToDictionary(f=>f,_=>new TickMetrics());
        public double TargetDistance,StopDistance,Adx;public long Count;
        public void Add(ClockRow row,string session,int label,HeadModel[] models)
        {
            Count++;TargetDistance+=row.Geometry[1];StopDistance+=row.Geometry[0];Adx+=row.Raw[1]*100;
            foreach(var m in models)Models[m.Family].Add(session,row.Wave,m.Logit(row),label);
        }
    }
    static string[] Keys(ClockRow r)=>[$"PureEMA:{r.EmaState}:Direction:{r.Direction}",$"FineEMA:{r.FineEmaState}:Direction:{r.Direction}",$"JointContext:{r.Context}:Direction:{r.Direction}"];
    static double[] Quantiles(double[] a)
    {
        if(a.Length==0)return [];Array.Sort(a);return new[]{0.0,.25,.5,.75,1}.Select(q=>{var x=q*(a.Length-1);int i=(int)x;return a[i]+(x-i)*(a[Math.Min(i+1,a.Length-1)]-a[i]);}).ToArray();
    }
    public static int Run(string manifestPath,string hmmPath,string clockRoot,string headRoot,string output)
    {
        var manifest=Io.Manifest(manifestPath);var h=Io.Read<HmmArtifact>(hmmPath);ForecastStages.ValidateHmm(h,manifestPath);var hmmHash=MarketReplay.Hash(hmmPath);
        var artifacts=ForecastStages.Families.Select(f=>Io.Read<HeadArtifact>(Path.Combine(headRoot,f.ToString(),"model.json"))).ToArray();
        if(artifacts.Select(a=>a.Family).Distinct().Count()!=4||artifacts.Any(a=>a.Schema!="HmmYearHead/v1"||a.ManifestHash!=MarketReplay.Hash(manifestPath)||a.HmmHash!=hmmHash
            ||a.ValidationUsed||a.SelectionRole!="Tune only; no refit"||!a.Model.Fit.Converged||a.Model.Fit.Coefficients.Length!=WaveProtocol.Dimension(a.Family)
            ||!a.Model.Transform.Columns.SequenceEqual(WaveProtocol.Continuous(a.Family))||a.Model.Fit.Coefficients[0]<0))
            throw new InvalidDataException("All four frozen matching head artifacts required before opening validation.");
        Io.NewOutput(output);var models=artifacts.Select(a=>a.Model).ToArray();
        Io.Write(Path.Combine(output,"evaluation-lock.json"),new{Schema="HmmYearEvaluationLock/v1",ManifestHash=MarketReplay.Hash(manifestPath),HmmHash=hmmHash,
            Models=artifacts.Select(a=>new{Family=a.Family.ToString(),a.SelectedLambda,ModelHash=MarketReplay.Hash(Path.Combine(headRoot,a.Family.ToString(),"model.json"))}),
            HeadTrainingDates=manifest.Sessions.Where(s=>s.Role=="HeadTraining").Select(s=>s.Date),TuningDates=manifest.Sessions.Where(s=>s.Role=="Tune").Select(s=>s.Date),
            ValidationUsedForSelection=false,ToolAssemblySha256=MarketReplay.Hash(typeof(Evaluation).Assembly.Location),
            ExampleRule="First chronological input-ready up/down success/failure validation wave; no curve or score selection"});
        // First semantic read of held-out row/label bodies in this process, after all four frozen model/hash checks.
        var days=ForecastStages.Load(manifest,clockRoot,["Validation"],hmmHash);var rows=ForecastStages.Rows(manifest.Sessions.Where(s=>s.Role=="Validation").Select(s=>days[s.Date]));
        var memorySamples=new MemoryStats();
        var full=models.Single(m=>m.Family==HeadFamily.GHMM);var nm=models.Single(m=>m.Family==HeadFamily.GNoMemory);
        using(var writer=new StreamWriter(Path.Combine(output,"validation-predictions.jsonl")))
        foreach(var r in rows)
        {
            memorySamples.Add(r.Row,full,nm);
            writer.WriteLine(JsonSerializer.Serialize(new{r.Session,Row=r.Row,r.Label,Predictions=models.Select(m=>new{Family=m.Family.ToString(),Logit=m.Logit(r.Row),Probability=OutcomeMath.Sigmoid(m.Logit(r.Row))})},Io.Json));
        }
        var readyWaves=rows.Select(r=>r.Row.Wave).ToHashSet();var exampleWaves=days.Values.SelectMany(d=>d.Waves).Where(w=>w.Label.HasValue&&(w.Label==1||w.Reason=="StopFirst")&&readyWaves.Contains(w.Id.ToString()))
            .OrderBy(w=>w.DcNs).GroupBy(w=>(w.Direction,w.Label)).Select(g=>g.First()).ToArray();
        var exampleIds=exampleWaves.Select(w=>w.Id.ToString()).ToHashSet();var seenTerminals=new HashSet<string>();
        var real=models.ToDictionary(m=>m.Family,_=>new TickMetrics());var groups=new Dictionary<string,TickGroup>();var memoryReal=new MemoryStats();var coverage=new List<object>();
        var examples=new Dictionary<string,(ClockRow? First,ClockRow? Last,long Ticks,double MinP,double MaxP)>();
        var trajectories=new Dictionary<string,WaveTrajectory>();
        using var traces=new StreamWriter(Path.Combine(output,"complete-wave-traces.jsonl"));using var nativeTrace=new StreamWriter(Path.Combine(output,"native-forward-validation.jsonl"));
        var noMemoryParameters=new HmmParameters(h.Occupancy,Enumerable.Range(0,3).Select(_=>(double[])h.Occupancy.Clone()).ToArray(),h.Parameters.Events,h.Parameters.Contexts,h.Parameters.Means,h.Parameters.Variances);
        foreach(var session in manifest.Sessions.Where(s=>s.Role=="Validation"))
        {
            Io.CheckSource(manifest,session);var waveLabels=days[session.Date].Waves.ToDictionary(w=>w.Id.ToString());var clock=ForecastStages.Clock(h);long ready=0,censored=0;
            var native=new HmmForwardFilter(h.Parameters.Model());var memoryless=new HmmForwardFilter(noMemoryParameters);
            var result=Io.Replay(manifest,session,frame=>
            {
                if(frame.AcceptedEvent is{} e)
                {
                    var obs=new HmmObservation(e.CanonicalEvent,e.Context,e.Raw.Select((v,d)=>e.Mask[d]?(v-h.Means[d])/h.Scales[d]:double.NaN).ToArray(),e.Mask);
                    var f=native.Observe(obs);var n=memoryless.Observe(obs);
                    nativeTrace.WriteLine(JsonSerializer.Serialize(new{e.Id,e.Session,e.AtNs,e.CanonicalEvent,e.Context,e.Raw,e.Mask,f.ObservationCount,
                        f.Prior,f.LogEmission,f.LogAlpha,f.Alpha,NoMemoryAlpha=n.Alpha,f.LogEvidence,f.SequenceLogLikelihood,f.NextEventProbabilities},Io.Json));
                }
                if(frame.ClosedWave is{} terminal&&exampleIds.Contains(terminal.Id.ToString()))
                {traces.WriteLine(JsonSerializer.Serialize(new{Role="Terminal",Wave=terminal,Tick=frame.Tick},Io.Json));seenTerminals.Add(terminal.Id.ToString());}
                var snapshot=clock.Observe(frame,session.OpenNs);if(snapshot is null)return;ready++;
                var row=ClockRow.From(snapshot,SampleReason.None);var wave=waveLabels[row.Wave];
                if(!trajectories.TryGetValue(row.Wave,out var trajectory))trajectories[row.Wave]=trajectory=new();trajectory.Add(row,models);
                if(wave.Label is{} label)
                {
                    foreach(var m in models)real[m.Family].Add(session.Date.ToString("yyyy-MM-dd"),row.Wave,m.Logit(row),label);
                    foreach(var key in Keys(row)){if(!groups.TryGetValue(key,out var group))groups[key]=group=new();group.Add(row,session.Date.ToString("yyyy-MM-dd"),label,models);}
                    memoryReal.Add(row,full,nm);
                }
                else censored++;
                if(exampleIds.Contains(row.Wave))
                {
                    var p=OutcomeMath.Sigmoid(full.Logit(row));
                    examples[row.Wave]=examples.TryGetValue(row.Wave,out var prior)?(prior.First,row,prior.Ticks+1,Math.Min(p,prior.MinP),Math.Max(p,prior.MaxP)):(row,row,1,p,p);
                    traces.WriteLine(JsonSerializer.Serialize(new{Role="Forecast",CausalInputs=row,Heads=models.Select(m=>
                    {
                        var raw=row.Features(m.Family);var transformed=m.Transform.Apply(raw);var contributions=transformed.Select((x,i)=>x*m.Fit.Coefficients[i]).ToArray();var z=m.Fit.Intercept+contributions.Sum();
                        if(Math.Abs(z-m.Logit(row))>1e-10)throw new InvalidDataException("Trace contribution arithmetic mismatch.");
                        return new{Family=m.Family.ToString(),RawFeatures=raw,Transformed=transformed,Contributions=contributions,m.Fit.Intercept,Logit=z,Probability=OutcomeMath.Sigmoid(z)};
                    }),ObservedSeparately=new{wave.Label,wave.Reason}},Io.Json));
                }
            });
            if(clock.Count!=result.Events.Count||native.ObservationCount!=clock.Count)throw new InvalidDataException("Actual clock/native trace event count mismatch.");
            coverage.Add(new{session.Date,ReadyTicks=ready,Censored=censored,clock.Unavailable,clock.UnavailableReasons,NativeEvents=clock.Count,SourceRows=result.SourceRows});
            Console.WriteLine($"Validation {session.Date}: {ready} ready ticks; {clock.Count} native HMM updates.");
        }
        foreach(var w in exampleWaves)if(!seenTerminals.Contains(w.Id.ToString()))traces.WriteLine(JsonSerializer.Serialize(new{Role="TerminalWithoutSourceTick",Wave=w},Io.Json));
        var stateGroups=new List<object>();
        foreach(var direction in new[]{1,-1})
        {
            foreach(var state in new[]{-1,0,1})stateGroups.Add(State("PureEMA",state.ToString(),direction,rows.Where(r=>r.Row.Direction==direction&&r.Row.EmaState==state).ToArray(),models));
            foreach(var state in YearFeatures.FineStates)stateGroups.Add(State("FineEMA",state,direction,rows.Where(r=>r.Row.Direction==direction&&r.Row.FineEmaState==state).ToArray(),models));
            foreach(var state in new[]{0,1,2,3,4})stateGroups.Add(State("JointContext",state.ToString(),direction,rows.Where(r=>r.Row.Direction==direction&&r.Row.Context==state).ToArray(),models));
        }
        Io.Write(Path.Combine(output,"validation-summary.json"),new{Schema="HmmYearEvaluation/v1",ResearchOnly=true,Scope="Reserved chronological archive validation; prior strategy exposure, not certified pristine data",
            ValidationWaves=rows.Select(r=>r.Row.Wave).Distinct().Count(),ValidationSessions=rows.Select(r=>r.Session).Distinct().Count(),ValidationSnapshots=rows.Length,Coverage=coverage,
            Models=models.Select(m=>new{Family=m.Family.ToString(),Sampled=ForecastStages.Score(m,rows),RealTick=real[m.Family].Total,BySession=real[m.Family].Sessions,
                RealCalibration=real[m.Family].Calibration,Variation=WaveSelection.Variation(real[m.Family].Ranges),WithinWaveRangeQuantiles=Quantiles(real[m.Family].Ranges),
                Intervals=new{Brier=real[m.Family].Bootstrap("Brier"),LogLoss=real[m.Family].Bootstrap("LogLoss"),ECE=real[m.Family].Bootstrap("ECE")},
                RealBrierGainVsGeometry=TickMetrics.PairedBrier(real[m.Family],real[HeadFamily.GOnly]),RealBrierGainVsDirect=TickMetrics.PairedBrier(real[m.Family],real[HeadFamily.GDirect]),RealBrierGainVsNoMemory=TickMetrics.PairedBrier(real[m.Family],real[HeadFamily.GNoMemory])}),
            StateGroups=stateGroups,RealStateGroups=groups.OrderBy(g=>g.Key,StringComparer.Ordinal).Select(g=>new{Group=g.Key,g.Value.Count,
                MeanStopDistance=g.Value.StopDistance/g.Value.Count,MeanTargetDistance=g.Value.TargetDistance/g.Value.Count,MeanAdx=g.Value.Adx/g.Value.Count,
                Models=models.Select(m=>new{Family=m.Family.ToString(),Metrics=g.Value.Models[m.Family].Total,BySession=g.Value.Models[m.Family].Sessions,
                    MeanProbability=g.Value.Models[m.Family].Total.BinProbability.Sum()/g.Value.Models[m.Family].Total.Mass,
                    ObservedSuccess=g.Value.Models[m.Family].Total.BinOutcome.Sum()/g.Value.Models[m.Family].Total.Mass,Calibration=g.Value.Models[m.Family].Calibration})}),
            SampledMemory=memorySamples.Report(),RealTickMemory=memoryReal.Report()});
        var allWaves=days.Values.SelectMany(d=>d.Waves).ToDictionary(w=>w.Id.ToString());
        using(var writer=new StreamWriter(Path.Combine(output,"real-wave-trajectories.jsonl")))
        foreach(var item in trajectories.OrderBy(p=>p.Value.First!.AtNs))
        {
            var t=item.Value;writer.WriteLine(JsonSerializer.Serialize(new{Wave=allWaves[item.Key],ReadyTicks=t.Count,t.First,t.Last,
                Models=models.Select((m,i)=>new{Family=m.Family.ToString(),Start=t.Initial[i],End=t.Final[i],Minimum=t.Min[i],Maximum=t.Max[i],Range=t.Max[i]-t.Min[i]})},Io.Json));
        }
        Io.Write(Path.Combine(output,"examples.json"),new{Rule="First ready chronological up/down success/failure",Examples=exampleWaves.Select(w=>new{Wave=w,
            Trace=examples.TryGetValue(w.Id.ToString(),out var t)?new{t.First,t.Last,t.Ticks,t.MinP,t.MaxP}:null})});
        Io.Write(Path.Combine(output,"verification.json"),new{Status="Passed",ResearchOnly=true,AllHeadsFrozenBeforeValidation=true,ValidationSelectedParameters=false,
            HmmForwardOnlyInForecasts=true,TrainingSmoothingOnlyForEmAndOccupancy=true,MatchedModels=4,ValidationSnapshots=rows.Length,
            ValidationWaves=rows.Select(r=>r.Row.Wave).Distinct().Count(),ValidationSessions=rows.Select(r=>r.Session).Distinct().Count(),ClockCoverage=coverage,
            HmmHash=hmmHash,ModelHashes=artifacts.Select(a=>new{Family=a.Family.ToString(),Hash=MarketReplay.Hash(Path.Combine(headRoot,a.Family.ToString(),"model.json"))})});
        return 0;
    }
    static object State(string type,string state,int direction,HeadRowLabel[] rows,HeadModel[] models)
        =>new{Type=type,State=state,Direction=direction,Snapshots=rows.Length,Waves=rows.Select(r=>r.Row.Wave).Distinct().Count(),Sessions=rows.Select(r=>r.Session).Distinct().Count(),
            Models=models.Select(m=>new{Family=m.Family.ToString(),Dc=Cohort(m,rows.Where(r=>r.Row.Dc).ToArray(),true),Later=Cohort(m,rows.Where(r=>!r.Row.Dc).ToArray(),false)})};
    static object Cohort(HeadModel m,HeadRowLabel[] rows,bool dc)
    {
        if(rows.Length==0)return new{Status="InsufficientEvidence",Snapshots=0};
        var weights=dc?Enumerable.Repeat(1.0,rows.Length).ToArray():WaveProtocol.Weights(rows.Select(r=>r.Row.WeightRow(r.Session,r.Label)).ToArray(),false);
        var metrics=new TickMetrics();for(int i=0;i<rows.Length;i++)metrics.Add(rows[i].Session,rows[i].Row.Wave,m.Logit(rows[i].Row),rows[i].Label,weights[i]);var total=metrics.Total;
        return new{Status="Computed",Snapshots=rows.Length,Waves=rows.Select(r=>r.Row.Wave).Distinct().Count(),Sessions=rows.Select(r=>r.Session).Distinct().Count(),
            MeanProbability=total.BinProbability.Sum()/total.Mass,ObservedSuccess=total.BinOutcome.Sum()/total.Mass,Metrics=total,BySession=metrics.Sessions,Calibration=metrics.Calibration};
    }
}
