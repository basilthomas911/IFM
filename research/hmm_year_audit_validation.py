"""Independent frozen-HMM year validation sample audit (no fitting or raw tick replay).

All accepted validation events are filtered independently. Every stored union-clock
forecast is checked against that filter and the four immutable head artifacts.
Whole-session bootstrap treats a source session, rather than a tick, as a block.
"""
import argparse
import collections
import json
import math
from pathlib import Path
import random

import verify_hmm_year as hmm
import hmm_year_audit_heads as heads
from verify_indicator_year import phase_weights, Sums, paired_bootstrap, FINE_STATES
from verify_indicator_ablation import percentile, sigmoid
from indicator_year_audit_aggregate import check_sums


def json_lines(path):
    with Path(path).open(encoding="utf-8-sig") as stream:
        for line in stream:
            yield json.loads(line)


def compare_native_export(args,clocks,artifact):
    trace=iter(json_lines(Path(args.evaluation)/"native-forward-validation.jsonl"))
    count=0
    for date,session in clocks.sessions.items():
        if session["Role"]!="Validation":
            continue
        day=hmm.read(clocks.events[date])
        ev=day["Events"]
        assert len({e["Segment"] for e in ev})==1
        memory=hmm.forward(ev,artifact)
        no_memory=hmm.forward(ev,artifact,artifact["Occupancy"])
        ll=0.
        for i,(e,f,nm) in enumerate(zip(ev,memory,no_memory),1):
            reported=next(trace)
            assert reported["Id"]==e["Id"] and reported["ObservationCount"]==i
            assert reported["AtNs"]==e["AtNs"] and reported["CanonicalEvent"]==e["CanonicalEvent"]
            assert reported["Context"]==e["Context"] and reported["Mask"]==e["Mask"]
            for x,y,mask in zip(reported["Raw"],e["Raw"],e["Mask"]):
                if mask:
                    hmm.close(x,y,1e-12)
            for key in ("Prior","LogEmission","LogAlpha","Alpha"):
                for x,y in zip(reported[key],f[key]):
                    x=float(x)
                    if math.isinf(x) or math.isinf(y):
                        assert x==y
                    else:
                        hmm.close(x,y,1e-8)
            for x,y in zip(reported["NoMemoryAlpha"],nm["Alpha"]):
                hmm.close(x,y,1e-8)
            ll+=f["LogEvidence"]
            hmm.close(reported["LogEvidence"],f["LogEvidence"],1e-8)
            hmm.close(reported["SequenceLogLikelihood"],ll,1e-8)
            count+=1
    assert next(trace,None) is None
    return {"AcceptedEvents":count,"AllNativeLogAlphaEmissionPriorEvidenceAndNoMemoryVerified":True}


