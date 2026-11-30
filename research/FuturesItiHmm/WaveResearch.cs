using System.Numerics;

namespace TomasAI.IFM.Research.FuturesItiHmm;

public enum WaveCell { BothNear, TargetNear, StopNear, Interior }
public enum HeadFamily { Rate, GOnly, LDirect, GDirect, LHMM, GNoMemory, GHMM }
public sealed record WaveRow(string Wave, string Session, string Source, long Order, bool Dc,
    bool Native, int Label, double StopDistance, double TargetDistance, double[] Features);

/// <summary>Frozen local research protocol. No host, market connection or trading writes.</summary>
public static class WaveProtocol
{
    public const string Schema = "FuturesItiHmmResearch/v2";
    public const string SnapshotClock = "SnapshotClock/v2", Weighting = "PhaseBalanced/v2", RealClock = "RealTick/v1";
    public const double Epsilon = 1e-10;
    public static readonly double[] Lambdas = [1e-6,1e-5,1e-4,.001,.01,.1,1,10];
    public static readonly HeadFamily[] Simplicity = [HeadFamily.Rate,HeadFamily.GOnly,HeadFamily.LDirect,
        HeadFamily.GDirect,HeadFamily.LHMM,HeadFamily.GNoMemory,HeadFamily.GHMM];
    public static WaveCell Cell(double stop, double target)
    {
        if (!double.IsFinite(stop) || !double.IsFinite(target) || stop <= 0 || target <= 0)
            throw new ArgumentException("Positive unresolved geometry required.");
        return stop <= .1 ? target <= .1 ? WaveCell.BothNear : WaveCell.StopNear
            : target <= .1 ? WaveCell.TargetNear : WaveCell.Interior;
    }
    public static double[] Weights(IReadOnlyList<WaveRow> rows, bool training)
    {
        var result = new double[rows.Count];
        if (rows.Select(r => (r.Wave,r.Source)).Distinct().Count() != rows.Count)
            throw new ArgumentException("Duplicate wave/source snapshot.");
        foreach (var wave in Enumerable.Range(0,rows.Count).GroupBy(i => rows[i].Wave))
        {
            if (wave.Select(i => (rows[i].Session,rows[i].Label)).Distinct().Count() != 1)
                throw new ArgumentException("Inconsistent wave identity/label.");
            var dc = wave.Where(i => rows[i].Dc).ToArray();
            if (dc.Length > 1) throw new ArgumentException("Multiple initial anchors.");
            var later = wave.Where(i => !rows[i].Dc).ToArray();
            if (dc.Length == 1 && later.Any(i => rows[i].Order <= rows[dc[0]].Order))
                throw new ArgumentException("Later rows must follow the DC source order.");
            var cells = later.GroupBy(i => Cell(rows[i].StopDistance,rows[i].TargetDistance)).ToArray();
            var laterMass = training && dc.Length == 1 ? cells.Length > 0 ? .5 : 0 : 1;
            foreach (var cell in cells)
                foreach (var i in cell) result[i] = laterMass / (cells.Length * cell.Count());
            if (dc.Length == 1) result[dc[0]] = training && cells.Length > 0 ? .5 : 1;
        }
        return result;
    }
    public static FeatureTransform Transform(IReadOnlyList<HeadRow> rows, double[] weights, int[] columns)
    {
        if (rows.Count == 0 || weights.Length != rows.Count || weights.Any(w => !double.IsFinite(w) || w <= 0)
            || columns.Distinct().Count() != columns.Length) throw new ArgumentException("Weighted transform input invalid.");
        var means = new double[columns.Length]; var scales = new double[columns.Length]; var mass = weights.Sum();
        for (int j=0;j<columns.Length;j++)
        {
            var values=rows.Select(r=>r.Features[columns[j]]).ToArray();
            if (values.Any(x=>!double.IsFinite(x))) throw new ArgumentException("Finite features required.");
            means[j]=values.Select((x,i)=>weights[i]*x).Sum()/mass;
            scales[j]=Math.Max(1e-6,Math.Sqrt(values.Select((x,i)=>weights[i]*Math.Pow(x-means[j],2)).Sum()/mass));
        }
        return new(means,scales,(int[])columns.Clone());
    }
    public static int Dimension(HeadFamily f) => f switch { HeadFamily.Rate=>0, HeadFamily.GOnly=>1,
        HeadFamily.GDirect=>23, HeadFamily.GHMM or HeadFamily.GNoMemory=>25, _=>22 };
    public static int[] Continuous(HeadFamily f) => f switch {
        HeadFamily.Rate=>[], HeadFamily.GOnly=>[0], HeadFamily.GDirect or HeadFamily.GHMM or HeadFamily.GNoMemory=>[0,8,9,10,11,12,13,14,19,20,21],
        HeadFamily.LDirect=>HeadSchema.DirectContinuous, _=>HeadSchema.Continuous };
    public static double[] Geometry(HeadFamily f, double[] alpha, int lastEvent, int context, int sign,
        double[] raw, double[] geometry, double eventAge, bool native)
    {
        if (raw.Length!=7 || geometry.Length!=5 || alpha.Length!=3 || lastEvent is <0 or >5 || context is <0 or >4
            || sign is not (-1 or 1) || !double.IsFinite(eventAge) || eventAge<0)
            throw new ArgumentException("Invalid snapshot schema.");
        Cell(geometry[0],geometry[1]);
        var full=HeadSchema.Compose(alpha,lastEvent,context,sign,raw,geometry);
        if(f==HeadFamily.Rate)return [];
        if(f==HeadFamily.LHMM)return full;
        if(f==HeadFamily.LDirect)return HeadSchema.Direct(full,raw[3],raw[6]);
        var r=Math.Log(geometry[0])-Math.Log(geometry[1]);
        if(f==HeadFamily.GOnly)return [r];
        double[] v=[lastEvent==0?1:0,lastEvent==1?1:0,lastEvent==2?1:0,lastEvent==3?1:0,lastEvent==4?1:0,
            sign,geometry[2],geometry[3],geometry[4],raw[1],raw[2],sign*raw[3],raw[4],raw[5],
            context==0?1:0,context==1?1:0,context==2?1:0,context==4?1:0,raw[3],raw[6],Math.Log(1+eventAge),native?1:0];
        return f==HeadFamily.GDirect?[r,..v]:[r,..v,alpha[0],alpha[1]];
    }
}

