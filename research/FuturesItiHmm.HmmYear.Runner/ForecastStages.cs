using System.Globalization;
using TomasAI.IFM.Research.FuturesItiHmm.IndicatorYear;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

public sealed record ClockRow(string Source,string Wave,long Order,long AtNs,decimal Price,bool Dc,bool Native,int Direction,
    int Context,int EmaState,string FineEmaState,int LastMode,string LastEventId,long LastEventNs,long HmmCount,double EventAge,
    double[] Raw,double[] LastEmission,double[] Geometry,double[] Alpha,double[] NoMemoryAlpha,
    decimal Atr,decimal Ema20,decimal Ema50,decimal Ema200,decimal DcPrice,decimal Threshold,decimal Stop,decimal Extreme,decimal Target,int Reasons)
{
    public static ClockRow From(DynamicSnapshot s,SampleReason reasons)
    {
        var i=s.Indicators;var state=i.Ema20>i.Ema50&&i.Ema50>i.Ema200?1:i.Ema20<i.Ema50&&i.Ema50<i.Ema200?-1:0;
        return new(s.Source,s.Wave,s.Order,s.AtNs,s.Price,s.Dc,s.Native,s.Direction,s.Context,state,
            YearFeatures.FineState(i.Ema20!.Value,i.Ema50!.Value,i.Ema200!.Value),s.LastMode,s.LastEventId,s.LastEventNs,s.HmmCount,s.EventAge,
            s.Raw,s.LastEmission,s.Geometry,s.Alpha,s.NoMemoryAlpha,i.Atr!.Value,i.Ema20.Value,i.Ema50.Value,i.Ema200.Value,
            s.WaveGeometry.DcPrice,s.WaveGeometry.Threshold,s.WaveGeometry.Stop.Stop,s.WaveGeometry.Stop.Extreme,s.WaveGeometry.ProjectedExtension!.Value,(int)reasons);
    }
    public double[] Features(HeadFamily family)=>WaveProtocol.Geometry(family,family==HeadFamily.GNoMemory?NoMemoryAlpha:Alpha,LastMode,Context,Direction,Raw,Geometry,EventAge,Native);
    public WaveRow WeightRow(string session,int label)=>new(Wave,session,Source,Order,Dc,Native,label,Geometry[0],Geometry[1],[]);
}
public sealed record ClockDay(string Schema,DateOnly Date,string Role,string TickHash,string WarmupHash,string HmmHash,long SourceRows,
    long AcceptedEvents,long ReadyTicks,long Unavailable,Dictionary<string,long> UnavailableReasons,ClockRow[] Rows,ReplayWave[] Waves);
public sealed record HeadRowLabel(ClockRow Row,string Session,int Label);
public sealed record HeadModel(HeadFamily Family,string[] Columns,FeatureTransform Transform,HeadFit Fit)
{
    public double Logit(ClockRow r)=>OutcomeHead.Logit(Fit,Transform.Apply(r.Features(Family)));
}
public sealed record HeadScore(MetricSums Dc,MetricSums Later,double JointBrier,double JointLogLoss,int Waves,int Sessions,int Snapshots);
public sealed record HeadCandidate(double Lambda,string Status,HeadModel? Model,HeadScore? TuneScore,string? Error);
public sealed record HeadArtifact(string Schema,HeadFamily Family,string ManifestHash,string HmmHash,string[] SourceHashes,string Runtime,
    double SelectedLambda,HeadModel Model,int FittingWaves,int FittingSessions,int FittingSnapshots,string SelectionRole,bool ValidationUsed);