def aggregate_real(args,clocks,summary):
    """Verify additive identities/source counts, explicitly not a second raw-tick replay."""
    coverage={c["Date"]:c for c in summary["Coverage"]}
    dates={date for date,s in clocks.sessions.items() if s["Role"]=="Validation"}
    assert set(coverage)==dates
    ready=censored=0
    for date,c in coverage.items():
        clock=hmm.read(clocks.paths[date])
        assert clock["SourceRows"]==c["SourceRows"] and clock["ReadyTicks"]==c["ReadyTicks"]
        assert clock["AcceptedEvents"]==c["NativeEvents"] and clock["Unavailable"]==c["Unavailable"]
        assert clock["UnavailableReasons"]==c["UnavailableReasons"]
        ready+=c["ReadyTicks"]
        censored+=c["Censored"]
    models={m["Family"]:m for m in summary["Models"]}
    intervals={}
    for f,m in models.items():
        assert m["RealTick"]["Mass"]==ready-censored
        assert set(m["BySession"])==dates
        check_sums(m["RealTick"],list(m["BySession"].values()))
        for i,b in enumerate(m["RealCalibration"]):
            mass=m["RealTick"]["BinMass"][i]
            hmm.close(b["Mass"],mass,2e-8)
            assert b["Forecasts"]==int(round(mass))
            if mass:
                hmm.close(b["MeanProbability"],m["RealTick"]["BinProbability"][i]/mass)
                hmm.close(b["SuccessRate"],m["RealTick"]["BinOutcome"][i]/mass)
        for kind in ("PureEMA","FineEMA","JointContext"):
            blocks=[next(model["Metrics"] for model in g["Models"] if model["Family"]==f)
                    for g in summary["RealStateGroups"] if g["Group"].startswith(kind+":")]
            check_sums(m["RealTick"],blocks)
        for g in summary["RealStateGroups"]:
            gm=next(model for model in g["Models"] if model["Family"]==f)
            check_sums(gm["Metrics"],list(gm["BySession"].values()))
            hmm.close(gm["Metrics"]["Mass"],g["Count"],2e-8)
            hmm.close(gm["MeanProbability"],sum(gm["Metrics"]["BinProbability"])/g["Count"])
            hmm.close(gm["ObservedSuccess"],sum(gm["Metrics"]["BinOutcome"])/g["Count"])
        intervals[f]={}
        for baseline in ("GOnly","GDirect","GNoMemory"):
            rng=random.Random(20261129)
            draws=[]
            ds=sorted(dates)
            for _ in range(2000):
                selected=[ds[rng.randrange(len(ds))] for _ in ds]
                mass=sum(m["BySession"][d]["Mass"] for d in selected)
                gain=sum(models[baseline]["BySession"][d]["Brier"]-m["BySession"][d]["Brier"] for d in selected)/mass
                draws.append(gain)
            intervals[f][baseline]=[percentile(draws,.025),percentile(draws,.975)]
    return {"Status":"Passed","ReadyTicksMatchedToClockArtifacts":ready,"CensoredReadyTicks":censored,
            "ScoredRealTickMass":ready-censored,"AggregateChecks":"Session/pooled/calibration and exhaustive pure/fineEMA/jointContext partitions",
            "IndependentSessionBootstrapGainIntervals":intervals,"PRNG":"Python MT19937 seed20261129; 2000 whole-session paired draws",
            "Scope":"Independent aggregate arithmetic and source clock count matching; no second raw-tick predictor replay"}


