namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record FoldScore(string Fold, bool Valid, double? JointBrier, double? JointLogLoss,
    double? TickBrier=null,double? TickLogLoss=null);
public sealed record CandidateScore(HeadFamily Family,double Lambda,FoldScore[] Folds);
public sealed record SelectionResult(string Status,CandidateScore? Winner,CandidateScore[] Champions);
public static class WaveSelection
{
    public static SelectionResult Select(IReadOnlyList<CandidateScore> candidates,string[] requiredFolds,bool panelsReady=true)
    {
        if(requiredFolds.Length<3||requiredFolds.Distinct().Count()!=requiredFolds.Length)throw new ArgumentException("Three distinct forward folds required.");
        if(!panelsReady)return new("InsufficientValidation",null,[]);
        var eligible=candidates.Where(c=>c.Folds.Length==requiredFolds.Length
            &&c.Folds.Select(f=>f.Fold).Distinct().Count()==requiredFolds.Length
            &&requiredFolds.All(id=>c.Folds.Any(f=>f.Fold==id))
            &&c.Folds.All(f=>f.Valid&&f.JointBrier is {} b&&double.IsFinite(b)&&f.JointLogLoss is {} l&&double.IsFinite(l))).ToArray();
        var champions=eligible.GroupBy(c=>c.Family).Select(g=>Best(g.ToArray())).OrderBy(c=>Array.IndexOf(WaveProtocol.Simplicity,c.Family)).ToArray();
        return champions.Length==0?new("NoEligibleCandidate",null,[]):new("Selected",Best(champions),champions);
    }
    static CandidateScore Best(CandidateScore[] candidates)
    {
        var best=candidates[0];
        foreach(var c in candidates.Skip(1))
        {
            var b=c.Folds.Average(f=>f.JointBrier!.Value)-best.Folds.Average(f=>f.JointBrier!.Value);
            var l=c.Folds.Average(f=>f.JointLogLoss!.Value)-best.Folds.Average(f=>f.JointLogLoss!.Value);
            if(b < -WaveProtocol.Epsilon||Math.Abs(b)<=WaveProtocol.Epsilon&&(l < -WaveProtocol.Epsilon
                ||Math.Abs(l)<=WaveProtocol.Epsilon&&(c.Family==best.Family?c.Lambda>best.Lambda:
                    Array.IndexOf(WaveProtocol.Simplicity,c.Family)<Array.IndexOf(WaveProtocol.Simplicity,best.Family))))best=c;
        }
        return best;
    }
    public static bool RepeatableGain(FoldScore[] model,FoldScore[] control,FoldScore freshModel,FoldScore freshControl)
    {
        if(model.Length<3||model.Length!=control.Length||model.Select(f=>f.Fold).Distinct().Count()!=model.Length)return false;
        if(!model.All(m=>m.Valid&&m.JointBrier.HasValue)||!control.All(c=>c.Valid&&c.JointBrier.HasValue))return false;
        var gains=model.Select(m=>control.SingleOrDefault(c=>c.Fold==m.Fold)?.JointBrier-m.JointBrier).ToArray();
        if(gains.Any(g=>!g.HasValue||!double.IsFinite(g.Value))||gains.Count(g=>g>WaveProtocol.Epsilon)<Math.Ceiling(2.0*model.Length/3)
            ||gains.Average(g=>g!.Value)<=WaveProtocol.Epsilon)return false;
        return freshModel.Valid&&freshControl.Valid&&Gain(freshControl.JointBrier,freshModel.JointBrier,true)
            &&Gain(freshControl.TickBrier,freshModel.TickBrier,true)&&Gain(freshControl.JointLogLoss,freshModel.JointLogLoss,false)
            &&Gain(freshControl.TickLogLoss,freshModel.TickLogLoss,false);
    }
    static bool Gain(double? c,double? m,bool strict)=>c.HasValue&&m.HasValue&&double.IsFinite(c.Value)&&double.IsFinite(m.Value)
        &&(strict?c-m>WaveProtocol.Epsilon:c-m>=-WaveProtocol.Epsilon);
    public static string Variation(IEnumerable<double> ranges)
    {
        var a=ranges.Order().ToArray();if(a.Any(x=>!double.IsFinite(x)||x<0||x>1))throw new ArgumentException("Invalid probability range.");
        if(a.Length==0)return "InsufficientDynamicEvidence";
        var median=(a[(a.Length-1)/2]+a[a.Length/2])/2;
        return median<=.01?"NoDynamicUsefulness":"Nonflat";
    }
    public static string Conclusion(bool supported,bool comparisonsAvailable,bool repeatable,string variation)
        =>!supported||!comparisonsAvailable||variation=="InsufficientDynamicEvidence"?"Insufficient evidence":
            repeatable&&variation=="Nonflat"?"Favorable exploratory signal":"No demonstrated advantage";
}

