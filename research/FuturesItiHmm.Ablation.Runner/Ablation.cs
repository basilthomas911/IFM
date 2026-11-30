using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Research.FuturesItiHmm;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.Ablation;

public enum AblationVariant { G, GEMA, GADX, GBoth }
public static class AblationFeatures
{
    public static double[] Compose(AblationVariant variant,DynamicSnapshot s)
    {
        if(s.Raw.Length!=7||s.Geometry.Length!=5||s.Direction is not(-1 or 1)
            ||s.Raw.Any(x=>!double.IsFinite(x))||s.Geometry[0]<=0||s.Geometry[1]<=0)
            throw new ArgumentException("Ready causal snapshot with positive geometry required.");
        var r=Math.Log(s.Geometry[0])-Math.Log(s.Geometry[1]);
        var ema1=s.Direction*s.Raw[4];var ema2=s.Direction*s.Raw[5];
        double[] ema=[ema1,ema2,ema1>0&&ema2>0?1:0,ema1<0&&ema2<0?1:0];
        double[] adx=[s.Raw[1],s.Raw[2],s.Direction*s.Raw[3]];
        return variant switch{AblationVariant.G=>[r],AblationVariant.GEMA=>[r,..ema],AblationVariant.GADX=>[r,..adx],
            AblationVariant.GBoth=>[r,..ema,..adx],_=>throw new ArgumentException("Unknown ablation variant.")};
    }
    public static int[] Continuous(AblationVariant variant)=>variant switch{AblationVariant.G=>[0],AblationVariant.GEMA=>[0,1,2],
        AblationVariant.GADX=>[0,1,2,3],AblationVariant.GBoth=>[0,1,2,5,6,7],_=>throw new ArgumentException("Unknown variant.")};
    public static string[] Names(AblationVariant variant)
    {
        string[] ema=["alignedEma20_50Gap","alignedEma50_200Gap","alignedEmaStack","opposedEmaStack"];
        string[] adx=["adxStrength","adxChange","alignedDiBalance"];
        return variant switch{AblationVariant.G=>["logStopTargetRatio"],AblationVariant.GEMA=>["logStopTargetRatio",..ema],
            AblationVariant.GADX=>["logStopTargetRatio",..adx],AblationVariant.GBoth=>["logStopTargetRatio",..ema,..adx],_=>throw new ArgumentException("Unknown variant.")};
    }
}
public sealed record AblationModel(AblationVariant Variant,string[] Columns,FeatureTransform Transform,HeadFit Fit)
{
    public double Logit(DynamicSnapshot snapshot)=>OutcomeHead.Logit(Fit,Transform.Apply(AblationFeatures.Compose(Variant,snapshot)));
}
public sealed record AblationSample(DynamicSnapshot Snapshot,SampleReason Reasons);
public sealed record AblationDay(DateOnly Date,long ReadyTicks,long Unavailable,AblationSample[] Samples,ReplayWave[] Waves,string SourceHash);
public sealed record AblationRow(DynamicSnapshot Snapshot,int Label)
{
    public WaveRow WeightRow=>Snapshot.Row(Label);
    public HeadRow Head(AblationVariant variant)=>new(Snapshot.Wave,Snapshot.Session,Snapshot.Dc,Label,AblationFeatures.Compose(variant,Snapshot));
}
public sealed record AblationScore(MetricSums Dc,MetricSums PhaseLater,double JointBrier,double JointLogLoss,
    int Waves,int Sessions,int Snapshots);
public sealed record AblationCandidateFold(AblationVariant Variant,double Lambda,string Fold,string Status,
    AblationModel? Model,AblationScore? Score,string? Error);
public sealed record AblationCandidate(AblationVariant Variant,double Lambda,bool Eligible,
    double? MeanJointBrier,double? MeanJointLogLoss,AblationCandidateFold[] Folds);
public sealed record AblationArtifact(string Schema,AblationVariant Variant,double SelectedLambda,
    string ExperimentHash,string ProtocolHash,string Runtime,string[] InputHashes,string[] CodeHashes,
    AblationModel Model,int FinalTrainingWaves,int FinalTrainingSnapshots,string Scope);