public sealed record WeightedHeadFit(HeadFit Fit, double ProjectedGradient, string Status);
public static class WeightedHead
{
    public static HeadEvaluation Evaluate(IReadOnlyList<HeadRow> rows,double[] weights,double[] theta,double lambda)
        =>new Problem(rows,weights).Evaluate(theta,lambda);
    sealed class Problem
    {
        readonly double[][] x;readonly int[] y;readonly double[] w;readonly int dimension;
        public Problem(IReadOnlyList<HeadRow> rows,double[] weights)
        {
            if(rows.Count==0||weights.Length!=rows.Count||weights.Any(v=>!double.IsFinite(v)||v<=0))throw new ArgumentException("Invalid weighted rows.");
            dimension=rows[0].Features.Length;
            if(rows.Any(r=>r.Label is not(0 or 1)||r.Features.Length!=dimension||r.Features.Any(v=>!double.IsFinite(v))))throw new ArgumentException("Invalid features.");
            x=rows.Select(r=>r.Features).ToArray();y=rows.Select(r=>r.Label).ToArray();var mass=weights.Sum();
            if(!double.IsFinite(mass))throw new ArgumentException("Invalid weight mass.");w=weights.Select(v=>v/mass).ToArray();
        }
        public HeadEvaluation Evaluate(double[] theta,double lambda)
        {
            if(theta.Length!=dimension+1||theta.Any(v=>!double.IsFinite(v))||lambda<=0||!double.IsFinite(lambda))throw new ArgumentException("Invalid head parameters.");
            HeadEvaluation Part(int start,int end)
            {
            double loss=0;var gradient=new double[theta.Length];int width=Vector<double>.Count;
            for(int n=start;n<end;n++)
            {
                var row=x[n];double z=theta[0];int j=0;
                for(;j+width<=dimension;j+=width)z+=Vector.Dot(new Vector<double>(row,j),new Vector<double>(theta,j+1));
                for(;j<dimension;j++)z+=theta[j+1]*row[j];
                if(!double.IsFinite(z))throw new HmmNumericalException("Weighted logit overflow.");
                var e=Math.Exp(-Math.Abs(z));loss+=w[n]*(Math.Max(y[n]==1?-z:z,0)+OutcomeMath.Log1P(e));
                var residual=w[n]*(y[n]==1?(z>=0?-e/(1+e):-1/(1+e)):(z>=0?1/(1+e):e/(1+e)));
                gradient[0]+=residual;var r=new Vector<double>(residual);j=0;
                for(;j+width<=dimension;j+=width)(new Vector<double>(gradient,j+1)+new Vector<double>(row,j)*r).CopyTo(gradient,j+1);
                for(;j<dimension;j++)gradient[j+1]+=residual*row[j];
            }
            return new(loss,gradient);
            }
            int parts=x.Length>=2048?4:1;var chunks=new HeadEvaluation[parts];
            if(parts==1)chunks[0]=Part(0,x.Length);
            else Parallel.For(0,parts,new ParallelOptions{MaxDegreeOfParallelism=4},i=>chunks[i]=Part(i*x.Length/parts,(i+1)*x.Length/parts));
            double loss=0;var gradient=new double[theta.Length];
            // Fixed partition/reduction order makes results independent of task scheduling.
            foreach(var chunk in chunks){loss+=chunk.Loss;for(int j=0;j<gradient.Length;j++)gradient[j]+=chunk.Gradient[j];}
            for(int j=1;j<theta.Length;j++){loss+=lambda*.5*theta[j]*theta[j];gradient[j]+=lambda*theta[j];}
            if(!double.IsFinite(loss)||gradient.Any(v=>!double.IsFinite(v)))throw new HmmNumericalException("Weighted loss overflow.");
            return new(loss,gradient);
        }
    }
    public static WeightedHeadFit Fit(IReadOnlyList<HeadRow> rows,double[] weights,double lambda,bool constrain,
        int? maximumIterations=null)
    {
        if(rows.Select(r=>r.Label).Distinct().Count()!=2)throw new ArgumentException("Both classes required.");
        var problem=new Problem(rows,weights);var theta=new double[rows[0].Features.Length+1]; var current=problem.Evaluate(theta,lambda);
        var history=new List<(double[] S,double[] Y,double Rho)>();int cap=maximumIterations??(constrain?10000:1000);
        for(int iteration=0;iteration<=cap;iteration++)
        {
            double norm=0;
            for(int j=0;j<theta.Length;j++)norm=Math.Max(norm,Math.Abs(theta[j]-(constrain&&j==1?Math.Max(0,theta[j]-current.Gradient[j]):theta[j]-current.Gradient[j])));
            if(norm<=1e-6||iteration==cap)return Result(norm<=1e-6?"Converged":"MaximumIterations",iteration,norm);
            var direction=current.Gradient.Select(x=>-x).ToArray();
            if(!constrain&&history.Count>0)
            {
                var q=(double[])current.Gradient.Clone();var a=new double[history.Count];
                for(int k=history.Count-1;k>=0;k--){a[k]=history[k].Rho*Dot(history[k].S,q);Add(q,history[k].Y,-a[k]);}
                var last=history[^1];var scale=Dot(last.S,last.Y)/Dot(last.Y,last.Y);direction=q.Select(x=>x*scale).ToArray();
                for(int k=0;k<history.Count;k++)Add(direction,history[k].S,a[k]-history[k].Rho*Dot(history[k].Y,direction));
                for(int j=0;j<direction.Length;j++)direction[j]=-direction[j];
                if(Dot(direction,current.Gradient)>=0){history.Clear();direction=current.Gradient.Select(x=>-x).ToArray();}
            }
            double step=1; double[]? candidate=null;HeadEvaluation? value=null;
            for(int search=0;search<60;search++,step*=.5)
            {
                var trial=theta.Zip(direction,(t,d)=>t+step*d).ToArray();if(constrain)trial[1]=Math.Max(0,trial[1]);
                var v=problem.Evaluate(trial,lambda);
                if(v.Loss<=current.Loss+1e-4*Dot(current.Gradient,trial.Zip(theta,(a,b)=>a-b).ToArray())){candidate=trial;value=v;break;}
            }
            if(candidate is null)return Result("LineSearchFailed",iteration,norm);
            var s=candidate.Zip(theta,(a,b)=>a-b).ToArray();var y=value!.Gradient.Zip(current.Gradient,(a,b)=>a-b).ToArray();var sy=Dot(s,y);
            if(!constrain&&sy>1e-12){history.Add((s,y,1/sy));if(history.Count>10)history.RemoveAt(0);}
            theta=candidate;current=value;
        }
        throw new InvalidOperationException();
        WeightedHeadFit Result(string status,int i,double norm)=>new(new(theta[0],theta.Skip(1).ToArray(),lambda,i,current.Loss,norm,status=="Converged"),norm,status);
    }
    static double Dot(double[] a,double[] b){double x=0;for(int i=0;i<a.Length;i++)x+=a[i]*b[i];return x;}
    static void Add(double[] a,double[] b,double scale){for(int i=0;i<a.Length;i++)a[i]+=scale*b[i];}
}
