namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record ScoredRow(string Wave, string Session, bool DcAnchor, int Label, double[] Logits, int Direction = 1, int Context = 3, double Adx = 0);
public sealed record CalibrationBin(int Index, int Forecasts, int Waves, int Sessions, double Mass, double? MeanProbability, double? SuccessRate);
public sealed record MetricPanel(string Status, int Forecasts, int Waves, int Sessions, double Mass,
    double? Brier, double? LogLoss, double? Ece, CalibrationBin[] Bins);
public sealed record MetricInterval(string Status, double? Lower, double? Upper);
public static class ResearchMetrics
{
    public static int BinIndex(double probability)
    {
        if(!double.IsFinite(probability)||probability<0||probability>1)throw new ArgumentException("Probability outside [0,1].");
        return probability==1?9:(int)(probability*10);
    }
    public static MetricPanel Panel(IReadOnlyList<ScoredRow> rows, int model, bool dc)
    {
        var eligible = rows.Where(r => r.DcAnchor == dc).ToArray();
        if (dc && eligible.GroupBy(r => r.Wave).Any(g => g.Count() != 1)) throw new ArgumentException("Multiple DC anchors for one wave.");
        var counts = eligible.GroupBy(r => r.Wave).ToDictionary(g => g.Key, g => g.Count());
        return Weighted(eligible, model, eligible.Select(r => dc ? 1.0 : 1.0 / counts[r.Wave]).ToArray());
    }
    public static MetricPanel Weighted(IReadOnlyList<ScoredRow> rows, int model, double[] weights)
    {
        if (rows.Count != weights.Length || weights.Any(x => !double.IsFinite(x) || x <= 0)) throw new ArgumentException("Positive finite panel weights required.");
        var bins = new CalibrationBin[10]; var mass = weights.Sum(); double brier = 0, loss = 0, ece = 0;
        var binRows = Enumerable.Range(0, 10).Select(_ => new List<int>()).ToArray();
        for (int i = 0; i < rows.Count; i++)
        {
            var z = rows[i].Logits[model]; var p = OutcomeMath.Sigmoid(z);
            loss += weights[i] * OutcomeMath.Loss(z, rows[i].Label); brier += weights[i] * Math.Pow(p - rows[i].Label, 2);
            binRows[BinIndex(p)].Add(i);
        }
        for (int b = 0; b < 10; b++)
        {
            var indices = binRows[b]; var w = indices.Sum(i => weights[i]);
            var probability = w > 0 ? indices.Sum(i => weights[i] * OutcomeMath.Sigmoid(rows[i].Logits[model])) / w : (double?)null;
            var rate = w > 0 ? indices.Sum(i => weights[i] * rows[i].Label) / w : (double?)null;
            if (w > 0) ece += w * Math.Abs(probability!.Value - rate!.Value);
            bins[b] = new(b, indices.Count, indices.Select(i => rows[i].Wave).Distinct().Count(),
                indices.Select(i => rows[i].Session).Distinct().Count(), w, probability, rate);
        }
        return new(mass > 0 ? "Computed" : "InsufficientEvidence", rows.Count, rows.Select(r => r.Wave).Distinct().Count(),
            rows.Select(r => r.Session).Distinct().Count(), mass, mass > 0 ? brier / mass : null,
            mass > 0 ? loss / mass : null, mass > 0 ? ece / mass : null, bins);
    }
    public static MetricInterval BootstrapBrierDifference(IReadOnlyList<ScoredRow> rows, int otherModel, bool dc)
    {
        var eligible = rows.Where(r => r.DcAnchor == dc).ToArray(); var sessions = eligible.Select(r => r.Session).Distinct().Order().ToArray();
        if (sessions.Length < 2) return new("InsufficientUncertainty", null, null);
        Panel(eligible,0,dc);Panel(eligible,otherModel,dc);
        var counts = eligible.GroupBy(r => r.Wave).ToDictionary(g => g.Key, g => g.Count());
        var blocks = sessions.Select(s => eligible.Where(r => r.Session == s).ToArray()).ToArray();
        var rng = new Random(20261129); var values = new double[2000];
        for (int b = 0; b < values.Length; b++)
        {
            double mass = 0, difference = 0;
            for (int draw = 0; draw < sessions.Length; draw++)
                foreach (var row in blocks[rng.Next(sessions.Length)])
                {
                    var w = dc ? 1.0 : 1.0 / counts[row.Wave]; mass += w;
                    var p = OutcomeMath.Sigmoid(row.Logits[0]); var q = OutcomeMath.Sigmoid(row.Logits[otherModel]);
                    difference += w * (Math.Pow(p - row.Label, 2) - Math.Pow(q - row.Label, 2));
                }
            values[b] = difference / mass;
        }
        Array.Sort(values);
        double Percentile(double p) { var index = p * (values.Length - 1); var lo = (int)index; var hi = Math.Min(lo + 1, values.Length - 1); return values[lo] + (index - lo) * (values[hi] - values[lo]); }
        return new("DescriptiveSessionBootstrap", Percentile(.025), Percentile(.975));
    }
    public static IReadOnlyDictionary<string,MetricInterval> BootstrapMetrics(IReadOnlyList<ScoredRow> rows,int model,bool dc)
    {
        var eligible=rows.Where(r=>r.DcAnchor==dc).ToArray();var sessions=eligible.Select(r=>r.Session).Distinct().Order().ToArray();
        string[] names=["Brier","LogLoss","ECE"];
        if(sessions.Length<2)return names.ToDictionary(x=>x,_=>new MetricInterval("InsufficientUncertainty",null,null));
        Panel(eligible,model,dc);
        var counts=eligible.GroupBy(r=>r.Wave).ToDictionary(g=>g.Key,g=>g.Count());
        var blocks=sessions.Select(s=>eligible.Where(r=>r.Session==s).ToArray()).ToArray();
        var rng=new Random(20261129);var samples=names.ToDictionary(x=>x,_=>new double[2000]);
        for(int b=0;b<2000;b++)
        {
            var resampled=new List<ScoredRow>();var weights=new List<double>();
            for(int draw=0;draw<sessions.Length;draw++)
                foreach(var row in blocks[rng.Next(sessions.Length)])
                {resampled.Add(row);weights.Add(dc?1:1.0/counts[row.Wave]);}
            var result=Weighted(resampled,model,weights.ToArray());
            samples["Brier"][b]=result.Brier!.Value;samples["LogLoss"][b]=result.LogLoss!.Value;samples["ECE"][b]=result.Ece!.Value;
        }
        return samples.ToDictionary(p=>p.Key,p=>
        {
            Array.Sort(p.Value);
            double At(double quantile){var x=quantile*1999;int lo=(int)x;return p.Value[lo]+(x-lo)*(p.Value[Math.Min(lo+1,1999)]-p.Value[lo]);}
            return new MetricInterval("DescriptiveSessionBootstrap",At(.025),At(.975));
        });
    }
    public static HeadFit Select(IReadOnlyList<HeadFit> candidates, IReadOnlyList<HeadRow> validationAnchors)
    {
        if (validationAnchors.Count == 0 || validationAnchors.Any(r => !r.DcAnchor)
            || validationAnchors.Select(r => r.Wave).Distinct().Count() != validationAnchors.Count)
            throw new InvalidOperationException("InsufficientValidation: common initial DC anchors required.");
        HeadFit? best = null; MetricPanel? bestMetric = null;
        foreach (var fit in candidates.Where(f => f.Converged))
        {
            var scores = validationAnchors.Select(r => new ScoredRow(r.Wave,r.Session,true,r.Label,[OutcomeHead.Logit(fit,r.Features)])).ToArray();
            var metric = Panel(scores, 0, true);
            if (best is null || metric.Brier < bestMetric!.Brier - 1e-10
                || Math.Abs(metric.Brier!.Value - bestMetric!.Brier!.Value) <= 1e-10
                && (metric.LogLoss < bestMetric.LogLoss - 1e-10
                    || Math.Abs(metric.LogLoss!.Value - bestMetric.LogLoss!.Value) <= 1e-10 && fit.Lambda > best.Lambda))
            { best = fit; bestMetric = metric; }
        }
        return best ?? throw new InvalidOperationException("ModelFitFailed: no converged head candidate.");
    }
}