public static class ForecastStages
{
    public static HeadFamily[] Families=[HeadFamily.GOnly,HeadFamily.GDirect,HeadFamily.GHMM,HeadFamily.GNoMemory];
    public static int Snapshots(string manifestPath,string hmmPath,string output,int shard,int shards)
    {
        var manifest=Io.Manifest(manifestPath);var h=Io.Read<HmmArtifact>(hmmPath);ValidateHmm(h,manifestPath);Io.NewOutput(output);
        if(shards<1||shard<0||shard>=shards)throw new ArgumentException("Invalid snapshot shard.");
        Io.Write(Path.Combine(output,"clock-lock.json"),new{Schema="HmmYearClockLock/v1",ManifestHash=MarketReplay.Hash(manifestPath),HmmHash=MarketReplay.Hash(hmmPath),shard,shards,Clock=WaveProtocol.SnapshotClock,
            ToolAssemblySha256=MarketReplay.Hash(typeof(ForecastStages).Assembly.Location)});
        foreach(var s in manifest.Sessions.Where(s=>s.Role!="HmmTraining").Where((s,i)=>i%shards==shard))
        {
            Io.CheckSource(manifest,s);var rows=new List<ClockRow>();var clock=Clock(h);var union=new SnapshotUnion();long ready=0;
            var result=Io.Replay(manifest,s,frame=>
            {
                var snapshot=clock.Observe(frame,s.OpenNs);if(snapshot is null)return;ready++;
                var reason=union.Select(snapshot);if(reason!=SampleReason.None)rows.Add(ClockRow.From(snapshot,reason));
            });
            if(clock.Count!=result.Events.Count)throw new InvalidDataException("Native HMM clock count differs from real accepted events.");
            Io.Write(Path.Combine(output,$"clock-{s.Date:yyyy-MM-dd}.json"),new ClockDay("HmmYearClock/v1",s.Date,s.Role,result.TickHash,result.WarmupHash,
                MarketReplay.Hash(hmmPath),result.SourceRows,clock.Count,ready,clock.Unavailable,clock.UnavailableReasons,rows.ToArray(),result.Waves.ToArray()));
            Console.WriteLine($"Clock {s.Date:yyyy-MM-dd} {s.Role}: {clock.Count} genuine updates, {ready} real ready ticks, {rows.Count} union snapshots.");
        }
        return 0;
    }
    public static DynamicClock Clock(HmmArtifact h)=>new(h.Parameters.Model(),h.Means,h.Scales,h.Occupancy);
    public static void ValidateHmm(HmmArtifact h,string manifestPath)
    {
        if(h.Schema!="HmmYearModel/v1"||h.ManifestHash!=MarketReplay.Hash(manifestPath)||h.Means.Length!=7||h.Scales.Length!=7
            ||h.Means.Any(x=>!double.IsFinite(x))||h.Scales.Any(x=>!double.IsFinite(x)||x<=0)
            ||h.Parameters.Model().StateCount!=3||h.Parameters.Model().ContinuousDimension!=7||h.Occupancy.Length!=3||h.Occupancy.Any(x=>!double.IsFinite(x)||x<=0)||Math.Abs(h.Occupancy.Sum()-1)>1e-12)
            throw new InvalidDataException("Frozen fitted HMM artifact mismatch.");
    }
    public static Dictionary<DateOnly,ClockDay> Load(HmmYearManifest m,string clockRoot,string[] roles,string hmmHash)
    {
        var result=new Dictionary<DateOnly,ClockDay>();
        foreach(var p in Directory.EnumerateFiles(clockRoot,"clock-*.json",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if(Path.GetFileName(p)=="clock-lock.json")continue;
            var date=DateOnly.ParseExact(Path.GetFileNameWithoutExtension(p)[6..],"yyyy-MM-dd",CultureInfo.InvariantCulture);
            var s=m.Sessions.Single(s=>s.Date==date);if(!roles.Contains(s.Role))continue;
            var day=Io.Read<ClockDay>(p);if(day.Schema!="HmmYearClock/v1"||day.Date!=date||day.Role!=s.Role||day.TickHash!=s.TickSha256||day.WarmupHash!=s.WarmupSha256||day.HmmHash!=hmmHash||!result.TryAdd(date,day))throw new InvalidDataException("Clock source/role/model identity mismatch.");
        }
        if(result.Count!=m.Sessions.Count(s=>roles.Contains(s.Role)))throw new InvalidDataException("Incomplete required clock cohort.");return result;
    }
    public static HeadRowLabel[] Rows(IEnumerable<ClockDay> days)=>days.SelectMany(d=>
    {
        var labels=d.Waves.ToDictionary(w=>w.Id.ToString());return d.Rows.Where(r=>labels[r.Wave].Label.HasValue).Select(r=>
        {
            var w=labels[r.Wave];if(r.AtNs>w.TerminalNs||w.TerminalSourceId is{} id&&r.Order>=long.Parse(id[(id.LastIndexOf(':')+1)..],CultureInfo.InvariantCulture))throw new InvalidDataException("Terminal/postterminal forecast found.");
            return new HeadRowLabel(r,d.Date.ToString("yyyy-MM-dd"),w.Label!.Value);
        });
    }).ToArray();
    readonly record struct Key(int Label,string Bits)
    {public static Key Of(HeadRow r)=>new(r.Label,string.Join(',',r.Features.Select(x=>BitConverter.DoubleToInt64Bits(x).ToString("X16",CultureInfo.InvariantCulture))));}
    sealed record Prepared(HeadRow[] Rows,double[] Weights,FeatureTransform Transform,int OriginalRows,double OriginalMass);
    static Prepared Prepare(HeadFamily family,HeadRowLabel[] data)
    {
        var originalWeights=WaveProtocol.Weights(data.Select(r=>r.Row.WeightRow(r.Session,r.Label)).ToArray(),true);
        var map=new Dictionary<Key,int>();var compact=new List<HeadRow>();var weights=new List<double>();
        for(int i=0;i<data.Length;i++)
        {
            var row=new HeadRow(data[i].Row.Wave,data[i].Session,data[i].Row.Dc,data[i].Label,data[i].Row.Features(family));var key=Key.Of(row);
            if(map.TryGetValue(key,out var at))weights[at]+=originalWeights[i];else{map.Add(key,compact.Count);compact.Add(row);weights.Add(originalWeights[i]);}
        }
        var w=weights.ToArray();var raw=compact.ToArray();var transform=WaveProtocol.Transform(raw,w,WaveProtocol.Continuous(family));
        return new(raw.Select(r=>r with{Features=transform.Apply(r.Features)}).ToArray(),w,transform,data.Length,originalWeights.Sum());
    }
    public static string[] Names(HeadFamily f)
    {
        string[] v=["eventDc","eventExtreme","eventReversal","eventExtended","eventOvershootReversal","direction","tightened","excursion","timeRemaining",
            "adx","adxChange","alignedDi","ema20_50","ema50_200","contextBull","contextBear","contextRange","contextUnknown","rawDi","interarrival","eventAge","native"];
        return f switch{HeadFamily.GOnly=>["logRatio"],HeadFamily.GDirect=>["logRatio",..v],HeadFamily.GHMM or HeadFamily.GNoMemory=>["logRatio",..v,"alpha0","alpha1"],_=>throw new ArgumentException("Frozen head family required.")};
    }
    public static HeadScore Score(HeadModel model,HeadRowLabel[] data)
    {
        var dc=data.Where(r=>r.Row.Dc).ToArray();var later=data.Where(r=>!r.Row.Dc).ToArray();if(dc.Length==0||later.Length==0)throw new InvalidOperationException("Both primary panels required.");
        var a=Metrics(model,dc,Enumerable.Repeat(1.0,dc.Length).ToArray());var b=Metrics(model,later,WaveProtocol.Weights(later.Select(r=>r.Row.WeightRow(r.Session,r.Label)).ToArray(),false));
        return new(a,b,(a.MeanBrier+b.MeanBrier)/2,(a.MeanLoss+b.MeanLoss)/2,data.Select(r=>r.Row.Wave).Distinct().Count(),data.Select(r=>r.Session).Distinct().Count(),data.Length);
    }
    static MetricSums Metrics(HeadModel model,HeadRowLabel[] data,double[] weights)
    {var metrics=new TickMetrics();for(int i=0;i<data.Length;i++)metrics.Add(data[i].Session,data[i].Row.Wave,model.Logit(data[i].Row),data[i].Label,weights[i]);return metrics.Total;}
    public static int Fit(string familyName,string manifestPath,string hmmPath,string clockRoot,string output,bool certifiedOptimizer=false)
    {
        if(!Enum.TryParse<HeadFamily>(familyName,out var family)||!Families.Contains(family))throw new ArgumentException("Frozen GOnly/GDirect/GHMM/GNoMemory family required.");
        var m=Io.Manifest(manifestPath);var h=Io.Read<HmmArtifact>(hmmPath);ValidateHmm(h,manifestPath);var hmmHash=MarketReplay.Hash(hmmPath);
        var days=Load(m,clockRoot,["HeadTraining","Tune"],hmmHash);Io.NewOutput(output);
        var fitData=Rows(m.Sessions.Where(s=>s.Role=="HeadTraining").Select(s=>days[s.Date]));var tuneData=Rows(m.Sessions.Where(s=>s.Role=="Tune").Select(s=>days[s.Date]));
        Io.Write(Path.Combine(output,"head-lock.json"),new{Schema="HmmYearHeadLock/v1",ManifestHash=MarketReplay.Hash(manifestPath),HmmHash=hmmHash,Family=family,
            FittingDates=m.Sessions.Where(s=>s.Role=="HeadTraining").Select(s=>s.Date),TuningDates=m.Sessions.Where(s=>s.Role=="Tune").Select(s=>s.Date),ValidationOpened=false,
            Columns=Names(family),Continuous=WaveProtocol.Continuous(family),WaveProtocol.Lambdas,ToolAssemblySha256=MarketReplay.Hash(typeof(ForecastStages).Assembly.Location)});
        var prepared=Prepare(family,fitData);Io.Write(Path.Combine(output,"coalescing.json"),new{prepared.OriginalRows,CoalescedRows=prepared.Rows.Length,prepared.OriginalMass,CoalescedMass=prepared.Weights.Sum(),prepared.Transform,
            Policy="Exact featurebits+label only after original per-wave/cell training weights; no rounding"});
        if(certifiedOptimizer)Io.Write(Path.Combine(output,"optimizer-lock.json"),new{Schema="HmmYearKktOptimizer/v1",Rule=KktSolver.Rule,
            AmendmentPath="research/pilots/hmm-year-v1/optimizer-amendment.json",AmendmentSha256=MarketReplay.Hash("research/pilots/hmm-year-v1/optimizer-amendment.json"),
            MaximumCombinedUpdates=10000,KktTolerance=1e-6,SameObjective=true,SameDataWeightsTransformAndLambdaGrid=true,ValidationOpened=false,
            ToolAssemblySha256=MarketReplay.Hash(typeof(ForecastStages).Assembly.Location)});
        var candidates=new List<HeadCandidate>();foreach(var lambda in WaveProtocol.Lambdas)
        {
            HeadCandidate candidate;try{WeightedHeadFit fit;
                if(certifiedOptimizer){var attempt=KktSolver.Fit(prepared.Rows,prepared.Weights,lambda);fit=attempt.Result;Io.Write(Path.Combine(output,$"optimizer-{lambda.ToString("G",CultureInfo.InvariantCulture)}.json"),attempt);}
                else fit=WeightedHead.Fit(prepared.Rows,prepared.Weights,lambda,true);
                var model=new HeadModel(family,Names(family),prepared.Transform,fit.Fit);
                candidate=fit.Fit.Converged?new(lambda,"Converged",model,Score(model,tuneData),null):new(lambda,"Nonconverged",model,null,"Frozen 10000 iteration/convergence limit not met.");}
            catch(Exception e)when(e is ArgumentException or ArithmeticException or InvalidOperationException){candidate=new(lambda,"Failed",null,null,e.Message);}
            candidates.Add(candidate);Io.Write(Path.Combine(output,$"candidate-{lambda.ToString("G",CultureInfo.InvariantCulture)}.json"),candidate);
            Console.WriteLine($"{family}/{lambda:G}: {candidate.Status}; iterations {candidate.Model?.Fit.Iterations}; tune joint Brier {candidate.TuneScore?.JointBrier:G17}");
        }
        HeadCandidate? best=null;foreach(var c in candidates.Where(c=>c.Status=="Converged"&&c.TuneScore is not null))
        {
            if(best is null){best=c;continue;}var db=c.TuneScore!.JointBrier-best.TuneScore!.JointBrier;var dl=c.TuneScore.JointLogLoss-best.TuneScore.JointLogLoss;
            if(db < -1e-10||Math.Abs(db)<=1e-10&&(dl < -1e-10||Math.Abs(dl)<=1e-10&&c.Lambda>best.Lambda))best=c;
        }
        if(best is null)throw new InvalidOperationException("NoEligibleCandidate");
        var hashes=Directory.EnumerateFiles(clockRoot,"clock-*.json",SearchOption.AllDirectories).Where(p=>Path.GetFileName(p)!="clock-lock.json")
            .Where(p=>days.ContainsKey(DateOnly.ParseExact(Path.GetFileNameWithoutExtension(p)[6..],"yyyy-MM-dd",CultureInfo.InvariantCulture)))
            .Order(StringComparer.Ordinal).Select(p=>$"{Path.GetFileName(p)}|{MarketReplay.Hash(p)}").ToArray();
        var artifact=new HeadArtifact("HmmYearHead/v1",family,MarketReplay.Hash(manifestPath),hmmHash,hashes,Environment.Version.ToString(),best.Lambda,best.Model!,fitData.Select(r=>r.Row.Wave).Distinct().Count(),
            fitData.Select(r=>r.Session).Distinct().Count(),fitData.Length,"Tune only; no refit",false);
        Io.Write(Path.Combine(output,"model.json"),artifact);Io.Write(Path.Combine(output,"selection.json"),new{Selected=best,Candidates=candidates});
        Console.WriteLine($"{family}: frozen lambda {best.Lambda:G}; {artifact.FittingWaves} head-training waves; no validation used/refit.");return 0;
    }
}
