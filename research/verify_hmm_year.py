"""Independent stdlib numerical/provenance audit for the frozen HMM year research.

Does not invoke or import the .NET implementation. No raw tick rereplay required.
python research/verify_hmm_year.py --self-test
python research/verify_hmm_year.py --manifest ... --events ... --seeds ... --model ... --output ...
"""
import argparse
import bisect
import collections
import hashlib
import itertools
import json
import math
from pathlib import Path

FAMILIES = ("GOnly", "GDirect", "GHMM", "GNoMemory")
DIMENSIONS = {"GOnly":1,"GDirect":23,"GHMM":25,"GNoMemory":25}
CONTINUOUS = {f:[0] if f=="GOnly" else [0,8,9,10,11,12,13,14,19,20,21] for f in FAMILIES}


def head_features(s, family):
    """Explicit independent full-wave schema; no engine feature composer."""
    raw,g = s["Raw"],s["Geometry"]
    assert len(raw)==7 and len(g)==5 and g[0]>0 and g[1]>0
    ratio = math.log(g[0])-math.log(g[1])
    if family == "GOnly":
        return [ratio]
    side,e,c = s["Direction"],s["LastMode"],s["Context"]
    v = [int(e==i) for i in range(5)] + [side,g[2],g[3],g[4],raw[1],raw[2],side*raw[3],raw[4],raw[5]]
    v += [int(c==i) for i in (0,1,2,4)] + [raw[3],raw[6],math.log1p(s["EventAge"]),int(s["Native"])]
    result = [ratio]+v
    if family != "GDirect":
        result += s["NoMemoryAlpha" if family=="GNoMemory" else "Alpha"][:2]
    assert len(result)==DIMENSIONS[family] and all(math.isfinite(x) for x in result)
    return result


def head_transform(x, t):
    x = list(x)
    for c,m,s in zip(t["Columns"],t["Means"],t["Scales"]):
        x[c] = (x[c]-m)/s
    return x


def head_logit(s, family, model):
    x = head_transform(head_features(s,family),model["Transform"])
    fit = model["Fit"]
    return fit["Intercept"]+math.fsum(a*b for a,b in zip(x,fit["Coefficients"]))


def verify_snapshots(day, snapshots, artifact):
    """Reconstruct every native update; sampled price-only rows hold last event state."""
    results = {}
    no_memory = {}
    counts = {}
    grouped = collections.defaultdict(list)
    for e in day["Events"]:
        grouped[e["Segment"]].append(e)
    for events in grouped.values():
        for i,(e,f,nm) in enumerate(zip(events,forward(events,artifact),forward(events,artifact,artifact["Occupancy"])),1):
            assert e["Id"] not in results
            results[e["Id"]],no_memory[e["Id"]],counts[e["Id"]] = f,nm,i
    native_rows=0
    sources=set()
    events_by_id={e["Id"]:e for e in day["Events"]}
    source_orders=[int(e["Id"].rsplit(":",1)[1]) for e in day["Events"]]
    assert source_orders==sorted(set(source_orders))
    for s in snapshots:
        key=(s["Wave"],s["Source"])
        assert key not in sources
        sources.add(key)
        e=events_by_id[s["LastEventId"]]
        last=bisect.bisect_right(source_orders,s["Order"])-1
        assert last>=0 and day["Events"][last]["Id"]==e["Id"], "Skipped or future native observation"
        f,nm=results[e["Id"]],no_memory[e["Id"]]
        assert s["HmmCount"]==counts[e["Id"]] and s["LastEventNs"]==e["AtNs"]
        assert s["AtNs"]>=e["AtNs"] and s["LastMode"]==e["CanonicalEvent"]
        close(s["EventAge"],(s["AtNs"]-e["AtNs"])/1e9,1e-12)
        assert s["Native"]==(s["Source"]==e["Id"])
        native_rows+=int(s["Native"])
        for key,expect in (("Alpha",f["Alpha"]),("NoMemoryAlpha",nm["Alpha"]),("Prior",f["Prior"]),("LogEmission",f["LogEmission"])):
            if key not in s: # compact clocks retain posteriors, not duplicated emission diagnostics
                continue
            for x,y in zip(s[key],expect):
                close(x,y,5e-9)
        if "LogEvidence" in s:
            close(s["LogEvidence"],f["LogEvidence"],5e-9)
        for x,y,observed in zip(s["LastEmission"],e["Raw"],e["Mask"]):
            if observed:
                close(x,y,1e-12)
        close(s["Raw"][6],e["Raw"][6],1e-12)
        for family in FAMILIES:
            head_features(s,family)
    return {"NativeEvents":len(results),"Snapshots":len(snapshots),"NativeSnapshots":native_rows,
            "PriceOnlySnapshots":len(snapshots)-native_rows}


