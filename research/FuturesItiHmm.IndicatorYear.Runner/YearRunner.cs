using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.IndicatorYear;

public sealed record YearManifest(string Schema,string InputRoot,Session[] Sessions,Dictionary<string,string>? SourceFacades=null)
{
    public void Validate()
    {
        if(Schema!="IndicatorYear/v1"||string.IsNullOrWhiteSpace(InputRoot)||Sessions.Length==0
            ||Sessions.Select(s=>s.Date).Distinct().Count()!=Sessions.Length
            ||!Sessions.Select(s=>s.Date).SequenceEqual(Sessions.Select(s=>s.Date).Order()))throw new InvalidDataException("Ordered unique full-year manifest required.");
        foreach(var s in Sessions)
        {
            var role=s.Date<=new DateOnly(2026,6,30)?"Fit":s.Date<=new DateOnly(2026,8,31)?"Tune":"Validation";
            if(s.Role!=role||s.Date<new DateOnly(2025,11,3)||s.Date>new DateOnly(2026,10,30)
                ||s.OpenNs>=s.CutoffNs||s.StartNs>=s.OpenNs||s.EndNs<s.CutoffNs||s.CalendarEvidence.Length==0
                ||s.TickSha256.Length!=64||s.WarmupSha256.Length!=64)throw new InvalidDataException("Chronological role or calendar qualification invalid.");
        }
        if(new[]{"Fit","Tune","Validation"}.Any(r=>!Sessions.Any(s=>s.Role==r)))throw new InvalidDataException("All three separate roles required.");
    }
}
public sealed record YearRow(string Wave,long Order,long AtNs,bool Dc,bool Native,int Direction,int EmaState,int Context,string FineEmaState,
    double StopDistance,double TargetDistance,double[] Raw,double Atr,double Ema20,double Ema50,double Ema200);
public sealed record YearDay(string Schema,DateOnly Date,string Role,string TickHash,string WarmupHash,long SourceRows,
    long ReadyTicks,long Unavailable,YearRow[] Rows,ReplayWave[] Waves);
public sealed record LabelledRow(YearRow Row,string Session,int Label)
{
    public WaveRow WeightRow=>new(Row.Wave,Session,Row.Order.ToString(CultureInfo.InvariantCulture),Row.Order,Row.Dc,Row.Native,Label,Row.StopDistance,Row.TargetDistance,[]);
}
public sealed record YearModel(string Variant,string[] Columns,FeatureTransform Transform,HeadFit Fit)
{
    public double Logit(YearRow r)=>OutcomeHead.Logit(Fit,Transform.Apply(YearFeatures.Compose(Variant,r)));
}
public sealed record YearScore(MetricSums Dc,MetricSums Later,double JointBrier,double JointLogLoss,int Waves,int Sessions,int Snapshots);
public sealed record YearCandidate(double Lambda,string Status,YearModel? Model,YearScore? TuneScore,string? Error);
public sealed record YearArtifact(string Schema,string Variant,string ManifestHash,string[] DataHashes,string[] CodeHashes,
    string Runtime,double SelectedLambda,YearModel Model,int FittingWaves,int FittingSessions,int FittingSnapshots,
    string SelectionRole,string ValidationStatus);
