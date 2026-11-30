using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Research.FuturesItiHmm;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

/// <summary>Isolated R0-R5 experiment. Source CSVs are opened read-only; all outputs are new local files.</summary>
internal static class DynamicPilot
{
    sealed record Sample(DynamicSnapshot Snapshot,SampleReason Reasons);
    sealed record Day(Session Session,ReplayResult Replay,Sample[] Samples,long ReadyTicks,long Unavailable);
    sealed record Trained(FamilyArtifact Artifact,double[] Weights,WeightedHeadFit? Diagnostics);
    sealed record FoldModel(string Fold,HmmFitResult Hmm,Trained[] Models);
    sealed record ModelAudit(HeadFamily Family,FoldScore Score,MetricSums Metrics,IReadOnlyDictionary<string,MetricSums> BySession,
        CalibrationBin[] Calibration,string Variation,double[] RangeQuantiles,double[] CensoredRangeQuantiles,
        IReadOnlyDictionary<string,MetricInterval> Intervals,MetricInterval? VersusRate);
    sealed record AuditResult(string Clock,string Role,Dictionary<string,long> Coverage,string[] ExampleWaves,ModelAudit[] Models,object[] BoundaryCalibration);
    static readonly JsonSerializerOptions Json=WaveExperiment.Json;

    public static int Run(string manifestPath,string output)
    {
        try
        {
            var manifestBytes=File.ReadAllBytes(manifestPath);
            var experiment=JsonSerializer.Deserialize<WaveExperiment>(manifestBytes,Json)??throw new InvalidDataException("Missing experiment.");experiment.Validate();
            VerifyDocuments(experiment);
            var resultRoot=Path.GetFullPath(".test-results")+Path.DirectorySeparatorChar;
            output=Path.GetFullPath(output);
            if(!output.StartsWith(resultRoot,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output))throw new ArgumentException("New isolated .test-results directory required.");
            Directory.CreateDirectory(output);File.WriteAllBytes(Path.Combine(output,"locked-experiment.json"),manifestBytes);
            Write(output,"protocol.json",new{WaveProtocol.Schema,WaveProtocol.SnapshotClock,WaveProtocol.Weighting,WaveProtocol.RealClock,
                WaveProtocol.Lambdas,WaveProtocol.Simplicity,ResearchOnly=true,Initialization="Native genuine DC only; no bootstrap",
                ProbabilityInterpretation="Research-weighted fit; mandatory separate actual-clock calibration",FreshStatus=experiment.FreshStatus});
            var replays=new Dictionary<DateOnly,ReplayResult>();
            foreach(var s in experiment.Development)
            {
                CheckSource(experiment,s);
                var replay=Replay(experiment,s);replays.Add(s.Date,replay);
                Console.WriteLine($"R1 source {s.Date}: {replay.SourceRows} ticks, {replay.Events.Count} genuine events, {replay.Waves.Count} waves.");
            }
            // Equal HMM prefixes can safely share the identical trained model; no head/validation observations enter it.
            var hmmTraining=new Dictionary<string,ReplayResult[]>();var hmmCache=new Dictionary<string,HmmFitResult>();var dayCache=new Dictionary<string,Dictionary<DateOnly,Day>>();
            HmmFitResult Hmm(DateOnly[] dates)
            {
                var key=string.Join(",",dates.Select(d=>d.ToString("yyyy-MM-dd")));
                if(hmmCache.TryGetValue(key,out var known))return known;
                var segments=dates.Select(d=>(IReadOnlyList<HmmObservation>)replays[d].Events.Select(e=>new HmmObservation(e.CanonicalEvent,e.Context,e.Raw,e.Mask)).ToArray()).ToArray();
                var fit=HmmTrainer.Fit(segments);
                Write(output,$"hmm-{hmmCache.Count}.json",new{TrainingDates=dates,fit.Status,fit.ObservationCount,SelectedSeed=fit.Selected?.Seed,
                    Parameters=fit.Model is null?null:ParameterData.From(fit.Model),Means=fit.Standardizer.Means,Scales=fit.Standardizer.Scales,fit.Attempts});
                if(fit.Model is null)throw new InvalidOperationException("ModelFitFailed: no converged earlier-prefix HMM.");
                hmmTraining[ModelKey(fit)]=dates.Select(d=>replays[d]).ToArray();hmmCache.Add(key,fit);Console.WriteLine($"R2 HMM prefix {key}: seed {fit.Selected!.Seed}, {fit.ObservationCount} events.");return fit;
            }
            Dictionary<DateOnly,Day> Days(HmmFitResult fit)
            {
                var key=ModelKey(fit);if(dayCache.TryGetValue(key,out var known))return known;
                var days=new Dictionary<DateOnly,Day>();var omega=Occupancy(fit,hmmTraining[key]);
                foreach(var session in experiment.Development)
                {
                    var samples=new List<Sample>();var union=new SnapshotUnion();var clock=Clock(fit,omega);long ready=0;
                    var replay=Replay(experiment,session,frame=>
                    {
                        var snapshot=clock.Observe(frame,session.OpenNs);if(snapshot is null)return;ready++;
                        var reasons=union.Select(snapshot);if(reasons!=SampleReason.None)samples.Add(new(snapshot,reasons));
                    });
                    var day=new Day(session,replay,samples.ToArray(),ready,clock.Unavailable);days.Add(session.Date,day);
                    Write(output,$"snapshots-{key[..8]}-{session.Date:yyyy-MM-dd}.json",new{session.Date,ReadyTicks=ready,clock.Unavailable,Samples=samples,
                        replay.Waves,SourceHash=replay.TickHash});
                    Console.WriteLine($"R1 clocks {session.Date}: {ready} ready ticks, {samples.Count} union snapshots, {clock.Count} HMM updates.");
                }
                dayCache.Add(key,days);return days;
            }
            var allCandidates=new Dictionary<(HeadFamily,double),List<FoldScore>>();var foldModels=new List<FoldModel>();bool panelsReady=true;
            foreach(var fold in experiment.Folds)
            {
                var hmm=Hmm(fold.Hmm);var days=Days(hmm);var train=Rows(fold.Head.Select(d=>days[d]));var validation=Rows(fold.Validation.Select(d=>days[d]));
                if(!validation.Any(r=>r.Row.Dc)||!validation.Any(r=>!r.Row.Dc))panelsReady=false;
                var models=new List<Trained>();
                foreach(var family in WaveProtocol.Simplicity)
                {
                    Parallel.ForEach(family==HeadFamily.Rate?new[]{0.0}:WaveProtocol.Lambdas,new ParallelOptions{MaxDegreeOfParallelism=4},lambda=>
                    {
                        FoldScore score;Trained? fitted=null;
                        try
                        {
                            fitted=Train(family,lambda,train);score=Score(fold.Id,fitted.Artifact,validation);
                            if(fitted.Artifact.Fit.Converged)lock(models)models.Add(fitted);
                        }
                        catch(Exception error)when(error is ArgumentException or ArithmeticException or InvalidOperationException)
                        {score=new(fold.Id,false,null,null);Console.WriteLine($"R2 invalid {fold.Id}/{family}/{lambda}: {error.Message}");}
                        lock(allCandidates){if(!allCandidates.TryGetValue((family,lambda),out var scores))allCandidates[(family,lambda)]=scores=[];scores.Add(score);}
                        Write(output,$"candidate-{fold.Id}-{family}-{lambda.ToString("G",CultureInfo.InvariantCulture)}.json",
                            new{Family=family,Lambda=lambda,Score=score,Fit=fitted?.Artifact,Diagnostics=fitted?.Diagnostics});
                    });
                    Console.WriteLine($"R2 {fold.Id}/{family}: completed frozen grid.");
                }
                foldModels.Add(new(fold.Id,hmm,models.ToArray()));
            }
            var candidates=allCandidates.OrderBy(k=>k.Key.Item1).ThenBy(k=>k.Key.Item2).Select(k=>new CandidateScore(k.Key.Item1,k.Key.Item2,k.Value.ToArray())).ToArray();
            var selection=WaveSelection.Select(candidates,experiment.Folds.Select(f=>f.Id).ToArray(),panelsReady);Write(output,"selection.json",new{selection,candidates});
            if(selection.Winner is null)throw new InvalidOperationException(selection.Status);
            var finalHmm=Hmm(experiment.FinalHmm);var finalDays=Days(finalHmm);var finalRows=Rows(experiment.FinalHead.Select(d=>finalDays[d]));
            var finalModels=new List<FamilyArtifact>();var refitFailures=new List<object>();
            foreach(var champion in selection.Champions)
            {
                try{var fitted=Train(champion.Family,champion.Lambda,finalRows);if(!fitted.Artifact.Fit.Converged)throw new InvalidOperationException("Nonconverged final fit.");finalModels.Add(fitted.Artifact);}
                catch(Exception error)when(error is ArgumentException or ArithmeticException or InvalidOperationException)
                {
                    refitFailures.Add(new{champion.Family,Status=champion.Family==selection.Winner.Family?"FinalRefitFailed":"ComparisonUnavailable",error.Message});
                    if(champion.Family==selection.Winner.Family){Write(output,"refit-failures.json",refitFailures);throw new InvalidOperationException("FinalRefitFailed: no fallback/reselection.");}
                }
            }
            var occupancy=Occupancy(finalHmm,experiment.FinalHmm.Select(d=>replays[d]).ToArray());
            var artifact=new WaveArtifact(WaveProtocol.Schema,MarketReplay.Hash(manifestPath),experiment.DesignHash,experiment.SpecificationHash,
                ParameterData.From(finalHmm.Model!),finalHmm.Standardizer.Means.ToArray(),finalHmm.Standardizer.Scales.ToArray(),occupancy,finalHmm.Selected!.Seed,Environment.Version.ToString(),
                selection.Winner.Family,finalModels.ToArray(),Sources(),WaveProtocol.SnapshotClock,WaveProtocol.Weighting,WaveProtocol.RealClock);
            var modelPath=Path.Combine(output,"model.json");artifact.Save(modelPath);var loaded=WaveArtifact.Load(modelPath);
            double reload=0;foreach(var model in loaded.Champions)foreach(var r in finalRows)
            {
                var x=r.Snapshot.Features(model.Family);reload=Math.Max(reload,Math.Abs(Predict(model,x)-Predict(artifact.Champions.Single(m=>m.Family==model.Family),x)));
            }
            if(reload>1e-10)throw new InvalidDataException("Reload parity failed.");
            Write(output,"refit-failures.json",refitFailures);
            var support=Support(finalRows,experiment.FinalHead.Select(d=>finalDays[d]).ToArray());Write(output,"support.json",support);
            var validationReports=new List<object>();var validationAudits=new Dictionary<string,AuditResult>();
            foreach(var fold in experiment.Folds)
            {
                var fm=foldModels.Single(f=>f.Fold==fold.Id);var models=selection.Champions.Select(c=>fm.Models.Single(m=>m.Artifact.Family==c.Family&&m.Artifact.Fit.Lambda==c.Lambda).Artifact).ToArray();
                var audit=Audit(experiment,fold.Validation.Select(d=>experiment.Development.Single(s=>s.Date==d)).ToArray(),fm.Hmm,
                    Occupancy(fm.Hmm,fold.Hmm.Select(d=>replays[d]).ToArray()),models,Days(fm.Hmm),output,"validation-"+fold.Id,false);
                validationReports.Add(new{fold.Id,Audit=audit});validationAudits.Add(fold.Id,audit);
            }
            Write(output,"validation-real-tick.json",validationReports);
            var examples=Audit(experiment,experiment.Development,finalHmm,occupancy,loaded.Champions,finalDays,output,"development",true);
            Write(output,"development-audit.json",examples);
            Write(output,"influence.json",Influence(finalRows,loaded.Champions));
            string status;
            if(experiment.Test.Length==0)
            {
                status="UnseenDataUnavailable";
                Write(output,"fresh-evaluation.json",new{Status=status,ResearchOnly=true,Forecasts=0,
                    Reason="All supplied archive periods have prior strategy reuse and no certified uninspected provenance. Previously inspected development cannot substitute.",
                    Conclusion="Insufficient evidence",HMMContribution="Insufficient evidence"});
            }
            else
            {
                // Admission is checked before any test file is opened; no outcomes participate in selection/refit.
                var freshDays=new Dictionary<DateOnly,Day>();foreach(var session in experiment.Test)
                {
                    CheckSource(experiment,session);var samples=new List<Sample>();var union=new SnapshotUnion();var clock=Clock(finalHmm,occupancy);long ready=0;
                    var replay=Replay(experiment,session,frame=>{var snapshot=clock.Observe(frame,session.OpenNs);if(snapshot is null)return;ready++;
                        var reasons=union.Select(snapshot);if(reasons!=SampleReason.None)samples.Add(new(snapshot,reasons));});
                    freshDays[session.Date]=new(session,replay,samples.ToArray(),ready,clock.Unavailable);
                }
                var freshAudit=Audit(experiment,experiment.Test,finalHmm,occupancy,loaded.Champions,freshDays,output,"fresh",true);
                Write(output,"fresh-evaluation.json",freshAudit);
                var winner=freshAudit.Models.Single(m=>m.Family==artifact.Winner);var rate=freshAudit.Models.SingleOrDefault(m=>m.Family==HeadFamily.Rate);
                bool Repeat(HeadFamily m,HeadFamily c)
                {
                    var mc=selection.Champions.SingleOrDefault(x=>x.Family==m);var cc=selection.Champions.SingleOrDefault(x=>x.Family==c);
                    var mf=freshAudit.Models.SingleOrDefault(x=>x.Family==m);var cf=freshAudit.Models.SingleOrDefault(x=>x.Family==c);
                    return mc is not null&&cc is not null&&mf is not null&&cf is not null&&WaveSelection.RepeatableGain(mc.Folds,cc.Folds,mf.Score,cf.Score);
                }
                var supported=GlobalSupport(finalRows)&&experiment.Test.Length>=20;
                var ghmm=freshAudit.Models.SingleOrDefault(m=>m.Family==HeadFamily.GHMM);
                var controls=ghmm is not null&&freshAudit.Models.Any(m=>m.Family==HeadFamily.GDirect)&&freshAudit.Models.Any(m=>m.Family==HeadFamily.GNoMemory);
                Write(output,"research-conclusions.json",new{Overall=WaveSelection.Conclusion(supported,rate is not null,Repeat(artifact.Winner,HeadFamily.Rate),winner.Variation),
                    HMMContribution=WaveSelection.Conclusion(supported,controls,Repeat(HeadFamily.GHMM,HeadFamily.GDirect)&&Repeat(HeadFamily.GHMM,HeadFamily.GNoMemory),ghmm?.Variation??"InsufficientDynamicEvidence"),
                    Supported=supported,Calibration="Observed RealTick/boundary reliability only; no reliable-calibration or economic certification"});
                status="FreshEvaluated";
            }
            Write(output,"verification.json",new{ResearchOnly=true,Status=status,OverallWinner=artifact.Winner,MaximumReloadLogitDifference=reload,
                ModelHash=MarketReplay.Hash(modelPath),ExperimentHash=artifact.ExperimentHash,FreshFilesOpened=experiment.Test.Length>0,
                Stages=new{R0="Implemented",R1="Implemented; actual development replay verified",R2="Implemented; all-fold selection/refit verified",
                    R3="Implemented; development influence and complete-wave reports",R4=experiment.Test.Length==0?"Blocked: UnseenDataUnavailable":"Evaluated",
                    R5="Technical verification available; fresh closure requires R4 and separate reproducibility check"}});
            Console.WriteLine($"Dynamic research run finished: {status}; winner {artifact.Winner}; reload max {reload}.");
            return experiment.Test.Length==0?3:0;
        }
        catch(Exception error)when(error is ArgumentException or IOException or InvalidOperationException or ArithmeticException or JsonException)
        {Console.Error.WriteLine($"DynamicResearchBlocked: {error}");return 1;}
    }
    static void VerifyDocuments(WaveExperiment e)
    {
        string[] files=["Documents/system/Futures-ITI-Signal-HMM-Design-v0.1.md","Documents/system/Futures-ITI-Signal-HMM-Research-Specification-v0.1.md","Documents/system/Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md"];
        if(!files.Select(MarketReplay.Hash).SequenceEqual(new[]{e.DesignHash,e.SpecificationHash,e.PlanHash}))throw new InvalidDataException("Frozen governing document hash changed.");
    }
    static void CheckSource(WaveExperiment e,Session s)
    {
        var folder=Path.Combine(e.InputRoot,s.Date.ToString("yyyy-MM-dd"));
        if(MarketReplay.Hash(Path.Combine(folder,"trades-all.csv"))!=s.TickSha256||MarketReplay.Hash(Path.Combine(folder,"warmup-bars.csv"))!=s.WarmupSha256)
            throw new InvalidDataException("Source differs from locked session hash.");
    }
    static ReplayResult Replay(WaveExperiment e,Session s,Action<ReplayFrame>? observe=null)=>MarketReplay.Run(Path.Combine(e.InputRoot,s.Date.ToString("yyyy-MM-dd")),s.Date,s.Contract,s.Instrument,s.StartNs,s.OpenNs,s.CutoffNs,s.EndNs,observe);
    static DynamicClock Clock(HmmFitResult fit,double[] occupancy)=>new(fit.Model!,fit.Standardizer.Means.ToArray(),fit.Standardizer.Scales.ToArray(),occupancy);
    static string ModelKey(HmmFitResult fit)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ParameterData.From(fit.Model!),Json)));
    static double[] Occupancy(HmmFitResult fit,ReplayResult[] replays)
    {
        var data=replays.Select(r=>(IReadOnlyList<HmmObservation>)r.Events.Select(e=>fit.Standardizer.Transform(new HmmObservation(e.CanonicalEvent,e.Context,e.Raw,e.Mask))).ToArray()).ToArray();
        var counts=HmmBaumWelch.Expectation(fit.Model!,data);var total=data.Sum(s=>s.Count);return Enumerable.Range(0,3).Select(j=>(counts.Occupancy(j)+1)/(total+3)).ToArray();
    }
    sealed record Labelled(WaveRow Row,DynamicSnapshot Snapshot);
    static Labelled[] Rows(IEnumerable<Day> days)=>days.SelectMany(d=>
    {
        var waves=d.Replay.Waves.ToDictionary(w=>w.Id.ToString());
        return d.Samples.Where(s=>waves[s.Snapshot.Wave].Label.HasValue).Select(s=>new Labelled(s.Snapshot.Row(waves[s.Snapshot.Wave].Label!.Value),s.Snapshot));
    }).ToArray();
    static Trained Train(HeadFamily family,double lambda,Labelled[] data)
    {
        var weights=WaveProtocol.Weights(data.Select(r=>r.Row).ToArray(),true);
        var raw=data.Select(r=>new HeadRow(r.Row.Wave,r.Row.Session,r.Row.Dc,r.Row.Label,r.Snapshot.Features(family))).ToArray();
        var transform=WaveProtocol.Transform(raw,weights,WaveProtocol.Continuous(family));
        var rows=raw.Select(r=>r with{Features=transform.Apply(r.Features)}).ToArray();
        WeightedHeadFit? diagnostics=null;HeadFit fit;
        if(family==HeadFamily.Rate){var p=(raw.Select((r,i)=>weights[i]*r.Label).Sum()+1)/(weights.Sum()+2);fit=new(Math.Log(p)-Math.Log(1-p),[],0,0,0,0,true);}
        else{diagnostics=WeightedHead.Fit(rows,weights,lambda,family is HeadFamily.GOnly or HeadFamily.GDirect or HeadFamily.GHMM or HeadFamily.GNoMemory);fit=diagnostics.Fit;}
        return new(new(family,Names(family),transform,fit),weights,diagnostics);
    }
    static string[] Names(HeadFamily f)
    {
        string[] v=["eventDc","eventExtreme","eventReversal","eventExtended","eventOvershootReversal","direction","tightened","excursion","timeRemaining",
            "adx","adxChange","alignedDi","ema20_50","ema50_200","contextBull","contextBear","contextRange","contextUnknown","rawDi","interarrival","eventAge","native"];
        return f switch{HeadFamily.Rate=>[],HeadFamily.LHMM=>HeadSchema.Names,HeadFamily.LDirect=>[..HeadSchema.Names.Skip(2),"rawDi","elapsed"],
            HeadFamily.GOnly=>["logRatio"],HeadFamily.GDirect=>["logRatio",..v],_=>["logRatio",..v,"alpha0","alpha1"]};
    }
    static double Predict(FamilyArtifact m,double[] x)=>OutcomeHead.Logit(m.Fit,m.Transform.Apply(x));
    static FoldScore Score(string fold,FamilyArtifact model,Labelled[] data)
    {
        if(!model.Fit.Converged)return new(fold,false,null,null);
        var dc=data.Where(r=>r.Row.Dc).ToArray();var later=data.Where(r=>!r.Row.Dc).ToArray();if(dc.Length==0||later.Length==0)return new(fold,false,null,null);
        var a=Metrics(model,dc,Enumerable.Repeat(1.0,dc.Length).ToArray());var weights=WaveProtocol.Weights(later.Select(r=>r.Row).ToArray(),false);var b=Metrics(model,later,weights);
        return new(fold,true,(a.MeanBrier+b.MeanBrier)/2,(a.MeanLoss+b.MeanLoss)/2);
    }
    static MetricSums Metrics(FamilyArtifact model,Labelled[] data,double[] weights)
    {var metrics=new TickMetrics();for(int i=0;i<data.Length;i++)metrics.Add(data[i].Row.Session,data[i].Row.Wave,Predict(model,data[i].Snapshot.Features(model.Family)),data[i].Row.Label,weights[i]);return metrics.Total;}
    static bool GlobalSupport(Labelled[] rows)
    {
        var waves=rows.Select(r=>r.Row).DistinctBy(r=>r.Wave).ToArray();int yes=waves.Count(w=>w.Label==1);
        return waves.Length>=1000&&waves.Select(w=>w.Session).Distinct().Count()>=20&&yes>=100&&waves.Length-yes>=100;
    }
    static object Support(Labelled[] rows,Day[] days)
    {
        var weights=WaveProtocol.Weights(rows.Select(r=>r.Row).ToArray(),true);
        object Counts(IEnumerable<int> indices)
        {
            var ix=indices.ToArray();var waves=ix.Select(i=>rows[i].Row).DistinctBy(r=>r.Wave).ToArray();
            return new{Snapshots=ix.Length,Waves=waves.Length,Sessions=waves.Select(w=>w.Session).Distinct().Count(),Successes=waves.Count(w=>w.Label==1),
                Failures=waves.Count(w=>w.Label==0),LossMass=ix.Sum(i=>weights[i])};
        }
        var all=Enumerable.Range(0,rows.Length).ToArray();var waveSet=rows.Select(r=>r.Row.Wave).ToHashSet();
        return new{Overall=Counts(all),Status=GlobalSupport(rows)?"Supported":"ExploratoryOnly",
            Source=days.Select(d=>new{d.Session.Date,d.Replay.SourceRows,d.Replay.InitializationSeeds,d.ReadyTicks,d.Unavailable,
                Waves=d.Replay.Waves.Count,Censored=d.Replay.Waves.Count(w=>!w.Label.HasValue),ExcludedNumeric=d.Replay.Waves.Count(w=>w.Label.HasValue&&!waveSet.Contains(w.Id.ToString())),
                MissingDc=d.Replay.Waves.Count(w=>!rows.Any(r=>r.Row.Wave==w.Id.ToString()&&r.Row.Dc))}),
            Cells=all.GroupBy(i=>WaveProtocol.Cell(rows[i].Row.StopDistance,rows[i].Row.TargetDistance)).Select(g=>new{Cell=g.Key,Counts=Counts(g)}),
            Direction=all.GroupBy(i=>rows[i].Snapshot.Direction).Select(g=>new{Direction=g.Key,Counts=Counts(g)}),
            EmaContext=all.GroupBy(i=>rows[i].Snapshot.Context).Select(g=>new{Context=g.Key,Counts=Counts(g)}),
            Adx=all.GroupBy(i=>rows[i].Snapshot.Raw[1]<.2?"Below20":rows[i].Snapshot.Raw[1]<.25?"20to25":"AtLeast25").Select(g=>new{Band=g.Key,Counts=Counts(g)}),
            Strength=all.GroupBy(i=>Math.Sign(rows[i].Snapshot.Raw[2])).Select(g=>new{ChangeSign=g.Key,Counts=Counts(g)}),
            Latch=all.GroupBy(i=>rows[i].Snapshot.Geometry[2]).Select(g=>new{Tightened=g.Key,Counts=Counts(g)}),
            RemainingTime=all.GroupBy(i=>rows[i].Snapshot.Geometry[4]<.25?"FinalQuarter":rows[i].Snapshot.Geometry[4]<.5?"SecondHalf":"FirstHalf").Select(g=>new{Band=g.Key,Counts=Counts(g)}),
            TerminalReasons=days.SelectMany(d=>d.Replay.Waves).GroupBy(w=>w.Reason).Select(g=>new{Reason=g.Key,Waves=g.Count()}),
            Bands=new[]{1,-1}.SelectMany(side=>new[]{true,false}.SelectMany(target=>new[]{"Tick","TwoTicks","Tenth","Quarter"}.Select(band=>
            {
                var ix=all.Where(i=>rows[i].Snapshot.Direction==side&&InBand(rows[i].Snapshot,target,band)).ToArray();
                int n=ix.Select(i=>rows[i].Row.Wave).Distinct().Count(),sessions=ix.Select(i=>rows[i].Row.Session).Distinct().Count();
                return new{Direction=side,Target=target,Band=band,Counts=Counts(ix),Status=n>=50&&sessions>=10?"Supported":"InsufficientSupport",
                    MissingOrSkippedWaves=days.SelectMany(d=>d.Replay.Waves).Count(w=>w.Direction==side)-n};
            })))};
    }
    static bool InBand(DynamicSnapshot s,bool target,string band)
    {
        var normalized=s.Geometry[target?1:0];var absolute=target?Math.Abs(s.WaveGeometry.ProjectedExtension!.Value-s.Price):Math.Abs(s.Price-s.WaveGeometry.Stop.Stop);
        return band switch{"Tick"=>absolute<=.25m,"TwoTicks"=>absolute<=.5m,"Tenth"=>normalized<=.1,"Quarter"=>normalized<=.25,_=>false};
    }
    static AuditResult Audit(WaveExperiment e,Session[] sessions,HmmFitResult hmm,double[] omega,FamilyArtifact[] models,
        Dictionary<DateOnly,Day> days,string output,string prefix,bool traces)
    {
        var metrics=models.ToDictionary(m=>m.Family,_=>new TickMetrics());var coverage=new Dictionary<string,long>();
        var censoredRanges=models.ToDictionary(m=>m.Family,_=>new Dictionary<string,(double Min,double Max,long Count)>());
        SampleReason[] predicates=[SampleReason.TargetTick,SampleReason.TargetTwoTicks,SampleReason.TargetTenth,SampleReason.TargetQuarter,
            SampleReason.StopTick,SampleReason.StopTwoTicks,SampleReason.StopTenth,SampleReason.StopQuarter];
        var boundary=predicates.ToDictionary(p=>p,_=>models.ToDictionary(m=>m.Family,_=>new TickMetrics()));
        var examples=sessions.SelectMany(s=>days[s.Date].Replay.Waves).Where(w=>w.Label.HasValue).OrderBy(w=>w.DcNs)
            .GroupBy(w=>(w.Direction,w.Label)).Select(g=>g.First().Id.ToString()).ToHashSet();
        var inspected=sessions.SelectMany(s=>days[s.Date].Replay.Waves).Where(w=>w.Session=="2025-11-24").OrderBy(w=>w.DcNs).Take(2).Select(w=>w.Id.ToString());examples.UnionWith(inspected);
        using var writer=traces?new StreamWriter(Path.Combine(output,prefix+"-full-waves.jsonl")):null;
        foreach(var s in sessions)
        {
            var clock=Clock(hmm,omega);var union=new SnapshotUnion();var waves=days[s.Date].Replay.Waves.ToDictionary(w=>w.Id.ToString());long ready=0,censored=0;
            Replay(e,s,frame=>
            {
                if(traces&&frame.ClosedWave is {} closed&&examples.Contains(closed.Id.ToString()))writer!.WriteLine(JsonSerializer.Serialize(new{Role="Terminal",Wave=closed,Tick=frame.Tick},Compact));
                var snapshot=clock.Observe(frame,s.OpenNs);if(snapshot is null)return;ready++;
                var wave=waves[snapshot.Wave];var logits=models.Select(m=>Predict(m,snapshot.Features(m.Family))).ToArray();
                var flags=union.Select(snapshot);
                if(wave.Label is {} y)
                {
                    for(int i=0;i<models.Length;i++)
                    {
                        metrics[models[i].Family].Add(snapshot.Session,snapshot.Wave,logits[i],y);
                        foreach(var predicate in predicates)if(flags.HasFlag(predicate))boundary[predicate][models[i].Family].Add(snapshot.Session,snapshot.Wave,logits[i],y);
                    }
                }
                else
                {
                    censored++;for(int i=0;i<models.Length;i++){var p=OutcomeMath.Sigmoid(logits[i]);var map=censoredRanges[models[i].Family];
                        map[snapshot.Wave]=map.TryGetValue(snapshot.Wave,out var prior)?(Math.Min(p,prior.Min),Math.Max(p,prior.Max),prior.Count+1):(p,p,1);}
                }
                if(traces&&examples.Contains(snapshot.Wave))writer!.WriteLine(JsonSerializer.Serialize(new{Role="Forecast",Snapshot=snapshot,
                    Predictions=models.Select((m,i)=>new{m.Family,Logit=logits[i],Probability=OutcomeMath.Sigmoid(logits[i])}),Observed=wave.Label,TerminalReason=wave.Reason},Compact));
            });
            coverage[$"{s.Date:yyyy-MM-dd}:Ready"]=ready;coverage[$"{s.Date:yyyy-MM-dd}:Censored"]=censored;coverage[$"{s.Date:yyyy-MM-dd}:Unavailable"]=clock.Unavailable;
            Console.WriteLine($"R3/R4 {prefix} {s.Date}: {ready} real-tick forecasts, {clock.Count} native updates.");
        }
        var labelRows=Rows(sessions.Select(s=>days[s.Date]));
        var auditModels=models.Select(m=>
        {
            var tick=metrics[m.Family];var total=tick.Total;var primary=Score(prefix,m,labelRows) with{TickBrier=total.Mass>0?total.MeanBrier:null,TickLogLoss=total.Mass>0?total.MeanLoss:null};
            return new ModelAudit(m.Family,primary,total,tick.Sessions,tick.Calibration,WaveSelection.Variation(tick.Ranges),Quantiles(tick.Ranges),
                Quantiles(censoredRanges[m.Family].Values.Where(v=>v.Count>=2).Select(v=>v.Max-v.Min).ToArray()),
                new Dictionary<string,MetricInterval>{{"Brier",tick.Bootstrap("Brier")},{"LogLoss",tick.Bootstrap("LogLoss")},{"ECE",tick.Bootstrap("ECE")}},
                metrics.TryGetValue(HeadFamily.Rate,out var rate)?TickMetrics.PairedBrier(tick,rate):null);
        }).ToArray();
        return new(WaveProtocol.RealClock,prefix,coverage,examples.Order().ToArray(),auditModels,
            predicates.Select(predicate=>(object)new{Predicate=predicate,Models=models.Select(m=>new{m.Family,Metrics=boundary[predicate][m.Family].Total,
                Calibration=boundary[predicate][m.Family].Calibration,Status=boundary[predicate][m.Family].Total.Mass>0?"DescriptiveFirstVisit":"InsufficientEvidence"})}).ToArray());
    }
    static double[] Quantiles(double[] a){if(a.Length==0)return [];Array.Sort(a);return new[]{0.0,.25,.5,.75,1}.Select(q=>{var x=q*(a.Length-1);int i=(int)x;return a[i]+(x-i)*(a[Math.Min(i+1,a.Length-1)]-a[i]);}).ToArray();}
    static object Influence(Labelled[] rows,FamilyArtifact[] models)=>models.Select(m=>new{m.Family,m.Fit.Intercept,m.Fit.Coefficients,
        CoefficientNorm=Math.Sqrt(m.Fit.Coefficients.Sum(x=>x*x)),Range=Quantiles(rows.Select(r=>OutcomeMath.Sigmoid(Predict(m,r.Snapshot.Features(m.Family)))).ToArray()),
        Examples=rows.Take(3).Select(r=>new{r.Snapshot.Source,Inputs=r.Snapshot.Features(m.Family),Transformed=m.Transform.Apply(r.Snapshot.Features(m.Family)),
            Contributions=m.Transform.Apply(r.Snapshot.Features(m.Family)).Select((x,i)=>x*m.Fit.Coefficients[i]).ToArray(),Logit=Predict(m,r.Snapshot.Features(m.Family))})});
    static readonly JsonSerializerOptions Compact=new(Json){WriteIndented=false};
    static void Write(string output,string name,object value)=>File.WriteAllText(Path.Combine(output,name),JsonSerializer.Serialize(value,Json));
    static string[] Sources()=>Directory.EnumerateFiles("research","*",SearchOption.AllDirectories)
        .Where(p=>p.EndsWith(".cs",StringComparison.Ordinal)||p.EndsWith(".csproj",StringComparison.Ordinal))
        .Where(p=>!p.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar)&&!p.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar))
        .Order(StringComparer.Ordinal).Select(p=>$"{p.Replace('\\','/')}|{MarketReplay.Hash(p)}").ToArray();
}
