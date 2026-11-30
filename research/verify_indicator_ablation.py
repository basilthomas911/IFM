"""Independent audit of the four geometry/indicator research arms.

Usage: python research/verify_indicator_ablation.py snapshots-dir experiment.json results-root
Results root contains G/, GEMA/, GADX/, GBoth/. No fitting or C# calls.
"""
import collections
import copy
import hashlib
import json
import math
from pathlib import Path
import random
import sys

VARIANTS = ("G", "GEMA", "GADX", "GBoth")
CONTINUOUS = {"G": [0], "GEMA": [0, 1, 2], "GADX": [0, 1, 2, 3], "GBoth": [0, 1, 2, 5, 6, 7]}
LAMBDAS = (1e-6, 1e-5, 1e-4, .001, .01, .1, 1, 10)


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def close(a, b, tol=1e-9):
    assert a is not None and b is not None and math.isfinite(a) and math.isfinite(b) and abs(a-b) <= tol, (a, b, tol)


def feature(snapshot, variant):
    side = snapshot["Direction"]
    raw = snapshot["Raw"]
    ds, dt = snapshot["Geometry"][:2]
    assert ds > 0 and dt > 0
    g = [math.log(ds)-math.log(dt)]
    x, y = side*raw[4], side*raw[5]
    ema = [x, y, int(x > 0 and y > 0), int(x < 0 and y < 0)]
    adx = [raw[1], raw[2], side*raw[3]]
    return g + (ema if variant in ("GEMA", "GBoth") else []) + (adx if variant in ("GADX", "GBoth") else [])


def fixtures():
    s = {"Direction": 1, "Raw": [1, .3, -.01, .4, .2, .1, 8], "Geometry": [.5, .25], "Context": 0}
    assert feature(s, "G") == [math.log(2)]
    assert feature(s, "GEMA")[1:] == [.2, .1, 1, 0]
    assert feature(s, "GADX")[1:] == [.3, -.01, .4]
    changed = copy.deepcopy(s)
    changed["Raw"][1:4] = [.9, .4, -.8]
    changed["Context"] = 4
    assert feature(s, "GEMA") == feature(changed, "GEMA")  # No ADX in the EMA arm.
    changed = copy.deepcopy(s)
    changed["Raw"][4:6] = [-.9, .8]
    assert feature(s, "GADX") == feature(changed, "GADX")  # No EMA in the ADX arm.
    changed["Direction"] = -1
    assert feature(changed, "GEMA")[1:] == [.9, -.8, 0, 0]
    changed["Raw"][4:6] = [0, -.8]
    assert feature(changed, "GEMA")[-2:] == [0, 0]  # Equality is mixed, never a strict stack.
    for v, n in (("G", 1), ("GEMA", 5), ("GADX", 4), ("GBoth", 8)):
        assert len(feature(s, v)) == n
    close(stable_loss(1000, 0), 1000)
    close(stable_loss(-1000, 1), 1000)


def sigmoid(z):
    return 1/(1+math.exp(-z)) if z >= 0 else math.exp(z)/(1+math.exp(z))


def stable_loss(z, y):
    a = -z if y else z
    return max(a, 0)+math.log1p(math.exp(-abs(a)))


def convert(x, transform):
    out = list(x)
    for i, column in enumerate(transform["Columns"]):
        out[column] = (out[column]-transform["Means"][i])/transform["Scales"][i]
    return out


def predict(x, model):
    fit = model["Fit"]
    return fit["Intercept"]+sum(a*b for a, b in zip(convert(x, model["Transform"]), fit["Coefficients"]))