public static class YearFeatures
{
    public static string[] Variants=["G","GEMA","GADX","GBoth"];
    public static string[] FineStates=["20>50>200","20>200>50","50>20>200","50>200>20","200>20>50","200>50>20","Equality"];
    public static string FineState(decimal e20,decimal e50,decimal e200)
    {
        if(e20==e50||e20==e200||e50==e200)return "Equality";
        return string.Join(">",new[]{(Name:"20",Value:e20),(Name:"50",Value:e50),(Name:"200",Value:e200)}.OrderByDescending(v=>v.Value).Select(v=>v.Name));
    }
    public static double[] Compose(string variant,YearRow r)
    {
        if(r.Raw.Length!=6||r.Raw.Any(x=>!double.IsFinite(x))||r.Direction is not(1 or -1)
            ||!double.IsFinite(r.StopDistance)||!double.IsFinite(r.TargetDistance)||r.StopDistance<=0||r.TargetDistance<=0)
            throw new ArgumentException("Ready unresolved feature record required.");
        var ratio=Math.Log(r.StopDistance)-Math.Log(r.TargetDistance);var a=r.Direction*r.Raw[4];var b=r.Direction*r.Raw[5];
        double[] ema=[a,b,a>0&&b>0?1:0,a<0&&b<0?1:0],adx=[r.Raw[1],r.Raw[2],r.Direction*r.Raw[3]];
        return variant switch{"G"=>[ratio],"GEMA"=>[ratio,..ema],"GADX"=>[ratio,..adx],"GBoth"=>[ratio,..ema,..adx],_=>throw new ArgumentException("Unknown variant.")};
    }
    public static int[] Continuous(string v)=>v switch{"G"=>[0],"GEMA"=>[0,1,2],"GADX"=>[0,1,2,3],"GBoth"=>[0,1,2,5,6,7],_=>throw new ArgumentException("Unknown variant.")};
    public static string[] Names(string v)
    {
        string[] e=["alignedEma20_50Gap","alignedEma50_200Gap","alignedEmaStack","opposedEmaStack"],a=["adxStrength","adxChange","alignedDiBalance"];
        return v switch{"G"=>["logStopTargetRatio"],"GEMA"=>["logStopTargetRatio",..e],"GADX"=>["logStopTargetRatio",..a],"GBoth"=>["logStopTargetRatio",..e,..a],_=>throw new ArgumentException("Unknown variant.")};
    }
}

