"""Independent standard-library R0-R5 audit. Does not load the C# engine.
Usage: python research/verify_wave_research.py <experiment.json> <run-dir>
Historical event files supply source identities, not precomputed HMM posteriors.
"""
import collections
import copy
import csv
import datetime as dt
from decimal import Decimal as D
import hashlib
import json
import math
from pathlib import Path
import sys

import verify_pilot as reference
from verify_pilot import close, loss, sigmoid, transform, logit, read, iso_ns


def pilot_break(before, after):
    # Frozen ordinary Oct/Nov-2025 warmup scope, including the Nov-2 DST boundary.
    boundary = iso_ns("2025-11-02T06:00:00Z")
    def local(ns):
        return dt.datetime.fromtimestamp(ns // 10**9, dt.timezone.utc) - dt.timedelta(hours=4 if ns < boundary else 5)
    a, b = local(before), local(after)
    assert dt.date(2025, 10, 1) <= a.date() <= b.date() <= dt.date(2025, 11, 30)
    return a.time() == dt.time(17) and b.time() == dt.time(18) and (
        a.date() == b.date() and a.weekday() < 4 or a.weekday() == 4 and b.date() == a.date() + dt.timedelta(days=2))


def audit_dynamic_source(session, legacy, samples, root):
    """Independent decimal OHLC, indicator and carried-stop reconstruction at price-only snapshots too."""
    folder = Path(root) / session["Date"]
    assert digest(folder / "trades-all.csv") == session["TickSha256"]
    events = {int(e["Id"].rsplit(":", 1)[1]): e for e in legacy["Events"]}
    chosen = {s["Snapshot"]["Order"]: s["Snapshot"] for s in samples}
    buckets = {1: {}, 5: {}}
    active = None
    checked = 0
    with (folder / "trades-all.csv").open() as f:
        for ordinal, row in enumerate(csv.DictReader(f), 1):
            ns, price = int(row["event_ns"]), D(row["price"])
            if ns >= session["CutoffNs"]:
                continue
            for minutes, bars in buckets.items():
                start = ns // (minutes * reference.MINUTE) * (minutes * reference.MINUTE)
                if start not in bars:
                    bars[start] = [start, start + minutes * reference.MINUTE, price, price, price, price]
                b = bars[start]
                b[3], b[4], b[5] = max(b[3], price), min(b[4], price), price
            event = events.get(ordinal)
            if active:
                side = active["side"]
                active["extreme"] = max(active["extreme"], price) if side > 0 else min(active["extreme"], price)
                active["tight"] |= side * (active["extreme"] - active["dc"]) >= active["delta"] / 2
                proposed = active["extreme"] - side * active["delta"] * (D(".5") if active["tight"] else 1)
                active["stop"] = max(active["stop"], proposed) if side > 0 else min(active["stop"], proposed)
                if side * (price - active["stop"]) <= 0 or event and (
                        event["CanonicalEvent"] == 0 and event["Direction"] != side or event["CanonicalEvent"] == 3 and event["Direction"] == side):
                    active = None
            if event and event["DcAnchor"]:
                delta = D(str(event["WaveGeometry"]["Threshold"]))
                active = dict(id=event["WaveId"], side=event["Direction"], dc=price, delta=delta,
                              extreme=price, stop=price - event["Direction"] * delta, tight=False)
            if ordinal in chosen:
                s = chosen[ordinal]
                assert active and active["id"] == s["Wave"] and ns == s["AtNs"]
                close(price, s["Price"])
                g = s["WaveGeometry"]
                close(active["stop"], g["Stop"]["Stop"])
                close(active["extreme"], g["Stop"]["Extreme"])
                assert active["tight"] == g["Stop"]["Tightened"]
                close(s["Geometry"][0], active["side"] * (price - active["stop"]) / active["delta"])
                close(s["Geometry"][3], active["side"] * (active["extreme"] - active["dc"]) / active["delta"])
                checked += 1
    assert ordinal == legacy["SourceRows"] and checked == len(samples)
    warm = []
    with (folder / "warmup-bars.csv").open() as f:
        for r in csv.DictReader(f):
            warm.append([iso_ns(r["intervalstart"]), iso_ns(r["intervalend"]), *[D(r[k]) for k in ("openprice", "highprice", "lowprice", "closeprice")]])
    reference.scheduled = pilot_break
    five = reference.five_indicators(warm + list(buckets[5].values()))
    one = reference.one_indicators(list(buckets[1].values()))
    for s in chosen.values():
        indicator = s["Indicators"]
        f = five[indicator["FiveMinuteEndNs"]]
        a = one[indicator["OneMinuteEndNs"]]
        for value, name in zip(f, ("Atr", "Ema20", "Ema50", "Ema200")):
            close(value, indicator[name])
        for value, name in zip(a, ("PlusDi", "MinusDi", "Adx", "Change")):
            close(value, indicator["Adx"][name])
        expected = [s["Direction"], a[2]/100, a[3]/100, (a[0]-a[1])/(a[0]+a[1]) if a[0]+a[1] else 0,
                    (f[1]-f[2])/f[0], (f[2]-f[3])/f[0]]
        for value, observed in zip(expected, s["Raw"]):
            close(value, observed)
    return checked


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def features(s, family):
    a = s["NoMemoryAlpha"] if family == 5 else s["Alpha"]
    raw, g, e, c, side = s["Raw"], s["Geometry"], s["LastMode"], s["Context"], s["Direction"]
    full = [*a[:2], *[int(e == i) for i in range(5)], side, g[0], g[1], g[2], g[3], g[4],
            raw[1], raw[2], side * raw[3], raw[4], raw[5], *[int(c == i) for i in (0, 1, 2, 4)]]
    if family == 0:
        return []
    if family == 4:
        return full
    if family == 2:
        return full[2:] + [raw[3], raw[6]]
    ratio = math.log(g[0]) - math.log(g[1])
    if family == 1:
        return [ratio]
    v = [*[int(e == i) for i in range(5)], side, g[2], g[3], g[4], raw[1], raw[2], side * raw[3], raw[4], raw[5],
         *[int(c == i) for i in (0, 1, 2, 4)], raw[3], raw[6], math.log1p(s["EventAge"]), int(s["Native"])]
    result = [ratio, *v]
    return result if family == 3 else [*result, *a[:2]]


def predict(model, s):
    return logit(transform(features(s, model["Family"]), model["Transform"]), model["Fit"])


def cell(s):
    near_s, near_t = s["Geometry"][0] <= .1, s["Geometry"][1] <= .1
    return (near_s, near_t)


def weights(rows, training):
    waves = collections.defaultdict(list)
    for i, (s, y) in enumerate(rows):
        waves[s["Wave"]].append(i)
    w = [0.0] * len(rows)
    for indices in waves.values():
        dc = [i for i in indices if rows[i][0]["Dc"]]
        later = [i for i in indices if not rows[i][0]["Dc"]]
        assert len(dc) <= 1
        cells = collections.defaultdict(list)
        for i in later:
            cells[cell(rows[i][0])].append(i)
        later_mass = .5 if training and dc and later else 1
        for indices_in_cell in cells.values():
            for i in indices_in_cell:
                w[i] = later_mass / (len(cells) * len(indices_in_cell))
        if dc:
            w[dc[0]] = .5 if training and later else 1
    return w


def panels(model, rows):
    d = [(s, y) for s, y in rows if s["Dc"]]
    later = [(s, y) for s, y in rows if not s["Dc"]]
    assert d and later

    def measure(data, w):
        z = [predict(model, s) for s, y in data]
        return (sum(a * (sigmoid(b) - y) ** 2 for a, b, (s, y) in zip(w, z, data)) / sum(w),
                sum(a * loss(b, y) for a, b, (s, y) in zip(w, z, data)) / sum(w))
    a = measure(d, [1] * len(d))
    b = measure(later, weights(later, False))
    return ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)


