"""Independent full-feature HMM-year head and clock audit; stdlib only.

--phase fit: HeadTraining/Tune only, no Validation files opened.
--phase validation: requires the frozen four-head lock first.
"""
import argparse
import collections
import json
import math
from pathlib import Path

import verify_hmm_year as hmm
from verify_indicator_year import phase_weights, Sums, choose, paired_bootstrap, ema_state, context, fine_state
from verify_indicator_ablation import LAMBDAS, sigmoid, stable_loss

FAMILY_IDS={"GOnly":1,"GDirect":3,"GHMM":6,"GNoMemory":5}


def solver_fixtures():
    """Independent Newton solution checks feasible-interior versus true boundary KKT."""
    x=[-2.,-1.,1.,3.]
    penalty=.2
    def evaluate(theta,labels):
        loss=penalty*.5*theta[1]**2
        gradient=[0.,penalty*theta[1]]
        hessian=[0.,0.,penalty]
        for value,y in zip(x,labels):
            z=theta[0]+theta[1]*value
            p=sigmoid(z)
            loss+=stable_loss(z,y)/4
            gradient[0]+=(p-y)/4
            gradient[1]+=(p-y)*value/4
            v=p*(1-p)/4
            hessian[0]+=v
            hessian[1]+=v*value
            hessian[2]+=v*value*value
        return loss,gradient,hessian
    def solve(labels):
        theta=[0.,0.]
        for _ in range(100):
            loss,g,h=evaluate(theta,labels)
            if max(map(abs,g))<=1e-13:
                return theta
            determinant=h[0]*h[2]-h[1]*h[1]
            direction=[(h[2]*g[0]-h[1]*g[1])/determinant,(-h[1]*g[0]+h[0]*g[1])/determinant]
            step=1.
            for _ in range(50):
                trial=[a-step*b for a,b in zip(theta,direction)]
                if evaluate(trial,labels)[0] <= loss-1e-4*step*sum(a*b for a,b in zip(g,direction)):
                    theta=trial
                    break
                step*=.5
            else:
                raise AssertionError("Independent Newton fixture line search failed")
        raise AssertionError("Independent Newton fixture did not converge")
    positive=solve([0,0,1,1])
    assert positive[1]>0 and max(map(abs,evaluate(positive,[0,0,1,1])[1]))<=1e-12
    negative=solve([1,1,0,0])
    assert negative[1]<0
    boundary=[0.,0.]
    _,g,_=evaluate(boundary,[1,1,0,0])
    assert abs(g[0])<=1e-12 and g[1]>0
    projected=[g[0],boundary[1]-max(0,boundary[1]-g[1])]
    assert max(map(abs,projected))<=1e-12
    clipped=[negative[0],0.]
    assert abs(evaluate(clipped,[1,1,0,0])[1][0])>1e-3,"Fixture must catch clipping without boundary refit"
    return {"Status":"Passed","FeasibleInterior":positive,"NegativeUnconstrained":negative,
            "BoundaryOptimum":boundary,"BoundaryGeometryDerivative":g[1],
            "ClippedUnconstrainedInterceptGradient":evaluate(clipped,[1,1,0,0])[1][0]}


class Clocks:
    def __init__(self,args,manifest,artifact):
        self.args,self.manifest,self.artifact=args,manifest,artifact
        self.sessions={s["Date"]:s for s in manifest["Sessions"]}
        self.paths={}
        self.events={}
        for root,pattern,target,prefix in ((args.clocks,"clock-*.json",self.paths,6),(args.events,"events-*.json",self.events,7)):
            for p in Path(root).rglob(pattern):
                if p.name=="clock-lock.json":
                    continue
                date=p.stem[prefix:]
                assert date not in target
                target[date]=p

    def each(self,roles,check_native=False):
        for date,session in self.sessions.items():
            if session["Role"] not in roles:
                continue
            path=self.paths[date]
            d=hmm.read(path)
            assert d["Schema"]=="HmmYearClock/v1" and d["Date"]==date and d["Role"]==session["Role"]
            assert d["HmmHash"]==hmm.digest(self.args.model)
            assert d["TickHash"]==session["TickSha256"] and d["WarmupHash"]==session["WarmupSha256"]
            labels={w["Id"]:w for w in d["Waves"]}
            native=None
            if check_native:
                events=hmm.read(self.events[date])
                native=hmm.verify_snapshots(events,d["Rows"],self.artifact)
                assert d["AcceptedEvents"]==native["NativeEvents"]
            rows=[]
            for s in d["Rows"]:
                wave=labels[s["Wave"]]
                assert s["AtNs"] < session["CutoffNs"]
                assert s["AtNs"]>=wave["DcNs"]
                if wave["TerminalSourceId"] is not None:
                    assert s["Order"]<int(wave["TerminalSourceId"].rsplit(":",1)[1])
                if wave["TerminalNs"] is not None:
                    assert s["AtNs"]<=wave["TerminalNs"]
                assert s["EmaState"]==ema_state(s["Raw"])
                assert s["Context"]==context(s["Raw"])
                assert s["FineEmaState"]==fine_state(s), (date,s["Source"])
                hmm.close(s["Geometry"][0],s["Direction"]*(s["Price"]-s["Stop"])/s["Threshold"],1e-10)
                hmm.close(s["Geometry"][1],s["Direction"]*(s["Target"]-s["Price"])/s["Threshold"],1e-10)
                if wave["Label"] is not None:
                    row=dict(s,Label=wave["Label"],Session=date,StopDistance=s["Geometry"][0],TargetDistance=s["Geometry"][1])
                    rows.append(row)
            yield date,rows,d,native