def load_snapshots(directory):
    sessions = collections.defaultdict(list)
    by_key = {}
    source_hashes = {}
    for path in sorted(Path(directory).glob("snapshots-*.json")):
        data = read(path)
        labels = {w["Id"]: w["Label"] for w in data["Waves"]}
        source_hashes[path.name] = digest(path)
        for sample in data["Samples"]:
            s = sample["Snapshot"]
            label = labels[s["Wave"]]
            if label is None:
                continue
            key = (s["Source"], s["Wave"])
            assert key not in by_key
            row = {"Key": key, "Source": s["Source"], "Wave": s["Wave"], "Session": s["Session"], "Order": s["Order"],
                   "Dc": s["Dc"], "Label": label, "Stop": s["Geometry"][0], "Target": s["Geometry"][1],
                   "Features": {v: feature(s, v) for v in VARIANTS}}
            sessions[s["Session"]].append(row)
            by_key[key] = row
    assert by_key
    return sessions, by_key, source_hashes


def phase_weights(rows, training):
    by_wave = collections.defaultdict(list)
    for i, r in enumerate(rows):
        by_wave[r["Wave"]].append(i)
    result = [0.0]*len(rows)
    for indices in by_wave.values():
        dc = [i for i in indices if rows[i]["Dc"]]
        assert len(dc) <= 1
        cells = collections.defaultdict(list)
        for i in indices:
            r = rows[i]
            if not r["Dc"]:
                cells[(r["Stop"] <= .1, r["Target"] <= .1)].append(i)
        later_mass = .5 if training and dc and cells else 1
        for cell in cells.values():
            for i in cell:
                result[i] = later_mass/(len(cells)*len(cell))
        if dc:
            result[dc[0]] = .5 if training and cells else 1
        close(sum(result[i] for i in indices), 1 if training else 1+int(bool(dc) and bool(cells)), 1e-8)
    return result


def measured(rows, model, variant, dc):
    selected = [r for r in rows if r["Dc"] == dc]
    assert selected
    weights = [1]*len(selected) if dc else phase_weights(selected, False)
    mass = sum(weights)
    brier = loss = 0.0
    for r, w in zip(selected, weights):
        z = predict(r["Features"][variant], model)
        brier += w*(sigmoid(z)-r["Label"])**2
        loss += w*stable_loss(z, r["Label"])
    return brier/mass, loss/mass


def metric_value(panel, kind):
    names = ("Brier", "MeanBrier") if kind == "Brier" else ("LogLoss", "MeanLoss", "Loss")
    # Panels may use MetricPanel or MetricSums. Prefer normalized values.
    if "MeanBrier" in panel:
        return panel["MeanBrier"] if kind == "Brier" else panel["MeanLoss"]
    return next(panel[name] for name in names if name in panel)


def audit_model(model, rows, variant):
    t, fit = model["Transform"], model["Fit"]
    assert t["Columns"] == CONTINUOUS[variant]
    assert len(fit["Coefficients"]) == {"G": 1, "GEMA": 5, "GADX": 4, "GBoth": 8}[variant]
    assert fit["Converged"] and fit["Coefficients"][0] >= 0
    weights = phase_weights(rows, True)
    mass = sum(weights)
    for i, col in enumerate(t["Columns"]):
        mean = sum(w*r["Features"][variant][col] for r, w in zip(rows, weights))/mass
        sd = max(1e-6, math.sqrt(sum(w*(r["Features"][variant][col]-mean)**2 for r, w in zip(rows, weights))/mass))
        close(t["Means"][i], mean)
        close(t["Scales"][i], sd)
    objective = 0.0
    gradient = [0.0]*(len(fit["Coefficients"])+1)
    for row, weight in zip(rows, weights):
        x = convert(row["Features"][variant], t)
        z = fit["Intercept"]+sum(b*v for b, v in zip(fit["Coefficients"], x))
        objective += weight/mass*stable_loss(z, row["Label"])
        residual = -sigmoid(-z) if row["Label"] else sigmoid(z)
        gradient[0] += weight/mass*residual
        for j, value in enumerate(x, 1):
            gradient[j] += weight/mass*residual*value
    for j, beta in enumerate(fit["Coefficients"], 1):
        objective += fit["Lambda"]*.5*beta*beta
        gradient[j] += fit["Lambda"]*beta
    close(objective, fit["Loss"])
    projected = list(gradient)
    a = fit["Coefficients"][0]
    projected[1] = a-max(0, a-gradient[1])
    assert max(abs(g) for g in projected) <= 1.01e-6, (variant, projected)