def trajectory_checks(args,clocks,artifacts,summary):
    """Check all-wave endpoint math and sampled containment, not unseen tick extrema."""
    samples={}
    waves={}
    for date,session in clocks.sessions.items():
        if session["Role"]=="Validation":
            day=hmm.read(clocks.paths[date])
            waves.update({w["Id"]:w for w in day["Waves"]})
            for r in day["Rows"]:
                samples.setdefault(r["Wave"],[]).append(r)
    ranges={f:[] for f in hmm.FAMILIES}
    breakdown=collections.defaultdict(lambda:{f:[] for f in hmm.FAMILIES})
    seen=set()
    totals=0
    for record in json_lines(Path(args.evaluation)/"real-wave-trajectories.jsonl"):
        wave=record["Wave"]
        wid=wave["Id"]
        assert wid not in seen and wave==waves[wid]
        seen.add(wid)
        first,last=record["First"],record["Last"]
        union=sorted(samples[wid],key=lambda r:r["Order"])
        assert first==union[0] or all(first[k]==union[0][k] for k in first if k!="Reasons")
        assert last["Order"]>=union[-1]["Order"] and record["ReadyTicks"]>=len(union)
        assert last["LastEventId"]==union[-1]["LastEventId"] and last["HmmCount"]==union[-1]["HmmCount"]
        for key in ("Alpha","NoMemoryAlpha"):
            for x,y in zip(last[key],union[-1][key]):
                hmm.close(x,y,1e-12)
        hmm.close(last["EventAge"],(last["AtNs"]-last["LastEventNs"])/1e9,1e-12)
        totals+=record["ReadyTicks"]
        assert first["Wave"]==last["Wave"]==wid
        assert first["Order"]<=last["Order"]
        if wave["TerminalSourceId"] is not None:
            assert last["Order"]<int(wave["TerminalSourceId"].rsplit(":",1)[1])
        for m in record["Models"]:
            f=m["Family"]
            first_p=sigmoid(hmm.head_logit(first,f,artifacts[f]["Model"]))
            last_p=sigmoid(hmm.head_logit(last,f,artifacts[f]["Model"]))
            hmm.close(first_p,m["Start"],2e-10)
            hmm.close(last_p,m["End"],2e-10)
            assert 0<=m["Minimum"]<=m["Maximum"]<=1
            hmm.close(m["Range"],m["Maximum"]-m["Minimum"],2e-10)
            for r in union:
                p=sigmoid(hmm.head_logit(r,f,artifacts[f]["Model"]))
                assert m["Minimum"]-1e-10<=p<=m["Maximum"]+1e-10
            if record["ReadyTicks"]>=2 and wave["Label"] is not None:
                ranges[f].append(m["Range"])
                breakdown[f"Direction{wave['Direction']}/Outcome{wave['Label']}"][f].append(m["Range"])
    assert seen==set(samples)
    assert totals==sum(c["ReadyTicks"] for c in summary["Coverage"])
    for m in summary["Models"]:
        r=ranges[m["Family"]]
        for q,reported in zip((0,.25,.5,.75,1),m["WithinWaveRangeQuantiles"]):
            hmm.close(percentile(r,q),reported,2e-10)
        assert m["Variation"]==("NoDynamicUsefulness" if percentile(r,.5)<=.01 else "Nonflat")
    return {"Waves":len(seen),"RealReadyTicks":totals,"EndpointAndSampleContainmentVerified":True,
            "Scope":"Exact immutable-head endpoint calculations and union-sample containment; all-tick extrema taken from exported trajectories",
            "RangeByDirectionAndObservedOutcome":{key:{f:{"Waves":len(v),"MedianRealTickRange":percentile(v,.5) if v else None}
                for f,v in family.items()} for key,family in breakdown.items()}}


def freeze_check(args):
    frozen=hmm.read(args.freeze)
    assert frozen["ManifestSha256"]==hmm.digest(args.manifest)
    assert frozen["ProtocolSha256"]==hmm.digest(Path(args.manifest).with_name("protocol.json"))
    assert frozen["HmmSha256"]==hmm.digest(args.model)
    assert frozen["ValidationUsedForSelection"] is False
    optimizer_lock=Path(args.heads)/"GHMM"/"optimizer-lock.json"
    if optimizer_lock.exists():
        lock=hmm.read(optimizer_lock)
        assert frozen["HeadBank"]=="heads-kkt"
        assert frozen["OptimizerAmendmentSha256"]==lock["AmendmentSha256"]==hmm.digest(lock["AmendmentPath"])
    assert set(frozen["Models"])==set(hmm.FAMILIES)
    for f,record in frozen["Models"].items():
        path=Path(args.heads)/f/"model.json"
        assert hmm.digest(path)==record["Sha256"]
        assert hmm.digest(record["Path"])==record["Sha256"]
        a=hmm.read(path)
        assert record["Lambda"]==a["SelectedLambda"]
        for field in ("FittingSessions","FittingWaves","FittingSnapshots"):
            assert record[field]==a[field]
    return frozen


def group_keys(r):
    side="Up" if r["Direction"]==1 else "Down"
    state={1:"Bullish",-1:"Bearish",0:"MixedOrEqual"}[r["EmaState"]]
    s,t=r["Geometry"][:2]
    cell="BothNear" if s<=.1 and t<=.1 else "StopNear" if s<=.1 else "TargetNear" if t<=.1 else "Interior"
    age=r["EventAge"]
    agegroup="Age0" if age==0 else "Age0to1s" if age<=1 else "Age1to5s" if age<=5 else "Age5to30s" if age<=30 else "AgeAbove30s"
    return ["All",f"EMA/{side}/{state}",f"EMAOrdering/{side}/{r['FineEmaState']}",
            f"JointContext/{side}/{r['Context']}",f"Cell/{cell}",f"EventAge/{agegroup}",
            f"ObservedOutcome/{r['Label']}"]