def shape(family,model):
    t,fit=model["Transform"],model["Fit"]
    assert model["Family"]==FAMILY_IDS[family]
    assert t["Columns"]==hmm.CONTINUOUS[family]
    assert len(fit["Coefficients"])==hmm.DIMENSIONS[family]
    assert fit["Converged"] and fit["Coefficients"][0]>=0 and fit["Lambda"] in LAMBDAS
    assert all(math.isfinite(v) for v in [fit["Intercept"],*fit["Coefficients"],*t["Means"],*t["Scales"]])
    assert all(s>=1e-6 for s in t["Scales"])


def models(args):
    result={}
    manifest=hmm.read(args.manifest)
    fitting_dates=[s["Date"] for s in manifest["Sessions"] if s["Role"]=="HeadTraining"]
    tuning_dates=[s["Date"] for s in manifest["Sessions"] if s["Role"]=="Tune"]
    for f in hmm.FAMILIES:
        artifact=hmm.read(Path(args.heads)/f/"model.json")
        lock=hmm.read(Path(args.heads)/f/"head-lock.json")
        assert lock["FittingDates"]==fitting_dates and lock["TuningDates"]==tuning_dates
        assert lock["ValidationOpened"] is False and lock["HmmHash"]==hmm.digest(args.model)
        assert lock["ManifestHash"]==hmm.digest(args.manifest) and lock["Continuous"]==hmm.CONTINUOUS[f]
        assert tuple(lock["Lambdas"])==LAMBDAS
        assert artifact["Schema"]=="HmmYearHead/v1" and artifact["Family"]==FAMILY_IDS[f]
        assert artifact["ManifestHash"]==hmm.digest(args.manifest) and artifact["HmmHash"]==hmm.digest(args.model)
        assert artifact["ValidationUsed"] is False and artifact["SelectionRole"]=="Tune only; no refit"
        shape(f,artifact["Model"])
        assert artifact["SelectedLambda"]==artifact["Model"]["Fit"]["Lambda"]
        optimizer_path=Path(args.heads)/f/"optimizer-lock.json"
        if optimizer_path.exists():
            optimizer=hmm.read(optimizer_path)
            amendment_path=Path(optimizer["AmendmentPath"])
            amendment=hmm.read(amendment_path)
            assert optimizer["AmendmentSha256"]==hmm.digest(amendment_path)
            assert amendment["OriginalManifestSha256"]==hmm.digest(args.manifest)
            assert amendment["OriginalProtocolSha256"]==hmm.digest(Path(args.manifest).with_name("protocol.json"))
            assert amendment["SelectedHmmSha256"]==hmm.digest(args.model)
            assert optimizer["MaximumCombinedUpdates"]==10000 and optimizer["KktTolerance"]==1e-6
            assert optimizer["SameObjective"] and optimizer["SameDataWeightsTransformAndLambdaGrid"]
            assert optimizer["ValidationOpened"] is False
        result[f]=artifact
    return result