def choose(candidates):
    eligible = [c for c in candidates if all(f.get("Valid", True) for f in c["Folds"])
                and all(math.isfinite(f["JointBrier"]) and math.isfinite(f["JointLogLoss"]) for f in c["Folds"])]
    assert eligible
    selected = eligible[0]
    for candidate in eligible[1:]:
        b = sum(f["JointBrier"] for f in candidate["Folds"])/len(candidate["Folds"])-sum(f["JointBrier"] for f in selected["Folds"])/len(selected["Folds"])
        l = sum(f["JointLogLoss"] for f in candidate["Folds"])/len(candidate["Folds"])-sum(f["JointLogLoss"] for f in selected["Folds"])/len(selected["Folds"])
        if b < -1e-10 or abs(b) <= 1e-10 and (l < -1e-10 or abs(l) <= 1e-10 and candidate["Lambda"] > selected["Lambda"]):
            selected = candidate
    return selected


def percentile(values, q):
    values = sorted(values)
    x = q*(len(values)-1)
    i = int(x)
    return values[i]+(x-i)*(values[min(i+1, len(values)-1)]-values[i])


def paired_statistics(predictions, folds):
    # Predictions map variant -> {key: row with fold/session/label/dc/p}.
    baseline = predictions["G"]
    assert all(set(data) == set(baseline) for data in predictions.values())
    fold_ids = [f["Id"] for f in folds]
    out = {}
    for variant in VARIANTS:
        data = predictions[variant]
        blocks = {}
        shifts = []
        for fold in folds:
            rows = [r for r in baseline.values() if r["Fold"] == fold["Id"]]
            later = [r for r in rows if not r["Dc"]]
            later_weights = phase_weights(later, False)
            later_by_key = {r["Key"]: w for r, w in zip(later, later_weights)}
            dc_mass = sum(r["Dc"] for r in rows)
            later_mass = sum(later_weights)
            for row in rows:
                key = row["Key"]
                p, q = row["Probability"], data[key]["Probability"]
                y = row["Label"]
                panel = 0 if row["Dc"] else 1
                w = 1 if panel == 0 else later_by_key[key]
                block = blocks.setdefault((fold["Id"], row["Session"]), [[0.0]*3, [0.0]*3])
                block[panel][0] += w
                block[panel][1] += w*((p-y)**2-(q-y)**2)
                block[panel][2] += w*(stable_loss(row["Logit"], y)-stable_loss(data[key]["Logit"], y))
                normalized = .5*w/(dc_mass if panel == 0 else later_mass)/len(folds)
                shifts.append((q-p, normalized))
        rng = random.Random(20261129)
        gains = []
        for _ in range(2000):
            fold_gains = []
            for fold in folds:
                sessions = fold["Validation"]
                selected = [sessions[rng.randrange(len(sessions))] for _ in sessions]
                dc = [0.0]*3
                later = [0.0]*3
                for session in selected:
                    block = blocks[(fold["Id"], session)]
                    for j in range(3):
                        dc[j] += block[0][j]
                        later[j] += block[1][j]
                assert dc[0] > 0 and later[0] > 0
                fold_gains.append(.5*(dc[1]/dc[0]+later[1]/later[0]))
            gains.append(sum(fold_gains)/len(fold_gains))
        def observed(panel_index):
            return sum(.5*sum(block[panel_index][1] for key, block in blocks.items() if key[0] == fold_id)/sum(block[panel_index][0] for key, block in blocks.items() if key[0] == fold_id) for fold_id in fold_ids)/len(folds)
        gain = observed(0)+observed(1)
        out[variant] = {"JointBrierGainVersusGeometry": gain, "Descriptive95PercentInterval": [percentile(gains, .025), percentile(gains, .975)],
                        "MeanSignedProbabilityShiftPercentagePoints": 100*sum(delta*w for delta, w in shifts),
                        "MeanAbsoluteProbabilityShiftPercentagePoints": 100*sum(abs(delta)*w for delta, w in shifts),
                        "RawMedianAbsoluteShiftPercentagePoints": 100*percentile([abs(delta) for delta, w in shifts], .5),
                        "Raw90thAbsoluteShiftPercentagePoints": 100*percentile([abs(delta) for delta, w in shifts], .9)}
    return out