public sealed record MetricSums(double Mass,double Brier,double Loss,double[] BinMass,double[] BinProbability,double[] BinOutcome)
{
    public string Status=>Mass>0?"Computed":"InsufficientEvidence";
    [System.Text.Json.Serialization.JsonIgnore]
    public double MeanBrier=>Brier/Mass;
    [System.Text.Json.Serialization.JsonIgnore]
    public double MeanLoss=>Loss/Mass;
    [System.Text.Json.Serialization.JsonIgnore]
    public double Ece=>Enumerable.Range(0,10).Where(i=>BinMass[i]>0).Sum(i=>Math.Abs(BinProbability[i]-BinOutcome[i]))/Mass;
    [System.Text.Json.Serialization.JsonPropertyName("MeanBrier")]
    public double? ReportedBrier=>Mass>0?MeanBrier:null;
    [System.Text.Json.Serialization.JsonPropertyName("MeanLoss")]
    public double? ReportedLoss=>Mass>0?MeanLoss:null;
    [System.Text.Json.Serialization.JsonPropertyName("Ece")]
    public double? ReportedEce=>Mass>0?Ece:null;
}
/// <summary>Exact additive clock metrics. Bootstrap repeats blocks; it never renormalizes waves.</summary>
public sealed class TickMetrics
{
    readonly Dictionary<string,MutableSums> sessions=new(StringComparer.Ordinal);
    readonly Dictionary<string,(double Min,double Max,long Count)> ranges=new(StringComparer.Ordinal);
    readonly HashSet<string>[] binWaves=Enumerable.Range(0,10).Select(_=>new HashSet<string>(StringComparer.Ordinal)).ToArray();
    readonly int[] binCounts=new int[10];
    public void Add(string session,string wave,double logit,int label,double weight=1)
    {
        if(!double.IsFinite(weight)||weight<=0)throw new ArgumentException("Positive metric weight required.");
        var loss=OutcomeMath.Loss(logit,label);var p=OutcomeMath.Sigmoid(logit);var bin=ResearchMetrics.BinIndex(p);
        if(!sessions.TryGetValue(session,out var sums))sessions[session]=sums=new();
        sums.Mass+=weight;sums.Brier+=weight*Math.Pow(p-label,2);sums.Loss+=weight*loss;
        sums.BinMass[bin]+=weight;sums.BinProbability[bin]+=weight*p;sums.BinOutcome[bin]+=weight*label;
        binCounts[bin]++;binWaves[bin].Add(wave);
        ranges[wave]=ranges.TryGetValue(wave,out var r)?(Math.Min(r.Min,p),Math.Max(r.Max,p),r.Count+1):(p,p,1);
    }
    public IReadOnlyDictionary<string,MetricSums> Sessions=>sessions.ToDictionary(k=>k.Key,k=>k.Value.Value());
    public double[] Ranges=>ranges.Values.Where(r=>r.Count>=2).Select(r=>r.Max-r.Min).ToArray();
    public CalibrationBin[] Calibration
    {
        get{var total=Total;return Enumerable.Range(0,10).Select(i=>new CalibrationBin(i,binCounts[i],binWaves[i].Count,
            sessions.Values.Count(s=>s.BinMass[i]>0),total.BinMass[i],total.BinMass[i]>0?total.BinProbability[i]/total.BinMass[i]:null,
            total.BinMass[i]>0?total.BinOutcome[i]/total.BinMass[i]:null)).ToArray();}
    }
    public MetricSums Total=>Combine(Sessions.Values);
    public static MetricSums Combine(IEnumerable<MetricSums> blocks)
    {
        var result=new MutableSums();foreach(var b in blocks){result.Mass+=b.Mass;result.Brier+=b.Brier;result.Loss+=b.Loss;
            for(int i=0;i<10;i++){result.BinMass[i]+=b.BinMass[i];result.BinProbability[i]+=b.BinProbability[i];result.BinOutcome[i]+=b.BinOutcome[i];}}
        return result.Value();
    }
    public MetricInterval Bootstrap(string metric)
    {
        var blocks=Sessions.OrderBy(k=>k.Key,StringComparer.Ordinal).Select(k=>k.Value).ToArray();
        if(blocks.Length<2)return new("InsufficientUncertainty",null,null);
        var random=new Random(20261129);var values=new double[2000];
        for(int b=0;b<values.Length;b++){var s=Combine(Enumerable.Range(0,blocks.Length).Select(_=>blocks[random.Next(blocks.Length)]));
            values[b]=metric switch{"Brier"=>s.MeanBrier,"LogLoss"=>s.MeanLoss,"ECE"=>s.Ece,_=>throw new ArgumentException("Unknown metric.")};}
        Array.Sort(values);double At(double q){var x=q*1999;int lo=(int)x;return values[lo]+(x-lo)*(values[Math.Min(lo+1,1999)]-values[lo]);}
        return new("DescriptiveSessionBootstrap",At(.025),At(.975));
    }
    public static MetricInterval PairedBrier(TickMetrics model,TickMetrics control)
    {
        var a=model.Sessions.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray();var c=control.Sessions;
        if(a.Length<2)return new("InsufficientUncertainty",null,null);
        if(a.Length!=c.Count||a.Any(x=>!c.ContainsKey(x.Key)||c[x.Key].Mass!=x.Value.Mass))throw new ArgumentException("Paired session mass differs.");
        var random=new Random(20261129);var values=new double[2000];
        for(int b=0;b<2000;b++){double mass=0,diff=0;for(int draw=0;draw<a.Length;draw++){var block=a[random.Next(a.Length)];mass+=block.Value.Mass;diff+=c[block.Key].Brier-block.Value.Brier;}values[b]=diff/mass;}
        Array.Sort(values);double At(double q){var x=q*1999;int lo=(int)x;return values[lo]+(x-lo)*(values[Math.Min(lo+1,1999)]-values[lo]);}
        return new("DescriptiveSessionBootstrap",At(.025),At(.975));
    }
    sealed class MutableSums
    {
        public double Mass,Brier,Loss;public readonly double[] BinMass=new double[10],BinProbability=new double[10],BinOutcome=new double[10];
        public MetricSums Value()=>new(Mass,Brier,Loss,(double[])BinMass.Clone(),(double[])BinProbability.Clone(),(double[])BinOutcome.Clone());
    }
}
