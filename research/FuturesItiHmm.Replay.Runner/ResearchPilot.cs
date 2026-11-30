using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Research.FuturesItiHmm;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

static class ResearchPilot
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static int Fit(string manifestPath,string replayDirectory,string hmmReportPath,string output)
    {
        try
        {
            var manifest=Read<Manifest>(manifestPath);manifest.Validate(); NewDirectory(output);
            using var document=JsonDocument.Parse(File.ReadAllBytes(hmmReportPath)); var root=document.RootElement;
            if(root.GetProperty("Status").GetString()!="Converged") throw new InvalidDataException("HMM ModelFitFailed.");
            var parameters=root.GetProperty("Parameters").Deserialize<ParameterData>(Json)!;
            var means=root.GetProperty("Standardizer").GetProperty("Means").Deserialize<double[]>(Json)!;
            var scales=root.GetProperty("Standardizer").GetProperty("Scales").Deserialize<double[]>(Json)!;
            var selected=root.GetProperty("SelectedSeed").GetUInt64(); var model=parameters.Model();
            if(model.StateCount!=3||model.ContinuousDimension!=7) throw new InvalidDataException("Market HMM must be K3 D7.");
            var hmmSegments=Load("HmmTraining").Select(r=>(IReadOnlyList<HmmObservation>)r.Events.Select(e=>new HmmObservation(e.CanonicalEvent,e.Context,e.Raw,e.Mask)).ToArray()).ToArray();
            var refit=HmmTrainer.Fit(hmmSegments);
            if(refit.Model is null||refit.Selected!.Seed!=selected||JsonSerializer.Serialize(ParameterData.From(refit.Model),Json)!=JsonSerializer.Serialize(parameters,Json)
                ||!means.SequenceEqual(refit.Standardizer.Means)||!scales.SequenceEqual(refit.Standardizer.Scales))
                throw new InvalidDataException("HMM report does not reproduce default training on the locked earlier partition.");
            // This method never opens a Test replay file. Selection and transforms use earlier partitions only.
            var trainingReplays=Load("HeadTraining").ToArray();
            var training=trainingReplays.SelectMany(x=>Filter(x,model,means,scales)).ToArray();
            var validation=Load("Validation").SelectMany(x=>Filter(x,model,means,scales)).ToArray();
            var rows=training.Where(x=>x.HeadRow is not null).Select(x=>x.HeadRow!).ToArray();
            var anchors=validation.Where(x=>x.HeadRow?.DcAnchor==true).Select(x=>x.HeadRow!).ToArray();
            if(anchors.Length==0)throw new InvalidOperationException("InsufficientValidation: no common initial DC anchors.");
            var transform=FeatureTransform.Fit(rows,HeadSchema.Continuous);
            HeadRow DirectRow(Filtered f) => f.HeadRow! with { Features=HeadSchema.Direct(f.HeadRow!.Features,f.Event.Raw[3],f.Event.Raw[6]) };
            var directRaw=training.Where(x=>x.HeadRow is not null).Select(DirectRow).ToArray();
            var directAnchors=validation.Where(x=>x.HeadRow?.DcAnchor==true).Select(DirectRow).ToArray();
            if(!anchors.Select(r=>r.Wave).SequenceEqual(directAnchors.Select(r=>r.Wave)))throw new InvalidDataException("Validation cohort differs.");
            var directTransform=FeatureTransform.Fit(directRaw,HeadSchema.DirectContinuous);
            HeadRow[] Apply(HeadRow[] r,FeatureTransform t)=>r.Select(x=>x with{Features=t.Apply(x.Features)}).ToArray();
            var train=Apply(rows,transform); var val=Apply(anchors,transform);
            var directTrain=Apply(directRaw,directTransform); var directVal=Apply(directAnchors,directTransform);
            double[] lambdas=[.001,.01,.1,1,10];
            var heads=lambdas.Select(l=>OutcomeHead.Fit(train,l)).ToArray();
            var directs=lambdas.Select(l=>OutcomeHead.Fit(directTrain,l)).ToArray();
            var head=ResearchMetrics.Select(heads,val); var direct=ResearchMetrics.Select(directs,directVal);
            var waveLabels=trainingReplays.SelectMany(r=>r.Waves).Where(w=>w.Label.HasValue).Select(w=>w.Label!.Value).ToArray();
            var rate=(waveLabels.Sum()+1.0)/(waveLabels.Length+2.0); var rateLogit=Math.Log(rate)-OutcomeMath.Log1P(-rate);
            var sources=SourceFiles().Select(path=>$"{path.Replace('\\','/')}|{MarketReplay.Hash(path)}").ToArray();
            var artifact=new ResearchArtifact("FuturesItiHmmResearch/v1",MarketReplay.Hash(manifestPath),
                MarketReplay.Hash("Documents/system/Futures-ITI-Signal-HMM-Design-v0.1.md"),
                MarketReplay.Hash("Documents/system/Futures-ITI-Signal-HMM-Research-Specification-v0.1.md"),
                Environment.Version.ToString(),selected,parameters,means,scales,HeadSchema.Names.ToArray(),
                HeadSchema.Names.Skip(2).Concat(["rawDi","elapsed"]).ToArray(),transform,directTransform,head,direct,rateLogit,.7,sources,
                File.ReadAllText(manifestPath),"HMM seeds 11/29/47; defaults 200/5/1e-6/1e-8; head L-BFGS memory10 Armijo1e-4 backtrack0.5 max1000 gradient1e-6; lambda .001/.01/.1/1/10; training 1/N per wave; validation common initial DC anchors w1; head transforms population unweighted snapshots, floor1e-6; bootstrap System.Random/.NET10 seed20261129 2000 repetitions; high p>=0.7 locked before test.",
                ["direction","adx_1m","adx_change_1m","di_balance_1m","ema_20_50_gap","ema_50_200_gap","elapsed"],
                ["DC","Extreme","Reversal","OvershootExtended","OvershootReversal","Trending"],
                ["StronglyBullish","StronglyBearish","RangeboundCandidate","Transitional","Unknown"]);
            var artifactPath=Path.Combine(output,"model.json");artifact.Save(artifactPath);var loaded=ResearchArtifact.Load(artifactPath);
            double maxDifference=0;
            foreach(var f in training.Concat(validation).Where(x=>x.HeadRow is not null))
            {
                var a=OutcomeHead.Logit(head,transform.Apply(f.HeadRow!.Features));
                var b=OutcomeHead.Logit(loaded.Head,loaded.HeadTransform.Apply(f.HeadRow.Features));maxDifference=Math.Max(maxDifference,Math.Abs(a-b));
            }
            if(maxDifference>1e-10)throw new InvalidDataException("Reload score parity failed.");
            Write(output,"fit-report.json",new{ResearchOnly=true,Status="Fitted",ManifestSha256=artifact.ManifestSha256,
                HeadCandidates=heads,DirectCandidates=directs,SelectedHeadLambda=head.Lambda,SelectedDirectLambda=direct.Lambda,
                TrainingForecasts=rows.Length,TrainingWaves=waveLabels.Length,ValidationDcAnchors=anchors.Length,
                HistoricalRate=rate,MaximumReloadLogitDifference=maxDifference,TestFilesOpened=false,ArtifactSha256=MarketReplay.Hash(artifactPath)});
            WriteTrace(output,"training-trace.json",training,artifact);WriteTrace(output,"validation-trace.json",validation,artifact);
            Console.WriteLine($"Research fit complete: {rows.Length} snapshots/{waveLabels.Length} waves; {anchors.Length} common validation anchors; lambdas {head.Lambda}/{direct.Lambda}. Test files unopened.");
            return 0;
            IEnumerable<ReplayResult> Load(string role)
            {
                foreach(var session in manifest.Sessions.Where(s=>s.Role==role))
                { var r=Read<ReplayResult>(Path.Combine(replayDirectory,$"{session.Date:yyyy-MM-dd}.json")); Verify(r,session); yield return r; }
            }
        }
        catch(Exception e)when(e is ArgumentException or IOException or InvalidOperationException or ArithmeticException or JsonException)
        {Console.Error.WriteLine($"ResearchFitBlocked: {e.Message}");return 1;}
    }

    public static int Evaluate(string manifestPath,string replayDirectory,string artifactPath,string output)
    {
        try
        {
            var manifest=Read<Manifest>(manifestPath);manifest.Validate();var a=ResearchArtifact.Load(artifactPath);
            if(a.ManifestSha256!=MarketReplay.Hash(manifestPath))throw new InvalidDataException("Artifact/locked split mismatch.");
            foreach(var source in a.SourceHashes)
            {var split=source.LastIndexOf('|');if(MarketReplay.Hash(source[..split])!=source[(split+1)..])throw new InvalidDataException("Fitted source version changed; cannot evaluate.");}
            NewDirectory(output);var model=a.Parameters.Model();var loaded=ResearchArtifact.Load(artifactPath);var records=new List<Filtered>();
            foreach(var s in manifest.Sessions.Where(s=>s.Role=="Test"))
            {
                var replay=Read<ReplayResult>(Path.Combine(replayDirectory,$"{s.Date:yyyy-MM-dd}.json"));Verify(replay,s);
                var f=Filter(replay,model,a.HmmMeans,a.HmmScales).ToArray();
                var check=Filter(replay,loaded.Parameters.Model(),loaded.HmmMeans,loaded.HmmScales).ToArray();
                for(int i=0;i<f.Length;i++)
                    if(f[i].Forward.Alpha.Zip(check[i].Forward.Alpha,(x,y)=>Math.Abs(x-y)).Max()>1e-10)
                        throw new InvalidDataException("Reload forward parity failed.");
                records.AddRange(f);
            }
            var scores=records.Where(f=>f.HeadRow is not null).Select(f=>Score(f,a)).ToArray();
            var panels=Enumerable.Range(0,3).Select(i=>new{Model=i==0?"HMMHead":i==1?"Direct":"HistoricalRate",
                Dc=ResearchMetrics.Panel(scores,i,true),Later=ResearchMetrics.Panel(scores,i,false),
                DcUncertainty=ResearchMetrics.BootstrapMetrics(scores,i,true),LaterUncertainty=ResearchMetrics.BootstrapMetrics(scores,i,false)}).ToArray();
            var cohorts=new List<object>();
            foreach(var dc in new[]{true,false})
                foreach(var group in new[]{"All","HighP","LowerP","Up","Down","Bull","Bear","Range","Transitional","ADXBelow20","ADX20To25","ADXAtLeast25"})
                {
                    var selected=scores.Where(r=>group switch{
                        "HighP"=>OutcomeMath.Sigmoid(r.Logits[0])>=a.HighProbabilityThreshold,
                        "LowerP"=>OutcomeMath.Sigmoid(r.Logits[0])<a.HighProbabilityThreshold,"Up"=>r.Direction==1,"Down"=>r.Direction==-1,
                        "Bull"=>r.Context==0,"Bear"=>r.Context==1,"Range"=>r.Context==2,"Transitional"=>r.Context==3,
                        "ADXBelow20"=>r.Adx<.20,"ADX20To25"=>r.Adx>=.20&&r.Adx<.25,"ADXAtLeast25"=>r.Adx>=.25,_=>true}).ToArray();
                    var metrics=Enumerable.Range(0,3).Select(i=>ResearchMetrics.Panel(selected,i,dc)).ToArray();
                    cohorts.Add(new{Panel=dc?"DC":"Later",Cohort=group,Status=metrics[0].Waves<30?"InsufficientEvidenceForReliableCohortClaim":"DescriptiveOnly",Metrics=metrics});
                }
            var intervals=new[]{new{Comparison="HMM minus direct",Dc=ResearchMetrics.BootstrapBrierDifference(scores,1,true),Later=ResearchMetrics.BootstrapBrierDifference(scores,1,false)},
                new{Comparison="HMM minus rate",Dc=ResearchMetrics.BootstrapBrierDifference(scores,2,true),Later=ResearchMetrics.BootstrapBrierDifference(scores,2,false)}};
            var high=scores.Where(r=>r.DcAnchor&&OutcomeMath.Sigmoid(r.Logits[0])>=a.HighProbabilityThreshold).ToArray();
            var low=scores.Where(r=>r.DcAnchor&&OutcomeMath.Sigmoid(r.Logits[0])<a.HighProbabilityThreshold).ToArray();
            var improves=panels.Skip(1).All(p=>panels[0].Dc.Brier<p.Dc.Brier&&panels[0].Later.Brier<p.Later.Brier);
            var conclusion=high.Length==0||low.Length==0?"Insufficient evidence for the locked high-probability cohort":
                improves&&high.Average(r=>r.Label)>low.Average(r=>r.Label)?"Favorable exploratory signal; requires new confirmatory data":"No demonstrated advantage";
            Write(output,"pilot-report.json",new{ResearchOnly=true,Status="Evaluated",Conclusion=conclusion,
                a.ManifestSha256,ArtifactSha256=MarketReplay.Hash(artifactPath),a.SelectedSeed,a.HighProbabilityThreshold,
                AcceptedEvents=records.Count,NumericForecasts=scores.Length,NumericDcAnchors=scores.Count(r=>r.DcAnchor),NumericLaterSnapshots=scores.Count(r=>!r.DcAnchor),
                Unavailable=records.Where(f=>f.HeadRow is null).GroupBy(f=>f.Event.Unavailable??"TerminalOrCensored").ToDictionary(g=>g.Key,g=>g.Count()),
                Waves=records.Where(f=>f.Wave is not null).Select(f=>f.Wave!).DistinctBy(w=>w.Id).ToArray(),Panels=panels,Cohorts=cohorts,DescriptiveBrierDifferences=intervals});
            WriteTrace(output,"test-trace.json",records,a);Write(output,"scores.json",scores);
            Console.WriteLine($"Research pilot evaluated: {scores.Length} numeric snapshots; report includes both panels, all cohorts, baselines and descriptive uncertainty.");return 0;
        }
        catch(Exception e)when(e is ArgumentException or IOException or InvalidOperationException or ArithmeticException or JsonException)
        {Console.Error.WriteLine($"ResearchEvaluationBlocked: {e.Message}");return 1;}
    }

    static IEnumerable<Filtered> Filter(ReplayResult replay,HmmParameters model,double[] means,double[] scales)
        =>CausalReplayFilter.Filter(replay,model,means,scales);
    static ScoredRow Score(Filtered f,ResearchArtifact a)
    {
        var r=f.HeadRow!;
        return new(r.Wave,r.Session,r.DcAnchor,r.Label,Forecast(f,a),f.Event.Direction,f.Event.Context,f.Event.Raw[1]);
    }
    static double[] Forecast(Filtered f,ResearchArtifact a)
    {
        var full=a.HeadTransform.Apply(f.CausalHead!);var direct=a.DirectTransform.Apply(HeadSchema.Direct(f.CausalHead!,f.Event.Raw[3],f.Event.Raw[6]));
        return [OutcomeHead.Logit(a.Head,full),OutcomeHead.Logit(a.Direct,direct),a.RateLogit];
    }
    static void WriteTrace(string output,string name,IEnumerable<Filtered> records,ResearchArtifact a)
        =>Write(output,name,records.Select(f=>new{Source=f.Event,Standardized=f.Standardized.Continuous,Mask=f.Standardized.Observed,
            f.Forward.ObservationCount,f.Forward.LogEmission,f.Forward.Prior,f.Forward.LogAlpha,f.Forward.Alpha,
            f.Forward.LogEvidence,f.Forward.SequenceLogLikelihood,f.Forward.NextEventProbabilities,
            RawHead=f.CausalHead,Head=f.CausalHead is null?null:a.HeadTransform.Apply(f.CausalHead),
            Contributions=f.CausalHead is null?null:a.HeadTransform.Apply(f.CausalHead).Zip(a.Head.Coefficients,(x,b)=>x*b).ToArray(),
            Intercept=a.Head.Intercept,Forecast=f.CausalHead is null?null:Forecast(f,a),
            Probabilities=f.CausalHead is null?null:Forecast(f,a).Select(OutcomeMath.Sigmoid).ToArray(),EventualOutcome=f.Wave}));
    static void Verify(ReplayResult r,Session s)
    {if(r.TickHash!=s.TickSha256||r.WarmupHash!=s.WarmupSha256||r.Events.Any(e=>e.Session!=s.Date.ToString("yyyy-MM-dd")))throw new InvalidDataException("Replay/manifest provenance mismatch.");}
    static string[] SourceFiles()=>Directory.GetFiles("research/FuturesItiHmm","*.cs").Concat(Directory.GetFiles("research/FuturesItiHmm.Replay","*.cs"))
        .Concat(Directory.GetFiles("research/FuturesItiHmm.Replay.Runner","*.cs")).Concat([
        "TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Command/Model/FuturesItiSignalCompute.cs",
        "TomasAI.IFM.Domain.Trade/Futures/Position/Plan/Model/FuturesTrailingStopModel.cs",
        "TomasAI.IFM.Domain.MarketData.Analytics/FuturesEmaSignal/Command/Model/FuturesEmaAccumulator.cs",
        "TomasAI.IFM.Domain.MarketData.Analytics/FuturesAtrSignal/Command/Model/FuturesAtrWilderAccumulator.cs"]).Order().ToArray();
    static T Read<T>(string path)=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),Json)??throw new InvalidDataException("Missing research input.");
    static void NewDirectory(string path){if(Directory.Exists(path))throw new IOException("Fresh research output directory required.");Directory.CreateDirectory(path);}
    static void Write(string output,string name,object value)=>File.WriteAllText(Path.Combine(output,name),JsonSerializer.Serialize(value,Json));
}