def independent_forward(events, artifact):
    p = artifact["Hmm"]
    previous = None
    result = {}
    for count, e in enumerate(events, 1):
        raw = e["Raw"]
        x = [(float(raw[d]) - artifact["Means"][d]) / artifact["Scales"][d] if e["Mask"][d] else None for d in range(7)]
        logs = []
        for j in range(3):
            b = math.log(p["Events"][j][e["CanonicalEvent"]]) + math.log(p["Contexts"][j][e["Context"]])
            for d, value in enumerate(x):
                if value is not None:
                    var = p["Variances"][j][d]
                    b -= .5 * (math.log(2 * math.pi * var) + (value - p["Means"][j][d]) ** 2 / var)
            logs.append(b)
        prior = p["Initial"] if previous is None else [sum(previous[i] * p["Transitions"][i][j] for i in range(3)) for j in range(3)]

        def posterior(prior_values):
            values = [math.log(a) + b if a else -math.inf for a, b in zip(prior_values, logs)]
            maximum = max(values)
            values = [math.exp(v - maximum) for v in values]
            return [v / sum(values) for v in values]
        previous = posterior(prior)
        result[e["Id"]] = (previous, posterior(artifact["Occupancy"]), count)
    return result


def main():
    manifest_path, run = map(Path, sys.argv[1:])
    experiment, artifact = read(manifest_path), read(run / "model.json")
    assert artifact["Schema"] == experiment["Schema"] == "FuturesItiHmmResearch/v2"
    assert artifact["ExperimentHash"] == digest(manifest_path)
    assert artifact["SnapshotClock"] == "SnapshotClock/v2" and artifact["Weighting"] == "PhaseBalanced/v2" and artifact["RealClock"] == "RealTick/v1"
    for source in artifact["SourceHashes"]:
        name, expected = source.rsplit("|", 1)
        assert digest(name) == expected, name
    assert artifact["Runtime"] and artifact["SelectedSeed"] in (11, 29, 47)
    calculation = read("research/pilots/dynamic-v2/calculation-provenance.json")
    for name, expected in calculation["Files"].items():
        assert digest(name) == expected
    (run / "calculation-provenance.json").write_text(json.dumps(calculation, indent=2) + "\n", encoding="utf-8")
    baseline = read("research/pilots/dynamic-v2/baseline-provenance.json")
    protected = 0
    for name, expected in baseline["Files"].items():
        if name.replace("\\", "/").startswith((".test-results/", "Documents/system/")):
            assert digest(name) == expected, name
            protected += 1
    sessions = {}
    checked_samples = source_samples = 0
    for path in sorted(run.glob("snapshots-*.json")):
        day = read(path)
        date = day["Date"]
        # Frozen baseline has the same qualified source and native event stream.
        legacy = read(Path(".test-results/hmm-final-verified/first/replay") / f"{date}.json")
        assert day["SourceHash"] == legacy["TickHash"]
        session = next(s for s in experiment["Development"] if s["Date"] == date)
        source_samples += audit_dynamic_source(session, legacy, day["Samples"], experiment["InputRoot"])
        forward = independent_forward(legacy["Events"], artifact)
        last_events = {e["Id"]: e for e in legacy["Events"]}
        labels = {w["Id"]: w for w in day["Waves"]}
        rows = []
        seen = set()
        for sample in day["Samples"]:
            s = sample["Snapshot"]
            assert (s["Wave"], s["Source"]) not in seen
            seen.add((s["Wave"], s["Source"]))
            alpha, memoryless, count = forward[s["LastEventId"]]
            assert count == s["HmmCount"]
            for a, b in zip(alpha, s["Alpha"]):
                close(a, b)
            for a, b in zip(memoryless, s["NoMemoryAlpha"]):
                close(a, b)
            event = last_events[s["LastEventId"]]
            assert s["LastMode"] == event["CanonicalEvent"]
            close(s["EventAge"], (s["AtNs"] - s["LastEventNs"]) / 1e9)
            close(s["Raw"][6], event["Raw"][6])
            assert s["LastEmission"] == event["Raw"]
            if s["Native"]:
                assert s["Source"] == s["LastEventId"] and s["EventAge"] == 0
            wave = labels[s["Wave"]]
            assert s["AtNs"] <= wave["TerminalNs"]
            if wave["TerminalSourceId"]:
                assert s["Order"] < int(wave["TerminalSourceId"].rsplit(":", 1)[1])
            if wave["Label"] is not None:
                rows.append((s, wave["Label"]))
            checked_samples += 1
        sessions[date] = rows
    selection = read(run / "selection.json")
    required = {f["Id"] for f in experiment["Folds"]}
    eligible = [c for c in selection["candidates"] if len(c["Folds"]) == len(required)
                and {f["Fold"] for f in c["Folds"]} == required
                and all(f["Valid"] and f["JointBrier"] is not None and f["JointLogLoss"] is not None
                        and math.isfinite(f["JointBrier"]) and math.isfinite(f["JointLogLoss"]) for f in c["Folds"])]

    def best(candidates):
        chosen = candidates[0]
        for c in candidates[1:]:
            b = sum(f["JointBrier"] for f in c["Folds"])/len(required) - sum(f["JointBrier"] for f in chosen["Folds"])/len(required)
            l = sum(f["JointLogLoss"] for f in c["Folds"])/len(required) - sum(f["JointLogLoss"] for f in chosen["Folds"])/len(required)
            tie = c["Lambda"] > chosen["Lambda"] if c["Family"] == chosen["Family"] else c["Family"] < chosen["Family"]
            if b < -1e-10 or abs(b) <= 1e-10 and (l < -1e-10 or abs(l) <= 1e-10 and tie):
                chosen = c
        return chosen
    independent_champions = [best([c for c in eligible if c["Family"] == f]) for f in sorted({c["Family"] for c in eligible})]
    assert [(c["Family"], c["Lambda"]) for c in independent_champions] == [(c["Family"], c["Lambda"]) for c in selection["selection"]["Champions"]]
    independent_winner = best(independent_champions)
    assert independent_winner["Family"] == selection["selection"]["Winner"]["Family"] == artifact["Winner"]
    metrics_checked = 0
    family_names = {0: "Rate", 1: "GOnly", 2: "LDirect", 3: "GDirect", 4: "LHMM", 5: "GNoMemory", 6: "GHMM"}
    for champion in selection["selection"]["Champions"]:
        for fold in experiment["Folds"]:
            candidates = [read(p) for p in run.glob(f"candidate-{fold['Id']}-{family_names[champion['Family']]}-*.json")]
            candidate = next(c for c in candidates if c["Lambda"] == champion["Lambda"])
            assert candidate["Fit"]["Fit"]["Converged"] and candidate["Score"]["Valid"]
            rows = [r for date in fold["Validation"] for r in sessions[date]]
            brier, ll = panels(candidate["Fit"], rows)
            close(brier, candidate["Score"]["JointBrier"])
            close(ll, candidate["Score"]["JointLogLoss"])
            metrics_checked += 1
    # Independently recompute training transforms and final weighted objectives.
    final_rows = [r for date in experiment["FinalHead"] for r in sessions[date]]
    w = weights(final_rows, True)
    for model in artifact["Champions"]:
        raw = [features(s, model["Family"]) for s, y in final_rows]
        t = model["Transform"]
        for index, column in enumerate(t["Columns"]):
            mean = sum(a * x[column] for a, x in zip(w, raw)) / sum(w)
            scale = max(1e-6, math.sqrt(sum(a * (x[column] - mean) ** 2 for a, x in zip(w, raw)) / sum(w)))
            close(mean, t["Means"][index])
            close(scale, t["Scales"][index])
        if model["Family"]:
            objective = sum(a * loss(predict(model, s), y) for a, (s, y) in zip(w, final_rows)) / sum(w)
            objective += model["Fit"]["Lambda"] / 2 * sum(b * b for b in model["Fit"]["Coefficients"])
            close(objective, model["Fit"]["Loss"])
        else:
            prior = (sum(a * y for a, (s, y) in zip(w, final_rows)) + 1) / (sum(w) + 2)
            close(prior, sigmoid(model["Fit"]["Intercept"]))
    traces = 0
    models = {m["Family"]: m for m in artifact["Champions"]}
    for path in run.glob("development-full-waves.jsonl"):
        with path.open(encoding="utf-8-sig") as f:
            for line in f:
                record = json.loads(line)
                if record["Role"] != "Forecast":
                    continue
                for prediction in record["Predictions"]:
                    z = predict(models[prediction["Family"]], record["Snapshot"])
                    close(z, prediction["Logit"])
                    close(sigmoid(z), prediction["Probability"])
                traces += 1
    counterfactuals = []
    for model in artifact["Champions"]:
        for s, y in final_rows[:3]:
            cases = {}
            for state in range(3):
                changed = copy.deepcopy(s)
                changed["Alpha"] = changed["NoMemoryAlpha"] = [int(i == state) for i in range(3)]
                cases[f"alpha{state}"] = sigmoid(predict(model, changed))
            for name, dimension, delta in (("ADXplus10", 1, .1), ("ADXchangePlus1", 2, .01), ("DIplus0.1", 3, .1), ("EMAgap20_50plus1", 4, 1), ("EMAgap50_200plus1", 5, 1)):
                changed = copy.deepcopy(s)
                changed["Raw"][dimension] += delta
                cases[name] = sigmoid(predict(model, changed))
            for context in range(4):
                changed = copy.deepcopy(s)
                changed["Context"] = context
                cases[f"context{context}"] = sigmoid(predict(model, changed))
            for name, dimension in (("halfStopGap", 0), ("halfTargetGap", 1)):
                changed = copy.deepcopy(s)
                changed["Geometry"][dimension] *= .5
                cases[name] = sigmoid(predict(model, changed))
            if model["Family"] in (0, 1, 2, 3):
                close(cases["alpha0"], cases["alpha1"])
                close(cases["alpha1"], cases["alpha2"])
            if model["Family"] in (1, 3, 5, 6):
                baseline_p = sigmoid(predict(model, s))
                assert cases["halfStopGap"] <= baseline_p + 1e-10
                assert cases["halfTargetGap"] >= baseline_p - 1e-10
            counterfactuals.append({"Family": model["Family"], "Source": s["Source"], "Baseline": sigmoid(predict(model, s)), "ConditionalSwaps": cases})
    (run / "counterfactual-influence.json").write_text(json.dumps({"Scope": "Fixed other head inputs; not physically consistent counterfactual market trajectories. Actual physical trajectories are in full-wave traces.", "Examples": counterfactuals}, indent=2) + "\n", encoding="utf-8")
    common = sum(read(p)["ReadyTicks"] for p in run.glob("snapshots-*.json"))
    missing = sum(read(p)["Unavailable"] for p in run.glob("snapshots-*.json"))
    (run / "baseline-only-coverage.json").write_text(json.dumps({"CommonReadyTickForecasts": common,
        "AdditionalActiveTicksUnavailableToFullHead": missing, "BroaderRateInputCoverage": common + missing,
        "Scope": "Coverage only. No broader-cohort metrics are mixed into the paired comparisons."}, indent=2) + "\n", encoding="utf-8")
    if not experiment["Test"]:
        assert read(run / "fresh-evaluation.json")["Status"] == "UnseenDataUnavailable"
        assert read(run / "verification.json")["FreshFilesOpened"] is False
    result = {"Status": "Passed", "IndependentSamples": checked_samples, "IndependentSourceIndicatorStopSnapshots": source_samples, "ChampionFoldMetrics": metrics_checked,
              "IndependentAllFoldSelection": "Passed", "EligibleCandidates": len(eligible),
              "FullTickForecastRows": traces, "ProtectedHistoricalFiles": protected,
              "VerifierHashes": {str(Path(__file__).name): digest(__file__), str(Path(reference.__file__).name): digest(reference.__file__)},
              "Scope": "Independent forward/emission/no-memory, feature/transform/head/selection-metric arithmetic and provenance; fresh market inference is blocked when no certified holdout exists."}
    (run / "independent-verification.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