def metric_result(s):
    result=s.result()
    result["CalibrationBins"]=[{"Index":i,"Snapshots":b[3],"Mass":b[0],
        "MeanProbability":b[1]/b[0] if b[0] else None,"ObservedExtensionRate":b[2]/b[0] if b[0] else None}
        for i,b in enumerate(s.bins)]
    return result


def run(args):
    frozen=freeze_check(args) # Before any Validation event/clock rows are opened.
    manifest,meta=hmm.metadata(args.manifest)
    artifacts=heads.models(args)
    clocks=heads.Clocks(args,manifest,hmm.read(args.model))
    panels=collections.defaultdict(lambda:{f:{"DC":Sums(),"LATER":Sums()} for f in hmm.FAMILIES})
    blocks={}
    native_totals=collections.Counter()
    ranges={f:[] for f in hmm.FAMILIES}
    by_outcome={f:collections.defaultdict(list) for f in hmm.FAMILIES}
    examples={}
    samples=0
    waves=set()
    source_hash=__import__("hashlib").sha256()
    days=0
    daily=[]
    memory={"Count":0,"AlphaL1Sum":0.,"AlphaL1Max":0.,"HeadDifferenceSum":0.,"HeadDifferenceMax":0.,"SwapSum":0.,"SwapMax":0.}
    boundary_sums={name:{f:Sums() for f in hmm.FAMILIES} for name in ("TargetGapPoints<=0.25","StopGapPoints<=0.25","TargetDistance<=0.1","StopDistance<=0.1")}
    boundary_seen=collections.defaultdict(set)
    boundary_inputs=collections.defaultdict(lambda:{"TargetGapPoints":0.,"StopGapPoints":0.,"TargetDistance":0.,"StopDistance":0.,"Adx":0.,"EventAgeSeconds":0.,"Count":0})
    predictions=iter(json_lines(Path(args.evaluation)/"validation-predictions.jsonl"))
    for date,rows,day,native in clocks.each(["Validation"],True):
        days+=1
        samples+=len(rows)
        waves.update(r["Wave"] for r in rows)
        native_totals.update(native)
        z={(r["Wave"],r["Source"]):{f:hmm.head_logit(r,f,artifacts[f]["Model"]) for f in hmm.FAMILIES} for r in rows}
        for r in rows:
            source_hash.update(f"{date}|{r['Wave']}|{r['Source']}|{r['Label']}\n".encode())
            logits=z[r["Wave"],r["Source"]]
            alpha_diff=sum(abs(x-y) for x,y in zip(r["Alpha"],r["NoMemoryAlpha"]))
            p=sigmoid(logits["GHMM"])
            head_diff=abs(p-sigmoid(logits["GNoMemory"]))
            swapped=dict(r,Alpha=r["NoMemoryAlpha"])
            swap_diff=abs(p-sigmoid(hmm.head_logit(swapped,"GHMM",artifacts["GHMM"]["Model"])))
            memory["Count"]+=1
            memory["AlphaL1Sum"]+=alpha_diff
            memory["AlphaL1Max"]=max(memory["AlphaL1Max"],alpha_diff)
            memory["HeadDifferenceSum"]+=head_diff
            memory["HeadDifferenceMax"]=max(memory["HeadDifferenceMax"],head_diff)
            memory["SwapSum"]+=swap_diff
            memory["SwapMax"]=max(memory["SwapMax"],swap_diff)
            reported=next(predictions)
            assert reported["Session"]==date and reported["Label"]==r["Label"]
            assert reported["Row"]=={k:r[k] for k in reported["Row"]}
            assert len(reported["Predictions"])==4 and {p["Family"] for p in reported["Predictions"]}==set(hmm.FAMILIES)
            for p in reported["Predictions"]:
                value=z[r["Wave"],r["Source"]][p["Family"]]
                hmm.close(value,p["Logit"],2e-10)
                hmm.close(sigmoid(value),p["Probability"],2e-10)
            target_gap=abs(r["Target"]-r["Price"])
            stop_gap=abs(r["Stop"]-r["Price"])
            conditions=(("TargetGapPoints<=0.25",target_gap<=.25,8),("StopGapPoints<=0.25",stop_gap<=.25,128),
                        ("TargetDistance<=0.1",r["Geometry"][1]<=.1,32),("StopDistance<=0.1",r["Geometry"][0]<=.1,512))
            for name,hit,flag in conditions:
                if hit and r["Wave"] not in boundary_seen[name]:
                    assert r["Reasons"] & flag,"Mandatory first-entry union flag missing"
                    boundary_seen[name].add(r["Wave"])
                    for f in hmm.FAMILIES:
                        boundary_sums[name][f].add(logits[f],r["Label"],1.,r["Wave"],date)
                    b=boundary_inputs[name]
                    b["TargetGapPoints"]+=target_gap
                    b["StopGapPoints"]+=stop_gap
                    b["TargetDistance"]+=r["Geometry"][1]
                    b["StopDistance"]+=r["Geometry"][0]
                    b["Adx"]+=r["Raw"][1]*100
                    b["EventAgeSeconds"]+=r["EventAge"]
                    b["Count"]+=1
        groups=collections.defaultdict(list)
        wave_rows=collections.defaultdict(list)
        for r in rows:
            for key in group_keys(r):
                groups[key].append(r)
            wave_rows[r["Wave"]].append(r)
        blocks[date]={f:{"DC":None,"LATER":None} for f in hmm.FAMILIES}
        for key,group in groups.items():
            dc=[r for r in group if r["Dc"]]
            later=[r for r in group if not r["Dc"]]
            for phase,data,weights in (("DC",dc,[1.]*len(dc)),("LATER",later,phase_weights(later,False))):
                for f in hmm.FAMILIES:
                    session=Sums()
                    target=panels[key][f][phase]
                    for r,w in zip(data,weights):
                        logit=z[r["Wave"],r["Source"]][f]
                        target.add(logit,r["Label"],w,r["Wave"],date)
                        if key=="All":
                            session.add(logit,r["Label"],w,r["Wave"],date)
                    if key=="All":
                        blocks[date][f][phase]=session.raw()
        for wave,data in sorted(wave_rows.items()):
            data.sort(key=lambda r:r["Order"])
            for f in hmm.FAMILIES:
                p=[sigmoid(z[r["Wave"],r["Source"]][f]) for r in data]
                span=max(p)-min(p)
                ranges[f].append(span)
                by_outcome[f][data[0]["Label"]].append(span)
            label=data[0]["Label"]
            if label not in examples:
                examples[label]={"Date":date,"Wave":wave,"Label":label,"Selection":"First sorted date/wave with observed outcome, without probability search",
                    "Forecasts":[{"Source":r["Source"],"AtNs":r["AtNs"],"Dc":r["Dc"],"Native":r["Native"],
                        "Direction":r["Direction"],"Raw":r["Raw"],"EmaState":r["EmaState"],"Context":r["Context"],
                        "Geometry":r["Geometry"],"Alpha":r["Alpha"],"NoMemoryAlpha":r["NoMemoryAlpha"],
                        "Probability":{f:sigmoid(z[r["Wave"],r["Source"]][f]) for f in hmm.FAMILIES}} for r in data]}
        daily.append({"Date":date,"SourceRows":day["SourceRows"],"ReadyTicks":day["ReadyTicks"],
                      "AcceptedEvents":day["AcceptedEvents"],"Unavailable":day["Unavailable"],
                      "UnavailableReasons":day["UnavailableReasons"],"Waves":len(day["Waves"]),
                      "CensoredWaves":sum(w["Label"] is None for w in day["Waves"]),"LabeledSnapshots":len(rows)})
        print(f"Independent Validation native clocks/4 heads {date}: {len(rows)} snapshots",flush=True)
    assert days==37 and len(waves)==1005 and samples==306643
    assert next(predictions,None) is None
    results={}
    for group,families in panels.items():
        results[group]={}
        for f,p in families.items():
            dc,later=metric_result(p["DC"]),metric_result(p["LATER"])
            results[group][f]={"DC":dc,"LATER":later,"JointBrier":None if dc["Brier"] is None or later["Brier"] is None else (dc["Brier"]+later["Brier"])/2,
                              "JointLogLoss":None if dc["LogLoss"] is None or later["LogLoss"] is None else (dc["LogLoss"]+later["LogLoss"])/2}
    dynamic={f:{"Waves":len(r),"MedianSampledProbabilityRange":percentile(r,.5),"DynamicUsefulnessFlag":percentile(r,.5)<=.01,
                 "ByObservedOutcome":{str(label):{"Waves":len(v),"MedianRange":percentile(v,.5)} for label,v in by_outcome[f].items()}} for f,r in ranges.items()}
    comparisons={}
    for baseline in ("GDirect","GNoMemory","GOnly"):
        comparisons[baseline]={"JointBrierGainOfGHMM":results["All"][baseline]["JointBrier"]-results["All"]["GHMM"]["JointBrier"],
            "Uncertainty":paired_bootstrap(blocks,"GHMM",baseline),"ResamplingUnit":"Whole validation source session; weights retained; Python MT19937 seed20261129"}
    summary=hmm.read(Path(args.evaluation)/"validation-summary.json")
    assert len(summary["Models"])==4 and {m["Family"] for m in summary["Models"]}==set(hmm.FAMILIES)
    expected_groups={(kind,str(state),direction) for kind,states in (("PureEMA",(-1,0,1)),("FineEMA",FINE_STATES),("JointContext",range(5)))
                     for state in states for direction in (-1,1)}
    assert len(summary["StateGroups"])==len(expected_groups)
    assert {(g["Type"],g["State"],g["Direction"]) for g in summary["StateGroups"]}==expected_groups
    assert len({g["Group"] for g in summary["RealStateGroups"]})==len(summary["RealStateGroups"])
    memory_report={"Count":memory["Count"],"MeanAlphaL1":memory["AlphaL1Sum"]/memory["Count"],"MaxAlphaL1":memory["AlphaL1Max"],
        "MeanAbsoluteFullVsRefittedNoMemoryProbability":memory["HeadDifferenceSum"]/memory["Count"],
        "MaxFullVsRefittedNoMemoryProbability":memory["HeadDifferenceMax"],
        "MeanAbsoluteFixedFullHeadAlphaSwap":memory["SwapSum"]/memory["Count"],"MaxFixedFullHeadAlphaSwap":memory["SwapMax"]}
    for k,v in memory_report.items():
        hmm.close(v,summary["SampledMemory"][k],3e-9)
    assert summary["ValidationSessions"]==days and summary["ValidationWaves"]==len(waves) and summary["ValidationSnapshots"]==samples
    for m in summary["Models"]:
        f=m["Family"]
        own=results["All"][f]
        for expected,actual in ((own["DC"],m["Sampled"]["Dc"]),(own["LATER"],m["Sampled"]["Later"])):
            hmm.close(expected["Mass"],actual["Mass"],2e-8)
            hmm.close(expected["Brier"],actual["MeanBrier"],2e-9)
            hmm.close(expected["LogLoss"],actual["MeanLoss"],2e-9)
            hmm.close(expected["ECE"],actual["Ece"],2e-9)
        hmm.close(own["JointBrier"],m["Sampled"]["JointBrier"],2e-9)
        hmm.close(own["JointLogLoss"],m["Sampled"]["JointLogLoss"],2e-9)
    for group in summary["StateGroups"]:
        assert len(group["Models"])==4 and {m["Family"] for m in group["Models"]}==set(hmm.FAMILIES)
        side="Up" if group["Direction"]==1 else "Down"
        if group["Type"]=="PureEMA":
            key=f"EMA/{side}/"+{"1":"Bullish","-1":"Bearish","0":"MixedOrEqual"}[group["State"]]
        elif group["Type"]=="FineEMA":
            key=f"EMAOrdering/{side}/{group['State']}"
        else:
            assert group["Type"]=="JointContext"
            key=f"JointContext/{side}/{group['State']}"
        for m in group["Models"]:
            for field,phase in (("Dc","DC"),("Later","LATER")):
                actual=m[field]
                if key not in results:
                    assert actual["Status"]=="InsufficientEvidence"
                    continue
                own=results[key][m["Family"]][phase]
                if own["Snapshots"]==0:
                    assert actual["Status"]=="InsufficientEvidence"
                else:
                    assert actual["Snapshots"]==own["Snapshots"] and actual["Waves"]==own["Waves"] and actual["Sessions"]==own["Sessions"]
                    hmm.close(actual["MeanProbability"],own["MeanProbability"],3e-9)
                    hmm.close(actual["ObservedSuccess"],own["ObservedExtensionRate"],3e-9)
                    hmm.close(actual["Metrics"]["MeanBrier"],own["Brier"],3e-9)
                    hmm.close(actual["Metrics"]["MeanLoss"],own["LogLoss"],3e-9)
    native_export=compare_native_export(args,clocks,hmm.read(args.model))
    real_aggregate=aggregate_real(args,clocks,summary)
    trajectories=trajectory_checks(args,clocks,artifacts,summary)
    return {"Status":"Passed","Metadata":meta,"FrozenModelsSha256":hmm.digest(args.freeze),"Models":{f:hmm.digest(Path(args.heads)/f/"model.json") for f in hmm.FAMILIES},
        "ValidationSessions":days,"ValidationWaves":len(waves),"ValidationSnapshots":samples,"CommonSourceLabelCohortSha256":source_hash.hexdigest(),
        "IndependentNativeClockAudit":dict(native_totals),"Metrics":results,"SampledWholeWaveDynamics":dynamic,"GHMMComparisons":comparisons,
        "IndependentSampledMemoryDiagnostics":memory_report,
        "FirstBoundaryVisits":{name:{"Rule":"One first eligible unresolved forecast per wave; panels overlap; mandatory SnapshotUnion entry flags checked",
             "Models":{f:metric_result(s) for f,s in bymodel.items()},"MeanInputs":{k:v/boundary_inputs[name]["Count"] if boundary_inputs[name]["Count"] else None
             for k,v in boundary_inputs[name].items() if k!="Count"}} for name,bymodel in boundary_sums.items()},
        "IndependentExportedPredictionChecks":samples*4,"IndependentNativeExportChecks":native_export,"RealTickAggregateAudit":real_aggregate,
        "AllRealWaveTrajectoryAudit":trajectories,
        "DeterministicWholeWaveExamples":examples,"DailyCoverage":daily,
        "ConditionalGeometryMonotonicity":{f:artifacts[f]["Model"]["Fit"]["Coefficients"][0]>=0 for f in hmm.FAMILIES},
        "Limitations":["Independent recurrence verifies all validation native events and every stored union-clock forecast; it does not rereplay all source price ticks.",
                       "Sampled within-wave probability ranges can understate real-tick ranges.","Conditional geometry monotonicity holds with other covariates/posteriors fixed; observed paths may move either way.",
                       "Archive previously explored: descriptive research replication, not untouched prospective validation."],
        "AuditScriptHash":hmm.digest(__file__),"NumericsScriptHash":hmm.digest(hmm.__file__)}


def main():
    p=argparse.ArgumentParser()
    for name in ("manifest","events","model","clocks","heads","freeze","evaluation","output"):
        p.add_argument("--"+name,required=True)
    args=p.parse_args()
    result=run(args)
    Path(args.output).write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
    print(json.dumps({k:v for k,v in result.items() if k not in ("Metrics","DeterministicWholeWaveExamples","DailyCoverage")},indent=2))


if __name__=="__main__":
    main()