def fit_audit(args,clocks,artifacts):
    stats={}
    waves=set()
    sessions=set()
    native_totals=collections.Counter()
    rows_count=0
    for family,a in artifacts.items():
        d=hmm.DIMENSIONS[family]
        stats[family]={"Mass":0.,"Sum":[0.]*d,"Square":[0.]*d,"Gradient":[0.]*(d+1),"Loss":0.}
    for date,rows,day,native in clocks.each(["HeadTraining"],True):
        sessions.add(date)
        waves.update(r["Wave"] for r in rows)
        rows_count+=len(rows)
        native_totals.update(native)
        weights=phase_weights(rows,True)
        for r,w in zip(rows,weights):
            for family,a in artifacts.items():
                raw=hmm.head_features(r,family)
                x=hmm.head_transform(raw,a["Model"]["Transform"])
                fit=a["Model"]["Fit"]
                z=fit["Intercept"]+sum(b*v for b,v in zip(fit["Coefficients"],x))
                s=stats[family]
                s["Mass"]+=w
                s["Loss"]+=w*stable_loss(z,r["Label"])
                residual=w*(-sigmoid(-z) if r["Label"] else sigmoid(z))
                s["Gradient"][0]+=residual
                for j,v in enumerate(raw):
                    s["Sum"][j]+=w*v
                    s["Square"][j]+=w*v*v
                    s["Gradient"][j+1]+=residual*x[j]
        print(f"Independent head training {date}: {len(rows)} snapshots",flush=True)
    out={}
    for family,a in artifacts.items():
        s=stats[family]
        mass=s["Mass"]
        t,fit=a["Model"]["Transform"],a["Model"]["Fit"]
        hmm.close(mass,len(waves),2e-8)
        for i,c in enumerate(t["Columns"]):
            m=s["Sum"][c]/mass
            scale=max(1e-6,math.sqrt(max(0,s["Square"][c]/mass-m*m)))
            hmm.close(m,t["Means"][i],3e-8)
            hmm.close(scale,t["Scales"][i],3e-8)
        objective=s["Loss"]/mass+fit["Lambda"]*.5*sum(b*b for b in fit["Coefficients"])
        hmm.close(objective,fit["Loss"],3e-8)
        gradient=[v/mass for v in s["Gradient"]]
        for i,b in enumerate(fit["Coefficients"],1):
            gradient[i]+=fit["Lambda"]*b
        beta=fit["Coefficients"][0]
        gradient[1]=beta-max(0,beta-gradient[1])
        norm=max(abs(v) for v in gradient)
        assert norm<=1.05e-6,(family,norm)
        assert a["FittingSessions"]==len(sessions) and a["FittingWaves"]==len(waves) and a["FittingSnapshots"]==rows_count
        coalescing=hmm.read(Path(args.heads)/family/"coalescing.json")
        assert coalescing["OriginalRows"]==rows_count and coalescing["CoalescedRows"]<=rows_count
        hmm.close(coalescing["OriginalMass"],mass,2e-8)
        hmm.close(coalescing["CoalescedMass"],mass,2e-8)
        assert coalescing["Transform"]==t
        certificates=[hmm.read(p) for p in (Path(args.heads)/family).glob("optimizer-*.json") if p.name!="optimizer-lock.json"]
        if certificates:
            certificate=next(c["Certificate"] for c in certificates if c["Result"]["Fit"]["Lambda"]==fit["Lambda"])
            hmm.close(certificate["Objective"],objective,3e-8)
            hmm.close(certificate["ProjectedGradient"],norm,3e-8)
            raw_gradient=list(gradient)
            raw_gradient[1]=s["Gradient"][1]/mass+fit["Lambda"]*fit["Coefficients"][0]
            for x,y in zip(raw_gradient,certificate["Gradient"]):
                hmm.close(x,y,3e-8)
        out[family]={"UncollapsedTrainingObjective":objective,"ProjectedGradientInfinity":norm,"TrainingMass":mass}
    return {"HeadTrainingSessions":len(sessions),"HeadTrainingWaves":len(waves),"HeadTrainingSnapshots":rows_count,
            "ClockForwardAudit":dict(native_totals),"Models":out}