public static class AblationRunner
{
    public const string Schema="WaveIndicatorAblation/v1";
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=true,RespectRequiredConstructorParameters=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
    public static readonly JsonSerializerOptions Compact=new(Json){WriteIndented=false};
    public static AblationModel Train(AblationVariant variant,double lambda,AblationRow[] training)
    {
        var weights=WaveProtocol.Weights(training.Select(r=>r.WeightRow).ToArray(),true);
        var raw=training.Select(r=>r.Head(variant)).ToArray();var transform=WaveProtocol.Transform(raw,weights,AblationFeatures.Continuous(variant));
        var rows=raw.Select(r=>r with{Features=transform.Apply(r.Features)}).ToArray();
        var fit=WeightedHead.Fit(rows,weights,lambda,true);
        return new(variant,AblationFeatures.Names(variant),transform,fit.Fit);
    }
    public static AblationScore Score(AblationModel model,AblationRow[] rows)
    {
        var dc=rows.Where(r=>r.Snapshot.Dc).ToArray();var later=rows.Where(r=>!r.Snapshot.Dc).ToArray();
        if(dc.Length==0||later.Length==0)throw new InvalidOperationException("InsufficientValidation: both primary panels required.");
        var a=Metrics(model,dc,Enumerable.Repeat(1.0,dc.Length).ToArray());
        var b=Metrics(model,later,WaveProtocol.Weights(later.Select(r=>r.WeightRow).ToArray(),false));
        return new(a,b,(a.MeanBrier+b.MeanBrier)/2,(a.MeanLoss+b.MeanLoss)/2,
            rows.Select(r=>r.Snapshot.Wave).Distinct().Count(),rows.Select(r=>r.Snapshot.Session).Distinct().Count(),rows.Length);
    }
    static MetricSums Metrics(AblationModel model,AblationRow[] rows,double[] weights)
    {
        var metrics=new TickMetrics();for(int i=0;i<rows.Length;i++)metrics.Add(rows[i].Snapshot.Session,rows[i].Snapshot.Wave,
            model.Logit(rows[i].Snapshot),rows[i].Label,weights[i]);return metrics.Total;
    }
    public static AblationCandidate Select(AblationCandidate[] candidates)
    {
        var eligible=candidates.Where(c=>c.Eligible).OrderBy(c=>c.Lambda).ToArray();
        if(eligible.Length==0)throw new InvalidOperationException("NoEligibleCandidate");
        var best=eligible[0];foreach(var c in eligible.Skip(1))
        {
            var b=c.MeanJointBrier!.Value-best.MeanJointBrier!.Value;var l=c.MeanJointLogLoss!.Value-best.MeanJointLogLoss!.Value;
            if(b < -1e-10||Math.Abs(b)<=1e-10&&(l < -1e-10||Math.Abs(l)<=1e-10&&c.Lambda>best.Lambda))best=c;
        }
        return best;
    }
    public static int Run(AblationVariant variant,string snapshots,string manifestPath,string output)
    {
        var manifest=JsonSerializer.Deserialize<WaveExperiment>(File.ReadAllBytes(manifestPath),WaveExperiment.Json)??throw new InvalidDataException("Missing experiment.");manifest.Validate();
        var allowed=Path.GetFullPath(".test-results")+Path.DirectorySeparatorChar;output=Path.GetFullPath(output);
        if(!output.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output))throw new InvalidOperationException("New isolated .test-results output required.");
        Directory.CreateDirectory(output);
        var paths=Directory.GetFiles(snapshots,"snapshots-*.json").Order(StringComparer.Ordinal).ToArray();
        var hashes=paths.Select(p=>$"{Path.GetFileName(p)}|{MarketReplay.Hash(p)}").ToArray();
        const string frozenProtocolPath="research/pilots/indicator-ablation-v1/protocol.json";
        using var frozen=JsonDocument.Parse(File.ReadAllBytes(frozenProtocolPath));var protocol=frozen.RootElement;
        var definition=protocol.GetProperty("Variants").GetProperty(variant.ToString());
        if(protocol.GetProperty("ExperimentSha256").GetString()!=MarketReplay.Hash(manifestPath)
            ||!definition.GetProperty("Columns").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(AblationFeatures.Names(variant))
            ||!definition.GetProperty("Continuous").EnumerateArray().Select(v=>v.GetInt32()).SequenceEqual(AblationFeatures.Continuous(variant))
            ||!protocol.GetProperty("Lambdas").EnumerateArray().Select(v=>v.GetDouble()).SequenceEqual(WaveProtocol.Lambdas)
            ||protocol.GetProperty("Snapshots").EnumerateObject().Count()!=paths.Length)
            throw new InvalidDataException("Frozen ablation protocol differs from runner/data.");
        foreach(var path in paths)if(protocol.GetProperty("Snapshots").GetProperty(Path.GetFileName(path)).GetString()!=MarketReplay.Hash(path))
            throw new InvalidDataException("Frozen snapshot hash differs.");
        var frozenProtocolHash=MarketReplay.Hash(frozenProtocolPath);
        // Written before fitting; deliberately independent of HMM and combined EMA/ADX Context.
        Write(output,"protocol.json",new{Schema,FrozenProtocolHash=frozenProtocolHash,Variant=variant,Geometry="ln(normalizedStopClearance)-ln(normalizedTargetGap); slope>=0",
            Ema="5-minute EMA20/50/200 signed ATR-normalized gaps and pure aligned/opposed stack flags; mixed reference; no ADX-derived Context",
            Adx="1-minute OHLC ADX/100, adjacent ready change/100, wave-aligned DI balance",
            Columns=AblationFeatures.Names(variant),Continuous=AblationFeatures.Continuous(variant),WaveProtocol.Lambdas,
            Weighting=WaveProtocol.Weighting,SnapshotClock=WaveProtocol.SnapshotClock,
            Selection="All three forward folds; joint half DC/half phase-later Brier, then log loss, tie 1e-10, larger lambda; any failed fold excludes candidate",
            HMM=false,ExtraCovariates=false,FreshEvaluation=false,manifest.Folds,manifest.FinalHead,InputHashes=hashes,
            ExperimentHash=MarketReplay.Hash(manifestPath)});
        var days=new Dictionary<DateOnly,AblationRow[]>();
        foreach(var path in paths)
        {
            var day=JsonSerializer.Deserialize<AblationDay>(File.ReadAllBytes(path),Json)??throw new InvalidDataException("Missing snapshots.");
            if(days.ContainsKey(day.Date))throw new InvalidDataException("Multiple HMM snapshot bundles for one date; choose a single frozen bundle.");
            var session=manifest.Development.Single(s=>s.Date==day.Date);if(day.SourceHash!=session.TickSha256)throw new InvalidDataException("Source hash mismatch.");
            var labels=day.Waves.ToDictionary(w=>w.Id.ToString());
            var rows=day.Samples.Where(s=>labels[s.Snapshot.Wave].Label.HasValue).Select(s=>new AblationRow(s.Snapshot,labels[s.Snapshot.Wave].Label!.Value)).ToArray();
            foreach(var row in rows)
            {
                var wave=labels[row.Snapshot.Wave];
                if(row.Snapshot.AtNs>wave.TerminalNs||wave.TerminalSourceId is {} id&&row.Snapshot.Order>=long.Parse(id[(id.LastIndexOf(':')+1)..],CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Terminal/post-terminal row in input cohort.");
            }
            days.Add(day.Date,rows);
        }
        var folds=new List<AblationCandidateFold>();
        foreach(var fold in manifest.Folds)
        {
            var training=fold.Head.SelectMany(d=>days[d]).ToArray();var validation=fold.Validation.SelectMany(d=>days[d]).ToArray();
            foreach(var lambda in WaveProtocol.Lambdas)
            {
                AblationCandidateFold candidate;
                try
                {
                    var model=Train(variant,lambda,training);
                    candidate=model.Fit.Converged?new(variant,lambda,fold.Id,"Converged",model,Score(model,validation),null):
                        new(variant,lambda,fold.Id,"Nonconverged",model,null,"Frozen iteration/convergence limit not met.");
                }
                catch(Exception e)when(e is ArgumentException or ArithmeticException or InvalidOperationException)
                {candidate=new(variant,lambda,fold.Id,"Failed",null,null,e.Message);}
                folds.Add(candidate);Write(output,$"candidate-{fold.Id}-{lambda.ToString("G",CultureInfo.InvariantCulture)}.json",candidate);
                Console.WriteLine($"{variant}/{fold.Id}/{lambda:G}: {candidate.Status}, iterations {candidate.Model?.Fit.Iterations}, joint Brier {candidate.Score?.JointBrier}");
            }
        }
        var candidates=WaveProtocol.Lambdas.Select(lambda=>
        {
            var group=folds.Where(f=>f.Lambda==lambda).ToArray();var valid=group.Length==manifest.Folds.Length&&group.All(f=>f.Status=="Converged"&&f.Score is not null);
            return new AblationCandidate(variant,lambda,valid,valid?group.Average(f=>f.Score!.JointBrier):null,
                valid?group.Average(f=>f.Score!.JointLogLoss):null,group);
        }).ToArray();
        var selected=Select(candidates);Write(output,"selection.json",new{Schema,Variant=variant,Selected=selected,Candidates=candidates});
        var finalRows=manifest.FinalHead.SelectMany(d=>days[d]).ToArray();var final=Train(variant,selected.Lambda,finalRows);
        if(!final.Fit.Converged)throw new InvalidOperationException("FinalRefitFailed: no fallback/reselection.");
        var code=Directory.GetFiles("research/FuturesItiHmm.Ablation.Runner","*.cs").Order(StringComparer.Ordinal).Select(p=>$"{p.Replace('\\','/')}|{MarketReplay.Hash(p)}").ToArray();
        var artifact=new AblationArtifact(Schema,variant,selected.Lambda,MarketReplay.Hash(manifestPath),frozenProtocolHash,
            Environment.Version.ToString(),hashes,code,final,finalRows.Select(r=>r.Snapshot.Wave).Distinct().Count(),finalRows.Length,
            "Research-only development comparison; no fresh validation, HMM, production integration or trading decisions.");
        Write(output,"model.json",artifact);
        Write(output,"result.json",new{Schema,Variant=variant.ToString(),SelectedLambda=selected.Lambda,
            SelectedFolds=selected.Folds.Select(f=>new{f.Fold,f.Model!.Transform,f.Model.Fit}),
            Final=new{final.Transform,final.Fit}});
        using(var writer=new StreamWriter(Path.Combine(output,"validation-predictions.jsonl")))
        foreach(var fold in manifest.Folds)
        {
            var model=selected.Folds.Single(f=>f.Fold==fold.Id).Model!;
            foreach(var row in fold.Validation.SelectMany(d=>days[d]))
            {
                var s=row.Snapshot;var z=model.Logit(s);
                writer.WriteLine(JsonSerializer.Serialize(new{Fold=fold.Id,s.Source,s.Wave,s.Session,s.Order,s.Dc,s.Native,
                    row.Label,StopDistance=s.Geometry[0],TargetDistance=s.Geometry[1],Features=AblationFeatures.Compose(variant,s),Logit=z,Probability=OutcomeMath.Sigmoid(z)},Compact));
            }
        }
        Write(output,"summary.json",new{Schema,Variant=variant,SelectedLambda=selected.Lambda,selected.MeanJointBrier,selected.MeanJointLogLoss,
            FoldScores=selected.Folds.Select(f=>new{f.Fold,f.Score}),EligibleCandidates=candidates.Count(c=>c.Eligible),
            artifact.FinalTrainingWaves,artifact.FinalTrainingSnapshots,ResearchOnly=true,FreshEvaluation=false,ModelHash=MarketReplay.Hash(Path.Combine(output,"model.json"))});
        Console.WriteLine($"{variant} complete; lambda {selected.Lambda:G}; mean joint Brier {selected.MeanJointBrier:G17}.");return 0;
    }
    static void Write(string folder,string name,object value)=>File.WriteAllText(Path.Combine(folder,name),JsonSerializer.Serialize(value,Json));
}