def read(p):
    return json.loads(Path(p).read_text(encoding="utf-8-sig"))


def digest(p):
    h = hashlib.sha256()
    with Path(p).open("rb") as f:
        for block in iter(lambda: f.read(1024 * 1024), b""):
            h.update(block)
    return h.hexdigest()


def close(a, b, tol=2e-9):
    assert math.isfinite(a) and math.isfinite(b) and abs(a-b) <= tol * max(1, abs(a), abs(b)), (a, b, tol)


def lse(xs):
    m = max(xs)
    if m == -math.inf:
        return m
    return m + math.log(math.fsum(math.exp(x-m) for x in xs))


def normalize(logs):
    # Center first to avoid losing small log posterior differences at large magnitudes.
    m = max(logs)
    centered = [x-m for x in logs]
    z = math.log(math.fsum(math.exp(x) for x in centered))
    result = [x-z for x in centered]
    return result, m+z


def emissions(event, artifact):
    p = artifact["Parameters"]
    result = []
    for j in range(len(p["Initial"])):
        value = math.log(p["Events"][j][event["CanonicalEvent"]]) + math.log(p["Contexts"][j][event["Context"]])
        for d, observed in enumerate(event["Mask"]):
            if observed:
                x = (float(event["Raw"][d])-artifact["Means"][d])/artifact["Scales"][d]
                variance = p["Variances"][j][d]
                residual = (x-p["Means"][j][d])/math.sqrt(variance)
                value -= .5*(math.log(2*math.pi)+math.log(variance)+residual*residual)
        result.append(value)
    return result


def forward(events, artifact, omega=None):
    p = artifact["Parameters"]
    k = len(p["Initial"])
    log_a = [[math.log(x) if x else -math.inf for x in row] for row in p["Transitions"]]
    previous = None
    result = []
    for event in events:
        if omega is not None:
            prior = [math.log(x) for x in omega]
        elif previous is None:
            prior = [math.log(x) if x else -math.inf for x in p["Initial"]]
        else:
            prior = [lse([previous[i]+log_a[i][j] for i in range(k)]) for j in range(k)]
        b = emissions(event, artifact)
        alpha, evidence = normalize([prior[j]+b[j] for j in range(k)])
        result.append({"Alpha":[math.exp(x) for x in alpha], "LogAlpha":alpha,
                       "Prior":[math.exp(x) for x in prior], "LogEmission":b,"LogEvidence":evidence})
        previous = alpha
    return result


def expectation(events, artifact):
    """Independent scaled backward recursion; return gamma occupancy and likelihood."""
    f = forward(events, artifact)
    k = len(artifact["Parameters"]["Initial"])
    log_a = [[math.log(x) if x else -math.inf for x in row] for row in artifact["Parameters"]["Transitions"]]
    beta = [0.] * k
    occupancy = [0.] * k
    gammas = [None] * len(events)
    for t in range(len(events)-1, -1, -1):
        gamma, _ = normalize([f[t]["LogAlpha"][j]+beta[j] for j in range(k)])
        gammas[t] = [math.exp(x) for x in gamma]
        for j in range(k):
            occupancy[j] += gammas[t][j]
        if t:
            beta = [lse([log_a[i][j]+f[t]["LogEmission"][j]+beta[j] for j in range(k)])-f[t]["LogEvidence"] for i in range(k)]
    return occupancy, math.fsum(r["LogEvidence"] for r in f), gammas


