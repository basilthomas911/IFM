namespace TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

public sealed record KktCheck(double Objective,double[] Gradient,double ProjectedGradient,bool Feasible);
public sealed record KktAttempt(WeightedHeadFit Result,string Method,int LbfgsIterations,string LbfgsStatus,int ProjectedIterations,string? ProjectedStatus,KktCheck Certificate);
public static class KktSolver
{
    public const string Rule="Existing unconstrained L-BFGS maximum10000 updates; accept only converged, beta_geometry>=0 and independently scalar-recomputed original constrained projectedgradient<=1e-6. Negative beta is never clipped: genuine projected-GD from zero may use remaining combined10000 update budget. Same frozen weighted logistic+L2 objective; no validation use.";
    public static KktCheck Check(IReadOnlyList<HeadRow> rows,double[] weights,double lambda,HeadFit fit)
    {
        var gradient=new double[fit.Coefficients.Length+1];double objective=0;var mass=weights.Sum();
        for(int i=0;i<rows.Count;i++)
        {
            var r=rows[i];double z=fit.Intercept;for(int j=0;j<r.Features.Length;j++)z+=fit.Coefficients[j]*r.Features[j];
            var e=Math.Exp(-Math.Abs(z));var residual=r.Label==1?(z>=0?-e/(1+e):-1/(1+e)):(z>=0?1/(1+e):e/(1+e));
            var w=weights[i]/mass;objective+=w*(Math.Max(r.Label==1?-z:z,0)+OutcomeMath.Log1P(e));
            gradient[0]+=w*residual;for(int j=0;j<r.Features.Length;j++)gradient[j+1]+=w*residual*r.Features[j];
        }
        for(int j=0;j<fit.Coefficients.Length;j++){objective+=lambda*.5*fit.Coefficients[j]*fit.Coefficients[j];gradient[j+1]+=lambda*fit.Coefficients[j];}
        var theta=new[]{fit.Intercept}.Concat(fit.Coefficients).ToArray();double norm=0;
        for(int j=0;j<theta.Length;j++)norm=Math.Max(norm,Math.Abs(theta[j]-(j==1?Math.Max(0,theta[j]-gradient[j]):theta[j]-gradient[j])));
        return new(objective,gradient,norm,fit.Coefficients[0]>=0&&theta.All(double.IsFinite)&&double.IsFinite(objective)&&gradient.All(double.IsFinite));
    }
    public static KktAttempt Fit(IReadOnlyList<HeadRow> rows,double[] weights,double lambda)
    {
        var first=WeightedHead.Fit(rows,weights,lambda,false,10000);WeightedHeadFit result=first;int pgIterations=0;string? pgStatus=null;var method="L-BFGS feasible optimum certificate";
        if(first.Fit.Coefficients[0]<0&&first.Fit.Iterations<10000)
        {
            result=WeightedHead.Fit(rows,weights,lambda,true,10000-first.Fit.Iterations);pgIterations=result.Fit.Iterations;pgStatus=result.Status;method="L-BFGS infeasible; genuine projected-GD from zero using remaining budget";
        }
        var check=Check(rows,weights,lambda,result.Fit);bool certified=result.Fit.Converged&&check.Feasible&&check.ProjectedGradient<=1e-6;
        var status=certified?"Converged":"KktNotCertified";var fit=result.Fit with{Converged=certified,GradientInfinity=check.ProjectedGradient,Loss=check.Objective,Iterations=first.Fit.Iterations+pgIterations};
        return new(new(fit,check.ProjectedGradient,status),method,first.Fit.Iterations,first.Status,pgIterations,pgStatus,check);
    }
    public static void SelfTest()
    {
        HeadRow[] rows=[new("a","s",true,0,[-2]),new("b","s",true,0,[-1]),new("c","s",true,1,[1]),new("d","s",true,1,[2])];double[] weights=[1,2,2,1];
        var positive=Fit(rows,weights,.1);if(!positive.Result.Fit.Converged||positive.Result.Fit.Coefficients[0]<=0||positive.Certificate.ProjectedGradient>1e-6)throw new Exception("Feasible L-BFGS constrained optimum certificate fixture failed.");
        var theta=new[]{positive.Result.Fit.Intercept}.Concat(positive.Result.Fit.Coefficients).ToArray();var core=WeightedHead.Evaluate(rows,weights,theta,.1);
        if(Math.Abs(core.Loss-positive.Certificate.Objective)>1e-12||core.Gradient.Zip(positive.Certificate.Gradient,(a,b)=>Math.Abs(a-b)).Max()>1e-12)throw new Exception("Independent scalar same-objective/gradient fixture failed.");
        var negative=Fit(rows.Select(r=>r with{Label=1-r.Label}).ToArray(),weights,.1);
        if(!negative.Result.Fit.Converged||negative.ProjectedStatus is null||negative.Result.Fit.Coefficients[0]!=0||negative.Result.Fit.Iterations>10000)throw new Exception("Infeasible unconstrained solution genuine projected boundary fixture failed.");
        var infeasible=Check(rows,weights,.1,positive.Result.Fit with{Coefficients=[-1]});if(infeasible.Feasible)throw new Exception("Negative slope feasibility rejection failed.");
    }
}