def tuning_audit(args,clocks,artifacts):
    selected={f:hmm.read(Path(args.heads)/f/"selection.json") for f in hmm.FAMILIES}
    sums={}
    for f,selection in selected.items():
        assert tuple(c["Lambda"] for c in selection["Candidates"])==LAMBDAS
        for c in selection["Candidates"]:
            cert_paths=[p for p in (Path(args.heads)/f).glob("optimizer-*.json") if p.name!="optimizer-lock.json"]
            if cert_paths:
                attempts=[hmm.read(p) for p in cert_paths]
                assert sorted(a["Result"]["Fit"]["Lambda"] for a in attempts)==sorted(LAMBDAS)
                attempt=next(a for a in attempts if a["Result"]["Fit"]["Lambda"]==c["Lambda"])
                assert attempt["LbfgsIterations"]+attempt["ProjectedIterations"]<=10000
                assert attempt["Result"]["Fit"]["Iterations"]==attempt["LbfgsIterations"]+attempt["ProjectedIterations"]
                assert attempt["Result"]["Fit"]==c["Model"]["Fit"]
                assert (c["Status"]=="Converged")==attempt["Result"]["Fit"]["Converged"]
                if c["Status"]=="Converged":
                    assert attempt["Certificate"]["Feasible"] and attempt["Certificate"]["ProjectedGradient"]<=1e-6
                    assert c["Model"]["Fit"]["Coefficients"][0]>=0
            if c["Status"]=="Converged":
                shape(f,c["Model"])
                assert c["Model"]["Transform"]==artifacts[f]["Model"]["Transform"]
                sums[f,c["Lambda"]]={"DC":Sums(),"LATER":Sums()}
            else:
                assert c["TuneScore"] is None
    count=0
    native_totals=collections.Counter()
    for date,rows,day,native in clocks.each(["Tune"],True):
        count+=len(rows)
        native_totals.update(native)
        dc=[r for r in rows if r["Dc"]]
        later=[r for r in rows if not r["Dc"]]
        for f,selection in selected.items():
            for c in selection["Candidates"]:
                if c["Status"]!="Converged":
                    continue
                for name,data,weights in (("DC",dc,[1.]*len(dc)),("LATER",later,phase_weights(later,False))):
                    target=sums[f,c["Lambda"]][name]
                    for r,w in zip(data,weights):
                        target.add(hmm.head_logit(r,f,c["Model"]),r["Label"],w,r["Wave"],date)
        print(f"Independent all-candidate tuning {date}: {len(rows)} snapshots",flush=True)
    out={}
    for f,selection in selected.items():
        scores=[]
        for c in selection["Candidates"]:
            if c["Status"]!="Converged":
                scores.append({"Valid":False,"Lambda":c["Lambda"]})
                continue
            panel=sums[f,c["Lambda"]]
            dc,later=panel["DC"].result(),panel["LATER"].result()
            for actual,expected in ((c["TuneScore"]["Dc"],dc),(c["TuneScore"]["Later"],later)):
                hmm.close(actual["Mass"],expected["Mass"],2e-8)
                hmm.close(actual["MeanBrier"],expected["Brier"],3e-9)
                hmm.close(actual["MeanLoss"],expected["LogLoss"],3e-9)
            b,l=(dc["Brier"]+later["Brier"])/2,(dc["LogLoss"]+later["LogLoss"])/2
            hmm.close(b,c["TuneScore"]["JointBrier"],3e-9)
            hmm.close(l,c["TuneScore"]["JointLogLoss"],3e-9)
            scores.append({"Valid":True,"Lambda":c["Lambda"],"JointBrier":b,"JointLogLoss":l})
        winner=choose(scores)
        assert winner["Lambda"]==selection["Selected"]["Lambda"]==artifacts[f]["SelectedLambda"]
        assert selection["Selected"]["Model"]==artifacts[f]["Model"],"Tune/validation refit forbidden"
        out[f]={"Winner":winner,"Candidates":scores}
    return {"TuningSnapshots":count,"ClockForwardAudit":dict(native_totals),"Selection":out}


def main():
    p=argparse.ArgumentParser()
    for name in ("manifest","events","model","clocks","output"):
        p.add_argument("--"+name,required=True)
    p.add_argument("--heads")
    p.add_argument("--phase",choices=["fit","clock"],default="fit")
    a=p.parse_args()
    manifest,meta=hmm.metadata(a.manifest)
    artifact=hmm.read(a.model)
    clocks=Clocks(a,manifest,artifact)
    if a.phase=="clock":
        totals=collections.Counter()
        dates=[]
        for date,rows,day,native in clocks.each(["HeadTraining","Tune"],True):
            totals.update(native)
            dates.append(date)
            print(f"Independent native/held clock {date}: {native}",flush=True)
        result={"Status":"Passed","Dates":dates,"ClockForwardAudit":dict(totals),"ValidationFilesOpened":False,
                "AuditScriptHash":hmm.digest(__file__),"NumericsScriptHash":hmm.digest(hmm.__file__)}
        Path(a.output).write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
        print(json.dumps(result,indent=2))
        return
    assert a.heads,"--heads required for fit phase"
    heads=models(a)
    expected_hashes=sorted(p.name+"|"+hmm.digest(p) for date,p in clocks.paths.items() if clocks.sessions[date]["Role"] in ("HeadTraining","Tune"))
    for head in heads.values():
        assert sorted(head["SourceHashes"])==expected_hashes
    result={"Status":"Passed","Metadata":meta,"Training":fit_audit(a,clocks,heads),"Tuning":tuning_audit(a,clocks,heads),
            "IndependentOptimizerFixtures":solver_fixtures(),
            "AuditScriptHash":hmm.digest(__file__),"NumericsScriptHash":hmm.digest(hmm.__file__),
            "ValidationFilesOpened":False,"Models":{f:hmm.digest(Path(a.heads)/f/"model.json") for f in hmm.FAMILIES}}
    Path(a.output).write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
    print(json.dumps(result,indent=2))


if __name__=="__main__":
    main()