def self_test():
    # Independent path enumeration: mixed categorical/Gaussian masked likelihood and smoothing.
    a = {"Parameters":{"Initial":[.6,.4],"Transitions":[[.8,.2],[.3,.7]],
        "Events":[[.7,.3],[.2,.8]],"Contexts":[[.65,.35],[.25,.75]],
        "Means":[[.2],[-.4]],"Variances":[[.7],[1.2]]},"Means":[.1],"Scales":[2.]}
    ev = [{"CanonicalEvent":0,"Context":1,"Raw":[.8],"Mask":[True]},
          {"CanonicalEvent":1,"Context":0,"Raw":["NaN"],"Mask":[False]},
          {"CanonicalEvent":0,"Context":0,"Raw":[-.2],"Mask":[True]}]
    emissions_all = [emissions(e,a) for e in ev]
    paths = []
    for states in itertools.product(range(2),repeat=3):
        q = a["Parameters"]["Initial"][states[0]]
        for t,j in enumerate(states):
            q *= math.exp(emissions_all[t][j])
            if t:
                q *= a["Parameters"]["Transitions"][states[t-1]][j]
        paths.append((states,q))
    total = math.fsum(q for _,q in paths)
    occ,ll,gamma = expectation(ev,a)
    close(ll,math.log(total),1e-13)
    for t in range(3):
        for j in range(2):
            close(gamma[t][j],math.fsum(q for states,q in paths if states[t]==j)/total,1e-13)
    f = forward(ev,a)
    for j in range(2):
        close(f[-1]["Alpha"][j],gamma[-1][j],1e-13)
    omega = [.3,.7]
    nm = forward(ev,a,omega)
    for t,e in enumerate(ev):
        single = forward([e],a,omega)[0]
        for j in range(2):
            close(nm[t]["Alpha"][j],single["Alpha"][j],1e-13)
    assert abs(gamma[0][0]-f[0]["Alpha"][0]) > 1e-4, "Fixture must distinguish smoothing from causal forecasts"
    # Missing dimensions must be fully absent, rather than zero imputed.
    ev[1]["Raw"] = [1e300]
    close(emissions(ev[1],a)[0],emissions_all[1][0],1e-13)
    snapshot={"Raw":[-1,.3,-.02,.4,.5,-.7,math.log1p(3)],"Geometry":[.5,.25,1,1.2,.4],
              "Direction":-1,"LastMode":3,"Context":0,"EventAge":7.,"Native":False,
              "Alpha":[.2,.3,.5],"NoMemoryAlpha":[.6,.1,.3]}
    direct=head_features(snapshot,"GDirect")
    close(direct[0],math.log(2),1e-13)
    assert direct[1:6]==[0,0,0,1,0] and direct[6]==-1
    assert direct[12]==-.4 and direct[19]==.4 and direct[22]==0
    close(direct[21],math.log1p(7),1e-13)
    assert head_features(snapshot,"GHMM")==direct+[.2,.3]
    assert head_features(snapshot,"GNoMemory")==direct+[.6,.1]
    # Exact schemas share all direct covariates; only posterior columns differ.
    altered=dict(snapshot,Alpha=[.9,.05,.05],NoMemoryAlpha=[.1,.7,.2])
    assert head_features(altered,"GDirect")==direct
    return {"Status":"Passed","Fixtures":["enumerated mixed emission likelihood","enumerated smoothed gamma",
            "forward terminal parity","iid no-memory independent events","masked dimension invariance","causal versus smoothed distinction",
            "independent complete 1/23/25-column schemas and posterior-only contrast"]}