def main():
    snapshot_dir, experiment_path, result_root = map(Path, sys.argv[1:])
    experiment = read(experiment_path)
    sessions, by_key, source_hashes = load_snapshots(snapshot_dir)
    predictions = {}
    verified_scores = verified_models = 0
    summaries = {}
    for variant in VARIANTS:
        folder = result_root/variant
        selection, artifact = read(folder/"selection.json"), read(folder/"model.json")
        assert artifact["Schema"] == "WaveIndicatorAblation/v1"
        assert artifact["Variant"] == selection["Variant"] == VARIANTS.index(variant)
        assert artifact["ExperimentHash"] == digest(experiment_path)
        assert artifact["ProtocolHash"] == digest("research/pilots/indicator-ablation-v1/protocol.json")
        assert {name: value for name, value in (entry.rsplit("|", 1) for entry in artifact["InputHashes"])} == source_hashes
        for entry in artifact["CodeHashes"]:
            name, expected = entry.rsplit("|", 1)
            assert digest(name) == expected
        normalized = []
        for candidate in selection["Candidates"]:
            assert candidate["Lambda"] in LAMBDAS
            records = candidate["Folds"]
            assert {r["Fold"] for r in records} == {f["Id"] for f in experiment["Folds"]} and len(records) == len(experiment["Folds"])
            eligible = all(r["Status"] == "Converged" and r["Model"]["Fit"]["Converged"] and r["Score"] is not None for r in records)
            assert candidate["Eligible"] == eligible
            normalized_folds = []
            if eligible:
                for record in records:
                    fold = next(f for f in experiment["Folds"] if f["Id"] == record["Fold"])
                    rows = [r for date in fold["Validation"] for r in sessions[date]]
                    dc = measured(rows, record["Model"], variant, True)
                    later = measured(rows, record["Model"], variant, False)
                    score = record["Score"]
                    for kind, index in (("Brier", 0), ("LogLoss", 1)):
                        close(dc[index], metric_value(score["Dc"], kind))
                        close(later[index], metric_value(score["PhaseLater"], kind))
                    brier, ll = (dc[0]+later[0])/2, (dc[1]+later[1])/2
                    close(brier, score["JointBrier"])
                    close(ll, score["JointLogLoss"])
                    normalized_folds.append({"Valid": True, "JointBrier": brier, "JointLogLoss": ll})
                    verified_scores += 1
                close(candidate["MeanJointBrier"], sum(f["JointBrier"] for f in normalized_folds)/len(normalized_folds))
                close(candidate["MeanJointLogLoss"], sum(f["JointLogLoss"] for f in normalized_folds)/len(normalized_folds))
                normalized.append({"Lambda": candidate["Lambda"], "Folds": normalized_folds})
        chosen = choose(normalized)
        close(chosen["Lambda"], selection["Selected"]["Lambda"], 0)
        close(chosen["Lambda"], artifact["SelectedLambda"], 0)
        fold_models = {r["Fold"]: r["Model"] for r in selection["Selected"]["Folds"]}
        for fold in experiment["Folds"]:
            train = [r for date in fold["Head"] for r in sessions[date]]
            audit_model(fold_models[fold["Id"]], train, variant)
            verified_models += 1
        final_rows = [r for date in experiment["FinalHead"] for r in sessions[date]]
        audit_model(artifact["Model"], final_rows, variant)
        verified_models += 1
        expected_keys = {r["Key"] for fold in experiment["Folds"] for date in fold["Validation"] for r in sessions[date]}
        predicted = {}
        with (folder/"validation-predictions.jsonl").open(encoding="utf-8-sig") as f:
            for line in f:
                row = json.loads(line)
                key = (row["Source"], row["Wave"])
                assert key in expected_keys and key not in predicted
                source = by_key[key]
                assert row["Session"] == source["Session"] and row["Dc"] == source["Dc"] and row["Order"] == source["Order"] and row["Label"] == source["Label"]
                assert row["Session"] in next(f for f in experiment["Folds"] if f["Id"] == row["Fold"])["Validation"]
                for a, b in zip(row["Features"], source["Features"][variant]):
                    close(a, b)
                z = predict(source["Features"][variant], fold_models[row["Fold"]])
                close(z, row["Logit"])
                close(sigmoid(z), row["Probability"])
                predicted[key] = dict(source, Fold=row["Fold"], Logit=z, Probability=sigmoid(z))
        assert set(predicted) == expected_keys
        predictions[variant] = predicted
        selected = selection["Selected"]
        summaries[variant] = {"SelectedLambda": selected["Lambda"], "MeanJointBrier": selected["MeanJointBrier"],
                              "MeanJointLogLoss": selected["MeanJointLogLoss"], "EligibleCandidates": len(normalized),
                              "FoldScores": [{"Fold": r["Fold"], "JointBrier": r["Score"]["JointBrier"], "JointLogLoss": r["Score"]["JointLogLoss"],
                                              "DcBrier": metric_value(r["Score"]["Dc"], "Brier"), "LaterBrier": metric_value(r["Score"]["PhaseLater"], "Brier")}
                                             for r in selected["Folds"]]}
        print(f"Independent audit {variant}: {len(predicted)} matched validation snapshots; lambda {selected['Lambda']}; passed", flush=True)
    close(summaries["G"]["MeanJointBrier"], .1634990502665109, 1e-10)
    shifts = paired_statistics(predictions, experiment["Folds"])
    baseline = summaries["G"]["MeanJointBrier"]
    for variant in VARIANTS:
        summaries[variant].update(shifts[variant])
        summaries[variant]["RelativeBrierReductionPercent"] = 100*(baseline-summaries[variant]["MeanJointBrier"])/baseline
        close(shifts[variant]["JointBrierGainVersusGeometry"], baseline-summaries[variant]["MeanJointBrier"])
    result = {"Status": "Passed", "ResearchOnly": True, "FreshEvaluation": False,
              "Fixtures": "Feature isolation, strict EMA-stack equality/direction and stable loss passed",
              "VerifiedEligibleCandidateFoldScores": verified_scores, "VerifiedSelectedAndFinalModels": verified_models,
              "CommonValidationSnapshots": len(predictions["G"]), "CommonValidationWaves": len({r["Wave"] for r in predictions["G"].values()}),
              "CommonValidationSessions": len({r["Session"] for r in predictions["G"].values()}),
              "BaselineReproduction": "Geometry-only mean joint Brier matches prior GOnly to 1e-10",
              "Comparisons": summaries, "Bootstrap": {"Replicates": 2000, "Seed": 20261129,
              "Method": "Paired whole-session resampling stratified within forward folds; original within-wave/cell weights retained; equal-fold joint objective preserved",
              "Interpretation": "Descriptive development uncertainty; tuning and validation reuse can make estimates optimistic. Not fresh-test intervals."},
              "VerifierSha256": digest(__file__)}
    out = result_root/"independent-ablation-verification.json"
    out.write_text(json.dumps(result, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    fixtures()
    if len(sys.argv) == 2 and sys.argv[1] == "--self-test":
        print("Independent feature isolation and numerical fixtures: passed")
    else:
        main()