public static class YearRunner
{
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=false,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
    static T Read<T>(string p)=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(p),Json)??throw new InvalidDataException($"Missing {p}");
    static void Write(string p,object o)=>File.WriteAllText(p,JsonSerializer.Serialize(o,Json));
    static void NewOutput(string output)
    {
        var allowed=Path.GetFullPath(".test-results")+Path.DirectorySeparatorChar;var resolved=Path.GetFullPath(output);
        if(!resolved.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(resolved)||File.Exists(resolved))throw new InvalidOperationException("New isolated .test-results output required.");
        Directory.CreateDirectory(resolved);
    }
    static YearManifest Manifest(string path){var m=Read<YearManifest>(path);m.Validate();return m;}
    public static int Replay(string manifestPath,string output,int shard,int shards)
    {
        var manifest=Manifest(manifestPath);if(shards<1||shard<0||shard>=shards)throw new ArgumentException("Invalid shard.");NewOutput(output);
        Write(Path.Combine(output,"manifest-lock.json"),new{ManifestHash=MarketReplay.Hash(manifestPath),shard,shards,ResearchOnly=true});
        var failures=new List<object>();var summaries=new List<object>();
        foreach(var s in manifest.Sessions.Where((s,i)=>i%shards==shard))
        {
            try
            {
                CheckSources(manifest,s);var rows=new List<YearRow>();var sampler=new YearSampler();long ready=0,unavailable=0;
                var replay=RunSession(manifest,s,frame=>
                {
                    var row=FrameRow(frame,out var stopGap,out var targetGap);
                    if(row is null){if(frame.Wave is not null)unavailable++;return;}ready++;
                    if(sampler.Select(row,stopGap,targetGap))rows.Add(row);
                });
                if(replay.Waves.Any(w=>w.Reason=="IncompleteHistory"))throw new InvalidDataException("Source does not reach the declared calendar cutoff; no partial labels admitted.");
                var day=new YearDay("IndicatorYearDay/v1",s.Date,s.Role,replay.TickHash,replay.WarmupHash,replay.SourceRows,ready,unavailable,rows.ToArray(),replay.Waves.ToArray());
                Write(Path.Combine(output,$"day-{s.Date:yyyy-MM-dd}.json"),day);
                summaries.Add(new{s.Date,s.Role,replay.SourceRows,ReadyTicks=ready,Unavailable=unavailable,Snapshots=rows.Count,Waves=replay.Waves.Count});
                Console.WriteLine($"{s.Date:yyyy-MM-dd} {s.Role}: {replay.SourceRows} ticks, {rows.Count} snapshots, {replay.Waves.Count} waves.");
            }
            catch(Exception e)when(e is ArgumentException or IOException or InvalidDataException or ArithmeticException or InvalidOperationException or JsonException)
            {failures.Add(new{s.Date,s.Role,Status="QualificationFailed",e.Message});Console.Error.WriteLine($"QUALIFICATION {s.Date}: {e.Message}");}
        }
        Write(Path.Combine(output,"replay-summary.json"),new{ResearchOnly=true,Status=failures.Count==0?"Passed":"QualificationFailed",Sessions=summaries,Failures=failures});
        return failures.Count==0?0:3;
    }
    public static YearRow? FrameRow(ReplayFrame f,out decimal stopGap,out decimal targetGap)
    {
        stopGap=targetGap=0;if(f.Wave is not{} w)return null;var i=f.Indicators;var a=i.Adx;
        if(i.Atr is not >0||i.Ema20 is null||i.Ema50 is null||i.Ema200 is null||a?.Change is null||a.Adx is null||w.Target is null)return null;
        stopGap=w.Direction*(w.Price-w.Stop.Stop);targetGap=w.Direction*(w.Target.Value-w.Price);if(stopGap<=0||targetGap<=0)return null;
        var di=a.PlusDi+a.MinusDi==0?0:(double)((a.PlusDi-a.MinusDi)/(a.PlusDi+a.MinusDi));
        double[] raw=[w.Direction,(double)(a.Adx.Value/100),(double)(a.Change.Value/100),di,
            (double)((i.Ema20.Value-i.Ema50.Value)/i.Atr.Value),(double)((i.Ema50.Value-i.Ema200.Value)/i.Atr.Value)];
        var state=i.Ema20>i.Ema50&&i.Ema50>i.Ema200?1:i.Ema20<i.Ema50&&i.Ema50<i.Ema200?-1:0;
        var dc=w.DcSourceId==f.LastEvent.Id&&f.Tick.SourceRow==long.Parse(w.DcSourceId[(w.DcSourceId.LastIndexOf(':')+1)..],CultureInfo.InvariantCulture);
        return new(w.Id.ToString(),f.Tick.SourceRow,f.Tick.EventNs,dc,f.AcceptedEvent is not null,w.Direction,state,MarketContext.Classify(i),YearFeatures.FineState(i.Ema20.Value,i.Ema50.Value,i.Ema200.Value),
            (double)(stopGap/w.Threshold),(double)(targetGap/w.Threshold),raw,(double)i.Atr.Value,(double)i.Ema20.Value,(double)i.Ema50.Value,(double)i.Ema200.Value);
    }
    static void CheckSources(YearManifest m,Session s)
    {
        var folder=SourceFolder(m,s);
        if(MarketReplay.Hash(Path.Combine(folder,"trades-all.csv"))!=s.TickSha256||MarketReplay.Hash(Path.Combine(folder,"warmup-bars.csv"))!=s.WarmupSha256)throw new InvalidDataException("Frozen source hash mismatch.");
    }
    static string SourceFolder(YearManifest m,Session s)=>m.SourceFacades?.GetValueOrDefault(s.Date.ToString("yyyy-MM-dd"))??Path.Combine(m.InputRoot,s.Date.ToString("yyyy-MM-dd"));
    static ReplayResult RunSession(YearManifest m,Session s,Action<ReplayFrame> callback)=>MarketReplay.Run(SourceFolder(m,s),s.Date,s.Contract,s.Instrument,s.StartNs,s.OpenNs,s.CutoffNs,s.EndNs,callback);
    static Dictionary<DateOnly,YearDay> LoadDays(string manifestPath,string replayRoot,string[]? roles=null)
    {
        var manifest=Manifest(manifestPath);var days=new Dictionary<DateOnly,YearDay>();
        foreach(var p in Directory.EnumerateFiles(replayRoot,"day-*.json",SearchOption.AllDirectories))
        {
            var date=DateOnly.ParseExact(Path.GetFileNameWithoutExtension(p)[4..],"yyyy-MM-dd",CultureInfo.InvariantCulture);
            var s=manifest.Sessions.SingleOrDefault(s=>s.Date==date)??throw new InvalidDataException("Unmanifested replay day.");
            if(roles is not null&&!roles.Contains(s.Role))continue; // filter before opening/deserializing any held-out labels
            var day=Read<YearDay>(p);
            if(day.Schema!="IndicatorYearDay/v1"||day.Role!=s.Role||day.TickHash!=s.TickSha256||day.WarmupHash!=s.WarmupSha256||!days.TryAdd(day.Date,day))throw new InvalidDataException("Replay identity/role mismatch.");
        }
        if(days.Count!=manifest.Sessions.Count(s=>roles is null||roles.Contains(s.Role)))throw new InvalidDataException($"Qualification incomplete: {days.Count} days. All failures must be resolved/declared before fitting.");
        return days;
    }
    static LabelledRow[] Rows(IEnumerable<YearDay> days)=>days.SelectMany(d=>
    {
        var labels=d.Waves.ToDictionary(w=>w.Id.ToString());
        return d.Rows.Where(r=>labels[r.Wave].Label.HasValue).Select(r=>
        {
            var w=labels[r.Wave];if(r.AtNs>w.TerminalNs||w.TerminalSourceId is{} id&&r.Order>=long.Parse(id[(id.LastIndexOf(':')+1)..],CultureInfo.InvariantCulture))throw new InvalidDataException("Postterminal snapshot.");
            return new LabelledRow(r,d.Date.ToString("yyyy-MM-dd"),w.Label!.Value);
        });
    }).ToArray();
    sealed record Prepared(HeadRow[] Rows,double[] Weights,FeatureTransform Transform,int OriginalRows,double OriginalMass);
    readonly record struct FeatureKey(int Label,int Dimension,long A,long B,long C,long D,long E,long F,long G,long H)
    {
        public static FeatureKey Of(HeadRow r)
        {
            long Bit(int i)=>i<r.Features.Length?BitConverter.DoubleToInt64Bits(r.Features[i]):0;
            return new(r.Label,r.Features.Length,Bit(0),Bit(1),Bit(2),Bit(3),Bit(4),Bit(5),Bit(6),Bit(7));
        }
    }
    static (HeadRow[] Rows,double[] Weights) Coalesce(HeadRow[] rows,double[] weights)
    {
        var map=new Dictionary<FeatureKey,int>();var compact=new List<HeadRow>();var mass=new List<double>();
        for(int i=0;i<rows.Length;i++)
        {
            var key=FeatureKey.Of(rows[i]);
            if(map.TryGetValue(key,out var at))mass[at]+=weights[i];
            else{map.Add(key,compact.Count);compact.Add(rows[i]);mass.Add(weights[i]);}
        }
        return (compact.ToArray(),mass.ToArray());
    }
    static Prepared Prepare(string variant,LabelledRow[] rows)
    {
        var weights=WaveProtocol.Weights(rows.Select(r=>r.WeightRow).ToArray(),true);
        var raw=rows.Select(r=>new HeadRow(r.Row.Wave,r.Session,r.Row.Dc,r.Label,YearFeatures.Compose(variant,r.Row))).ToArray();
        var compact=Coalesce(raw,weights);
        var transform=WaveProtocol.Transform(compact.Rows,compact.Weights,YearFeatures.Continuous(variant));
        var scaled=compact.Rows.Select(r=>r with{Features=transform.Apply(r.Features)}).ToArray();
        return new(scaled,compact.Weights,transform,rows.Length,weights.Sum());
    }
    static YearModel Train(string variant,double lambda,Prepared prepared)
    {
        var fit=WeightedHead.Fit(prepared.Rows,prepared.Weights,lambda,true);
        return new(variant,YearFeatures.Names(variant),prepared.Transform,fit.Fit);
    }
    public static YearScore Score(YearModel m,LabelledRow[] rows)
    {
        var dc=rows.Where(r=>r.Row.Dc).ToArray();var later=rows.Where(r=>!r.Row.Dc).ToArray();if(dc.Length==0||later.Length==0)throw new InvalidOperationException("Both evaluation panels required.");
        var a=Metrics(m,dc,Enumerable.Repeat(1.0,dc.Length).ToArray());var b=Metrics(m,later,WaveProtocol.Weights(later.Select(r=>r.WeightRow).ToArray(),false));
        return new(a,b,(a.MeanBrier+b.MeanBrier)/2,(a.MeanLoss+b.MeanLoss)/2,rows.Select(r=>r.Row.Wave).Distinct().Count(),rows.Select(r=>r.Session).Distinct().Count(),rows.Length);
    }
    static MetricSums Metrics(YearModel m,LabelledRow[] rows,double[] weights)
    {var a=new TickMetrics();for(int i=0;i<rows.Length;i++)a.Add(rows[i].Session,rows[i].Row.Wave,m.Logit(rows[i].Row),rows[i].Label,weights[i]);return a.Total;}
    public static int Fit(string variant,string manifestPath,string replayRoot,string output)
    {
        if(!YearFeatures.Variants.Contains(variant))throw new ArgumentException("Unknown variant.");var manifest=Manifest(manifestPath);var days=LoadDays(manifestPath,replayRoot,["Fit","Tune"]);NewOutput(output);
        // Validation rows are never read into the fitting or tuning matrices.
        var fitting=Rows(manifest.Sessions.Where(s=>s.Role=="Fit").Select(s=>days[s.Date]));
        var tuning=Rows(manifest.Sessions.Where(s=>s.Role=="Tune").Select(s=>days[s.Date]));
        Write(Path.Combine(output,"fit-lock.json"),new{Schema="IndicatorYearFit/v1",Variant=variant,ManifestHash=MarketReplay.Hash(manifestPath),ResearchOnly=true,
            FittingDates=manifest.Sessions.Where(s=>s.Role=="Fit").Select(s=>s.Date),TuningDates=manifest.Sessions.Where(s=>s.Role=="Tune").Select(s=>s.Date),
            ValidationUsedForSelection=false,Columns=YearFeatures.Names(variant),Continuous=YearFeatures.Continuous(variant),WaveProtocol.Lambdas});
        var prepared=Prepare(variant,fitting);
        Write(Path.Combine(output,"coalescing.json"),new{Policy="Exact bitwise feature-vector plus label coalescing AFTER original wave weights, no rounding or class rebalance",
            OriginalRows=prepared.OriginalRows,CoalescedRows=prepared.Rows.Length,OriginalMass=prepared.OriginalMass,CoalescedMass=prepared.Weights.Sum(),Transform=prepared.Transform});
        Console.WriteLine($"{variant}: exact coalescing {prepared.OriginalRows} -> {prepared.Rows.Length} fitting rows.");
        var candidates=new List<YearCandidate>();
        foreach(var lambda in WaveProtocol.Lambdas)
        {
            YearCandidate candidate;try{var model=Train(variant,lambda,prepared);candidate=model.Fit.Converged?new(lambda,"Converged",model,Score(model,tuning),null):new(lambda,"Nonconverged",model,null,"Frozen limit reached.");}
            catch(Exception e)when(e is ArgumentException or ArithmeticException or InvalidOperationException){candidate=new(lambda,"Failed",null,null,e.Message);}
            candidates.Add(candidate);Write(Path.Combine(output,$"candidate-{lambda.ToString("G",CultureInfo.InvariantCulture)}.json"),candidate);
            Console.WriteLine($"{variant}/{lambda:G}: {candidate.Status}; iterations {candidate.Model?.Fit.Iterations}; tune Brier {candidate.TuneScore?.JointBrier:G17}");
        }
        YearCandidate? best=null;foreach(var c in candidates.Where(c=>c.Status=="Converged"&&c.TuneScore is not null))
        {
            if(best is null){best=c;continue;}var db=c.TuneScore!.JointBrier-best.TuneScore!.JointBrier;var dl=c.TuneScore.JointLogLoss-best.TuneScore.JointLogLoss;
            if(db < -1e-10||Math.Abs(db)<=1e-10&&(dl < -1e-10||Math.Abs(dl)<=1e-10&&c.Lambda>best.Lambda))best=c;
        }
        if(best is null)throw new InvalidOperationException("NoEligibleCandidate");
        // Keep the fitting-only model frozen: no tuning/validation refit.
        var code=Directory.EnumerateFiles("research/FuturesItiHmm.IndicatorYear.Runner","*.cs").Order(StringComparer.Ordinal).Select(p=>$"{p.Replace('\\','/')}|{MarketReplay.Hash(p)}").ToArray();
        var hashes=Directory.EnumerateFiles(replayRoot,"day-*.json",SearchOption.AllDirectories).Where(p=>days.ContainsKey(DateOnly.ParseExact(Path.GetFileNameWithoutExtension(p)[4..],"yyyy-MM-dd",CultureInfo.InvariantCulture))).Order(StringComparer.Ordinal).Select(p=>$"{Path.GetFileName(p)}|{MarketReplay.Hash(p)}").ToArray();
        var artifact=new YearArtifact("IndicatorYearModel/v1",variant,MarketReplay.Hash(manifestPath),hashes,code,Environment.Version.ToString(),best.Lambda,best.Model!,
            fitting.Select(r=>r.Row.Wave).Distinct().Count(),fitting.Select(r=>r.Session).Distinct().Count(),fitting.Length,"Tune only","Not opened by fitting/selection");
        Write(Path.Combine(output,"model.json"),artifact);Write(Path.Combine(output,"selection.json"),new{Selected=best,Candidates=candidates});
        Write(Path.Combine(output,"summary.json"),new{variant,best.Lambda,TuneScore=best.TuneScore,artifact.FittingWaves,artifact.FittingSessions,artifact.FittingSnapshots,
            TuningWaves=tuning.Select(r=>r.Row.Wave).Distinct().Count(),TuningSessions=tuning.Select(r=>r.Session).Distinct().Count(),ValidationUsed=false,ModelHash=MarketReplay.Hash(Path.Combine(output,"model.json"))});
        Console.WriteLine($"{variant}: selected {best.Lambda:G}; fitting {artifact.FittingWaves} waves/{artifact.FittingSessions} sessions; validation untouched.");return 0;
    }
    public static int Evaluate(string manifestPath,string replayRoot,string modelRoot,string output)
    {
        var manifest=Manifest(manifestPath);var days=LoadDays(manifestPath,replayRoot,["Validation"]);NewOutput(output);
        var models=YearFeatures.Variants.Select(v=>Read<YearArtifact>(Path.Combine(modelRoot,v,"model.json"))).ToArray();
        if(models.Any(m=>m.ManifestHash!=MarketReplay.Hash(manifestPath)||m.SelectionRole!="Tune only"))throw new InvalidDataException("Frozen model/manifest mismatch.");
        Write(Path.Combine(output,"evaluation-lock.json"),new{Schema="IndicatorYearEvaluation/v1",ManifestHash=MarketReplay.Hash(manifestPath),
            Models=models.Select(m=>new{m.Variant,Hash=MarketReplay.Hash(Path.Combine(modelRoot,m.Variant,"model.json")),m.SelectedLambda}),SelectionAlreadyFrozen=true});
        var validation=Rows(manifest.Sessions.Where(s=>s.Role=="Validation").Select(s=>days[s.Date]));
        using(var writer=new StreamWriter(Path.Combine(output,"validation-predictions.jsonl")))
        foreach(var r in validation)
            writer.WriteLine(JsonSerializer.Serialize(new{r.Session,Row=r.Row,r.Label,Predictions=models.Select(m=>new{m.Variant,Logit=m.Model.Logit(r.Row),Probability=OutcomeMath.Sigmoid(m.Model.Logit(r.Row))})},Json));
        var groups=new List<object>();
        foreach(var type in new[]{"PureEMA","JointContext"})foreach(var direction in new[]{1,-1})
        foreach(var state in type=="PureEMA"?new[]{-1,0,1}:new[]{0,1,2,3,4})
        {
            var rows=validation.Where(r=>r.Row.Direction==direction&&(type=="PureEMA"?r.Row.EmaState:r.Row.Context)==state).ToArray();
            var dc=rows.Where(r=>r.Row.Dc).ToArray();var later=rows.Where(r=>!r.Row.Dc).ToArray();
            groups.Add(new{Type=type,Direction=direction,State=state,Snapshots=rows.Length,Waves=rows.Select(r=>r.Row.Wave).Distinct().Count(),Sessions=rows.Select(r=>r.Session).Distinct().Count(),
                Models=models.Select(m=>new{m.Variant,Dc=Cohort(m.Model,dc,true),Later=Cohort(m.Model,later,false)})});
        }
        foreach(var direction in new[]{1,-1})foreach(var state in YearFeatures.FineStates)
        {
            var rows=validation.Where(r=>r.Row.Direction==direction&&r.Row.FineEmaState==state).ToArray();
            var dc=rows.Where(r=>r.Row.Dc).ToArray();var later=rows.Where(r=>!r.Row.Dc).ToArray();
            groups.Add(new{Type="PureEMAFine",Direction=direction,State=state,Snapshots=rows.Length,Waves=rows.Select(r=>r.Row.Wave).Distinct().Count(),Sessions=rows.Select(r=>r.Session).Distinct().Count(),
                Models=models.Select(m=>new{m.Variant,Dc=Cohort(m.Model,dc,true),Later=Cohort(m.Model,later,false)})});
        }
        var real=models.ToDictionary(m=>m.Variant,_=>new TickMetrics());var realGroups=new Dictionary<string,Dictionary<string,TickMetrics>>();
        long ready=0,censored=0;var coverage=new List<object>();
        foreach(var s in manifest.Sessions.Where(s=>s.Role=="Validation"))
        {
            var labels=days[s.Date].Waves.ToDictionary(w=>w.Id.ToString());long sessionReady=0,sessionCensored=0;
            CheckSources(manifest,s);RunSession(manifest,s,frame=>
            {
                var row=FrameRow(frame,out _,out _);if(row is null)return;sessionReady++;var wave=labels[row.Wave];
                if(wave.Label is not{} label){sessionCensored++;return;}
                foreach(var m in models)
                {
                    var z=m.Model.Logit(row);real[m.Variant].Add(s.Date.ToString("yyyy-MM-dd"),row.Wave,z,label);
                    foreach(var key in new[]{$"PureEMA:{row.EmaState}:Direction:{row.Direction}",$"JointContext:{row.Context}:Direction:{row.Direction}",$"FineEMA:{row.FineEmaState}:Direction:{row.Direction}"})
                    {
                        if(!realGroups.TryGetValue(key,out var group))realGroups[key]=group=YearFeatures.Variants.ToDictionary(v=>v,_=>new TickMetrics());
                        group[m.Variant].Add(s.Date.ToString("yyyy-MM-dd"),row.Wave,z,label);
                    }
                }
            });
            ready+=sessionReady;censored+=sessionCensored;coverage.Add(new{s.Date,Ready=sessionReady,Censored=sessionCensored});
            Console.WriteLine($"Validation {s.Date}: {sessionReady} real ready ticks.");
        }
        Write(Path.Combine(output,"validation-summary.json"),new{Schema="IndicatorYearEvaluation/v1",ResearchOnly=true,Scope="Chronologically reserved archive validation; prior strategy exposure, not certified untouched fresh data",
            ValidationWaves=validation.Select(r=>r.Row.Wave).Distinct().Count(),ValidationSessions=validation.Select(r=>r.Session).Distinct().Count(),ValidationSnapshots=validation.Length,
            RealReadyTicks=ready,RealCensoredTicks=censored,Coverage=coverage,
            Models=models.Select(m=>new{m.Variant,Score=Score(m.Model,validation),RealTick=real[m.Variant].Total,RealCalibration=real[m.Variant].Calibration,
                BySession=real[m.Variant].Sessions,Intervals=new{Brier=real[m.Variant].Bootstrap("Brier"),LogLoss=real[m.Variant].Bootstrap("LogLoss")},
                RealBrierGainVsGeometry=TickMetrics.PairedBrier(real[m.Variant],real["G"])}),StateGroups=groups,
            RealStateGroups=realGroups.OrderBy(g=>g.Key,StringComparer.Ordinal).Select(g=>new{Group=g.Key,Models=models.Select(m=>new{m.Variant,Metrics=g.Value[m.Variant].Total,Calibration=g.Value[m.Variant].Calibration})})});
        Write(Path.Combine(output,"verification.json"),new{Status="Passed",ResearchOnly=true,ValidationSelection=false,NoRefitToValidation=true,ValidationWaves=validation.Select(r=>r.Row.Wave).Distinct().Count(),RealReadyTicks=ready});return 0;
    }
    static object Cohort(YearModel model,LabelledRow[] rows,bool dc)
    {
        if(rows.Length==0)return new{Status="InsufficientEvidence",Snapshots=0};
        var weights=dc?Enumerable.Repeat(1.0,rows.Length).ToArray():WaveProtocol.Weights(rows.Select(r=>r.WeightRow).ToArray(),false);var mass=weights.Sum();
        return new{Status="Computed",Snapshots=rows.Length,Waves=rows.Select(r=>r.Row.Wave).Distinct().Count(),Sessions=rows.Select(r=>r.Session).Distinct().Count(),
            MeanProbability=rows.Select((r,i)=>weights[i]*OutcomeMath.Sigmoid(model.Logit(r.Row))).Sum()/mass,
            ObservedSuccess=rows.Select((r,i)=>weights[i]*r.Label).Sum()/mass,Metrics=Metrics(model,rows,weights)};
    }
    public static int SelfTest()
    {
        var r=new YearRow("w",1,1,true,true,-1,-1,1,"200>50>20",1,.5,[-1,.3,.01,-.2,-.5,-1],2,99,100,102);
        var ema=YearFeatures.Compose("GEMA",r);if(ema.Length!=5||ema[1]!=.5||ema[2]!=1||ema[3]!=1||ema[4]!=0)throw new Exception("Directional EMA fixture failed.");
        if(!ema.SequenceEqual(YearFeatures.Compose("GEMA",r with{Raw=[-1,.9,-.2,.8,-.5,-1],Context=0})))throw new Exception("ADX contaminated pure EMA.");
        var mixed=YearFeatures.Compose("GEMA",r with{Raw=[-1,.3,.01,-.2,0,-1]});if(mixed[3]!=0||mixed[4]!=0)throw new Exception("EMA equality fixture failed.");
        var a=YearFeatures.Compose("GADX",r);if(a.Length!=4||a[1]!=.3||a[2]!=.01||a[3]!=.2)throw new Exception("ADX fixture failed.");
        if(YearFeatures.FineStates.Any(state=>state.Length==0)||YearFeatures.FineState(100,100,99)!="Equality"||YearFeatures.FineState(101,99,100)!="20>200>50")throw new Exception("Fine EMA fixture failed.");
        if(YearFeatures.Compose("GBoth",r).Length!=8)throw new Exception("Combined dimension failed.");
        HeadRow[] originals=[new("w1","s",true,0,[1,2]),new("w1","s",false,0,[1,2]),new("w2","s",true,1,[1,2]),new("w2","s",false,1,[3,4])];
        double[] originalWeights=[.3,.7,.5,.5];var collapsed=Coalesce(originals,originalWeights);if(collapsed.Rows.Length!=3)throw new Exception("Coalescing label distinction failed.");
        var loss=WeightedHead.Evaluate(originals,originalWeights,[.2,.3,.4],.01);var other=WeightedHead.Evaluate(collapsed.Rows,collapsed.Weights,[.2,.3,.4],.01);
        if(Math.Abs(loss.Loss-other.Loss)>1e-12||loss.Gradient.Zip(other.Gradient,(a,b)=>Math.Abs(a-b)).Max()>1e-12)throw new Exception("Coalescing objective/gradient parity failed.");
        var ta=WaveProtocol.Transform(originals,originalWeights,[0,1]);var tb=WaveProtocol.Transform(collapsed.Rows,collapsed.Weights,[0,1]);
        if(ta.Means.Zip(tb.Means,(a,b)=>Math.Abs(a-b)).Max()>1e-12||ta.Scales.Zip(tb.Scales,(a,b)=>Math.Abs(a-b)).Max()>1e-12)throw new Exception("Coalescing transform parity failed.");
        Console.WriteLine("IndicatorYear self-test passed: literal features, direction, equality, contamination, dimensions, exact coalescing loss/gradient/transform parity.");return 0;
    }
}

sealed class YearSampler
{
    readonly Dictionary<string,(long Bucket,int Seen)> states=[];
    public bool Select(YearRow r,decimal stopGap,decimal targetGap)
    {
        var prior=states.GetValueOrDefault(r.Wave,(-1,0));var bucket=r.AtNs/1_000_000_000;bool accept=r.Dc||r.Native||bucket!=prior.Bucket;
        bool[] hit=[targetGap<=.25m,targetGap<=.5m,r.TargetDistance<=.1,r.TargetDistance<=.25,stopGap<=.25m,stopGap<=.5m,r.StopDistance<=.1,r.StopDistance<=.25];
        int seen=prior.Seen;for(int i=0;i<hit.Length;i++)if(hit[i]&&(seen&(1<<i))==0){seen|=1<<i;accept=true;}
        states[r.Wave]=(bucket,seen);return accept;
    }
}