def metadata(manifest_path):
    m = read(manifest_path)
    assert m["Schema"] == "HmmYear/v1"
    parent = read(".test-results/hmm-indicator-year-v1/qualified-manifest.json")
    original = {s["Date"]:s for s in parent["Sessions"]}
    assert len(m["Sessions"]) == len(original) == 239
    counts = collections.Counter()
    dates = []
    for s in m["Sessions"]:
        date = s["Date"]
        role = "HmmTraining" if date <= "2026-04-30" else "HeadTraining" if date <= "2026-06-30" else "Tune" if date <= "2026-08-31" else "Validation"
        assert s["Role"] == role
        copy = dict(s)
        copy["Role"] = original[date]["Role"]
        assert copy == original[date], date
        counts[role] += 1
        dates.append(date)
    assert dates == sorted(set(dates))
    assert dict(counts) == {"HmmTraining":119,"HeadTraining":41,"Tune":42,"Validation":37}
    protocol = read(Path(manifest_path).with_name("protocol.json"))
    assert protocol["ManifestSha256"] == digest(manifest_path)
    for path,h in protocol["EvidenceSha256"].items():
        assert digest(path) == h, path
    return m, {"Counts":dict(counts),"ManifestHash":digest(manifest_path),"SourceRecordsExactParentSubset":True}


def native_days(manifest, event_root, roles):
    sessions = {s["Date"]:s for s in manifest["Sessions"] if s["Role"] in roles}
    paths = {}
    for p in Path(event_root).rglob("events-*.json"):
        date = p.stem[7:]
        if date in sessions:
            assert date not in paths
            paths[date] = p
    assert set(paths) == set(sessions)
    for date in sorted(paths):
        p,s = paths[date],sessions[date]
        day = read(p)
        assert day["Date"] == date and day["Role"] == s["Role"]
        assert day["TickHash"] == s["TickSha256"] and day["WarmupHash"] == s["WarmupSha256"]
        assert day["Events"] and day["Schema"] == "HmmYearEvents/v1"
        previous = -1
        ids = set()
        for e in day["Events"]:
            assert e["AtNs"] >= previous and e["Id"] not in ids
            assert len(e["Raw"]) == len(e["Mask"]) == 7
            assert 0 <= e["CanonicalEvent"] < 6 and 0 <= e["Context"] < 5
            previous = e["AtNs"]
            ids.add(e["Id"])
        yield p,day


def audit_hmm(args):
    manifest,meta = metadata(args.manifest)
    a = read(args.model)
    assert a["ManifestHash"] == digest(args.manifest)
    dates = [s["Date"] for s in manifest["Sessions"] if s["Role"] == "HmmTraining"]
    assert a["TrainingDates"] == dates
    seeds = sorted([read(p) for p in Path(args.seeds).rglob("seed.json")],key=lambda x:x["Seed"])
    assert [s["Seed"] for s in seeds] == [11,29,47]
    valid = []
    for seed in seeds:
        assert seed["TrainingDates"] == dates and seed["ManifestHash"] == a["ManifestHash"]
        assert seed["Means"] == a["Means"] and seed["Scales"] == a["Scales"]
        assert seed["Options"] == {"MaximumIterations":200,"StableIterations":5,"RelativeTolerance":1e-6,"MaximumObjectiveDecrease":1e-8}
        trace = seed["Attempt"]["Trace"]
        assert len(trace) <= 201
        for last,now in zip(trace,trace[1:]):
            assert (now["Objective"]-last["Objective"])/max(1,abs(last["Objective"])) >= -1.0001e-8
        if seed["Attempt"]["Status"] in (0,"Converged"):
            assert seed["Parameters"] is not None
            assert len(trace) >= 6 and all(abs(t["RelativeChange"]) <= 1e-6 for t in trace[-5:])
            valid.append(seed)
    assert valid, "Concrete blocker: no converged frozen-default HMM attempt"
    best = valid[0]
    for seed in valid[1:]:
        diff = seed["Attempt"]["Trace"][-1]["Objective"]/seed["ObservationCount"]-best["Attempt"]["Trace"][-1]["Objective"]/best["ObservationCount"]
        if diff > 1e-10 or abs(diff) <= 1e-10 and seed["Seed"] < best["Seed"]:
            best = seed
    assert a["SelectedSeed"] == best["Seed"] and a["Parameters"] == best["Parameters"]
    k = len(a["Parameters"]["Initial"])
    assert k == 3 and all(len(row)==7 for row in a["Parameters"]["Means"])
    for key in ("Initial","Transitions","Events","Contexts"):
        rows = [a["Parameters"][key]] if key == "Initial" else a["Parameters"][key]
        for row in rows:
            close(math.fsum(row),1.,1e-12)
            assert all(x >= 0 and math.isfinite(x) for x in row)
    assert all(v >= 1e-4 for row in a["Parameters"]["Variances"] for v in row)
    n = [0]*7
    mean = [0.]*7
    m2 = [0.]*7
    occ = [0.]*3
    likelihoods = []
    hashes = []
    count = 0
    segments = 0
    for path,day in native_days(manifest,args.events,["HmmTraining"]):
        hashes.append(path.name+"|"+digest(path))
        bysegment = collections.defaultdict(list)
        for e in day["Events"]:
            bysegment[e["Segment"]].append(e)
            for d,mask in enumerate(e["Mask"]):
                if mask:
                    v = float(e["Raw"][d])
                    n[d] += 1
                    delta = v-mean[d]
                    mean[d] += delta/n[d]
                    m2[d] += delta*(v-mean[d])
        for ev in bysegment.values():
            occupancy,ll,_ = expectation(ev,a)
            for j in range(3):
                occ[j] += occupancy[j]
            count += len(ev)
            segments += 1
            likelihoods.append(ll)
    # Export proof order is shard-path order, while fitting order is manifest date order.
    assert sorted(hashes) == sorted(a["EventHashes"]) == sorted(best["EventHashes"])
    assert count == a["ObservationCount"] == best["ObservationCount"]
    for d in range(7):
        close(mean[d],a["Means"][d],2e-10)
        close(max(1e-6,math.sqrt(m2[d]/n[d])),a["Scales"][d],2e-10)
    for j in range(3):
        close((occ[j]+1)/(count+3),a["Occupancy"][j],2e-9)
    ll = math.fsum(likelihoods)
    penalty = math.fsum(math.log(v) for key in ("Transitions","Events","Contexts") for row in a["Parameters"][key] for v in row)
    trace = best["Attempt"]["Trace"][-1]
    close(ll,trace["LogLikelihood"],2e-9)
    close(ll+penalty,trace["Objective"],2e-9)
    return {"Status":"Passed","SelfTest":self_test(),"Metadata":meta,"SelectedSeed":best["Seed"],
            "TrainingEvents":count,"TrainingSegments":segments,"ObservedDimensionCounts":n,
            "IndependentTrainingLogLikelihood":ll,"IndependentTrainingObjective":ll+penalty,
            "IndependentSmoothedOccupancy":[(v+1)/(count+3) for v in occ],
            "ModelHash":digest(args.model),"AuditScriptHash":digest(__file__),
            "Scope":"Chronology, source native-event hashes, training-only standardizer, frozen MAP selection, independent log forward/backward, omega; head/validation audit separate"}


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--self-test",action="store_true")
    for name in ("manifest","events","seeds","model","output"):
        p.add_argument("--"+name)
    a = p.parse_args()
    result = self_test() if a.self_test else audit_hmm(a)
    if a.output:
        Path(a.output).write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
    print(json.dumps(result,indent=2))


if __name__ == "__main__":
    main()
