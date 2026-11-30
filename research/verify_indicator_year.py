"""Independent standard-library audit for the expanded indicator year experiment.

This module never invokes the fitted C# predictor or trainer. It reconstructs
features, weights, transforms, objective/gradient and held-out cohort metrics.
No fitting, tuning, production IO or market downloads are performed here.
"""
import collections
import gzip
import hashlib
import json
import math
from pathlib import Path
import random
import re
import sys

from verify_indicator_ablation import (
    CONTINUOUS, LAMBDAS, VARIANTS, close, convert, percentile, sigmoid, stable_loss,
)


def read(path):
    path = Path(path)
    if path.suffix == ".gz":
        with gzip.open(path, "rt", encoding="utf-8-sig") as stream:
            return json.load(stream)
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    h = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for block in iter(lambda: stream.read(8 * 1024 * 1024), b""):
            h.update(block)
    return h.hexdigest()


def ema_state(raw):
    return 1 if raw[4] > 0 and raw[5] > 0 else -1 if raw[4] < 0 and raw[5] < 0 else 0


def context(raw):
    state = ema_state(raw)
    if state == 1 and raw[1] >= .25 and raw[3] > 0:
        return 0
    if state == -1 and raw[1] >= .25 and raw[3] < 0:
        return 1
    return 2 if raw[1] < .2 else 3


def feature(row, variant):
    side = row["Direction"]
    raw = row["Raw"]
    stop, target = row["StopDistance"], row["TargetDistance"]
    assert side in (-1, 1) and stop > 0 and target > 0
    assert len(raw) >= 6 and all(math.isfinite(x) for x in raw[:6])
    ratio = [math.log(stop) - math.log(target)]
    a, b = side * raw[4], side * raw[5]
    ema = [a, b, int(a > 0 and b > 0), int(a < 0 and b < 0)]
    adx = [raw[1], raw[2], side * raw[3]]
    return ratio + (ema if variant in ("GEMA", "GBoth") else []) + (adx if variant in ("GADX", "GBoth") else [])


def fixtures():
    row = {"Direction": 1, "Raw": [1, .3, -.01, .4, .2, .1], "StopDistance": .5, "TargetDistance": .25}
    assert feature(row, "G") == [math.log(2)]
    assert feature(row, "GEMA")[1:] == [.2, .1, 1, 0]
    assert feature(row, "GADX")[1:] == [.3, -.01, .4]
    changed = dict(row, Raw=[1, .9, .8, -.5, .2, .1])
    assert feature(changed, "GEMA") == feature(row, "GEMA")
    changed = dict(row, Raw=[1, .3, -.01, .4, -.7, .8])
    assert feature(changed, "GADX") == feature(row, "GADX")
    assert ema_state(row["Raw"]) == 1
    assert ema_state([1, .1, 0, 0, 0, .4]) == 0
    assert ema_state([1, .1, 0, 0, -.2, -.4]) == -1
    assert context(row["Raw"]) == 0
    assert context([1, .19, 0, -.2, .2, .4]) == 2  # Bullish EMA ordering can be joint Range.
    assert context([1, .25, 0, .2, .2, .4]) == 0
    assert context([1, .25, 0, -.2, .2, .4]) == 3
    changed = dict(row, Direction=-1)
    assert feature(changed, "GEMA")[1:] == [-.2, -.1, 0, 1]
    assert feature(changed, "GADX")[-1] == -.4
    close(stable_loss(1000, 0), 1000)
    close(stable_loss(-1000, 1), 1000)
    rows = [dict(row, Wave="a", Dc=True, Order=1, Label=0),
            dict(row, Wave="a", Dc=False, Order=2, Label=0, TargetDistance=.1),
            dict(row, Wave="a", Dc=False, Order=3, Label=0, TargetDistance=.1),
            dict(row, Wave="a", Dc=False, Order=4, Label=0),
            dict(row, Wave="b", Dc=False, Order=1, Label=1)]
    assert phase_weights(rows, True) == [.5, .125, .125, .25, 1]
    assert phase_weights(rows, False) == [1, .25, .25, .5, 1]
    print("Indicator year independent fixtures passed", flush=True)


def phase_weights(rows, training):
    waves = collections.defaultdict(list)
    for index, row in enumerate(rows):
        waves[row["Wave"]].append(index)
    result = [0.0] * len(rows)
    for indices in waves.values():
        dc = [i for i in indices if rows[i]["Dc"]]
        assert len(dc) <= 1
        assert len({rows[i]["Label"] for i in indices}) == 1
        cells = collections.defaultdict(list)
        for i in indices:
            row = rows[i]
            if not row["Dc"]:
                if dc:
                    assert row["Order"] > rows[dc[0]]["Order"]
                cells[(row["StopDistance"] <= .1, row["TargetDistance"] <= .1)].append(i)
        mass = .5 if training and dc and cells else 1.0
        for cell in cells.values():
            for i in cell:
                result[i] = mass / (len(cells) * len(cell))
        if dc:
            result[dc[0]] = .5 if training and cells else 1.0
        close(sum(result[i] for i in indices), 1 if training else 1 + int(bool(dc) and bool(cells)), 1e-8)
    return result


def predict(row, variant, model):
    x = convert(feature(row, variant), model["Transform"])
    fit = model["Fit"]
    return fit["Intercept"] + sum(a * b for a, b in zip(x, fit["Coefficients"]))


class Sums:
    def __init__(self):
        self.mass = self.brier = self.loss = self.predicted = self.observed = 0.0
        self.rows = 0
        self.waves = set()
        self.sessions = set()
        self.bins = [[0.0, 0.0, 0.0, 0] for _ in range(10)]

    def add(self, z, y, weight, wave, session):
        p = sigmoid(z)
        self.mass += weight
        self.brier += weight * (p - y) ** 2
        self.loss += weight * stable_loss(z, y)
        self.predicted += weight * p
        self.observed += weight * y
        self.rows += 1
        self.waves.add(wave)
        self.sessions.add(session)
        b = self.bins[min(9, int(p * 10))]
        b[0] += weight
        b[1] += weight * p
        b[2] += weight * y
        b[3] += 1

    def result(self):
        mass = self.mass
        return {"Snapshots": self.rows, "Waves": len(self.waves), "Sessions": len(self.sessions), "Mass": mass,
                "Brier": self.brier / mass if mass else None, "LogLoss": self.loss / mass if mass else None,
                "MeanProbability": self.predicted / mass if mass else None,
                "ObservedExtensionRate": self.observed / mass if mass else None,
                "ECE": sum(abs(b[1] - b[2]) for b in self.bins) / mass if mass else None,
                "Support": "Descriptive" if len(self.waves) >= 50 and len(self.sessions) >= 10 else "InsufficientSupport"}

    def raw(self):
        return (self.mass, self.brier, self.loss, self.predicted, self.observed)


def choose(candidates):
    eligible = [c for c in candidates if c["Valid"]]
    assert eligible, "No eligible candidate"
    winner = eligible[0]
    for c in eligible[1:]:
        b, l = c["JointBrier"] - winner["JointBrier"], c["JointLogLoss"] - winner["JointLogLoss"]
        if b < -1e-10 or abs(b) <= 1e-10 and (l < -1e-10 or abs(l) <= 1e-10 and c["Lambda"] > winner["Lambda"]):
            winner = c
    return winner


def paired_bootstrap(blocks, model, baseline="G", replicates=2000):
    """Block records are session -> variant -> {DC,LATER} additive Sums/raw tuples."""
    sessions = sorted(blocks)
    if len(sessions) < 2:
        return {"Status": "InsufficientUncertainty", "BrierGain": None}
    randomizer = random.Random(20261129)
    samples = []
    for _ in range(replicates):
        selected = [sessions[randomizer.randrange(len(sessions))] for _ in sessions]
        scores = {}
        for variant in (model, baseline):
            values = []
            for panel in ("DC", "LATER"):
                mass = sum(blocks[s][variant][panel][0] for s in selected)
                if not mass:
                    values = []
                    break
                values.append(sum(blocks[s][variant][panel][1] for s in selected) / mass)
            if values:
                scores[variant] = sum(values) / 2
        if model in scores and baseline in scores:
            samples.append(scores[baseline] - scores[model])
    return {"Status": "DescriptiveSessionBootstrap", "Replicates": len(samples),
            "BrierGain": [percentile(samples, .025), percentile(samples, .975)] if samples else None}


def role_name(value):
    value = value.lower()
    return "Fit" if value in ("fit", "fitting", "train", "training") else "Tune" if value in ("tune", "tuning") else "Validation" if value in ("validation", "holdout", "test") else value


def validate_date_roles(sessions):
    seen = set()
    by_role = collections.defaultdict(list)
    for s in sessions:
        date = s["Date"]
        role = role_name(s["Role"])
        assert date not in seen and role in ("Fit", "Tune", "Validation")
        seen.add(date)
        by_role[role].append(date)
        assert ("2025-11-03" <= date <= "2026-06-30") if role == "Fit" else (
            "2026-07-01" <= date <= "2026-08-31" if role == "Tune" else "2026-09-01" <= date <= "2026-10-31")
    assert all(by_role[r] for r in ("Fit", "Tune", "Validation"))
    assert max(by_role["Fit"]) < min(by_role["Tune"]) <= max(by_role["Tune"]) < min(by_role["Validation"])
    return by_role


FINE_STATES = ("20>50>200", "20>200>50", "50>20>200", "50>200>20", "200>20>50", "200>50>20", "Equality")


def fine_state(row):
    values = [(row["Ema20"], "20"), (row["Ema50"], "50"), (row["Ema200"], "200")]
    if len({value for value, _ in values}) < 3:
        return "Equality"
    return ">".join(name for _, name in sorted(values, reverse=True))


def audit_metadata(manifest_path):
    manifest_path = Path(manifest_path)
    if "ParentManifestSha256" in read(manifest_path):
        parent_path = Path("research/pilots/indicator-year-v1/manifest.json")
        parent, parent_roles = audit_metadata(parent_path)
        qualified = read(manifest_path)
        assert qualified["ParentManifestSha256"] == digest(parent_path)
        ledger_path = manifest_path.parent / "qualification-ledger.json"
        ledger = read(ledger_path)
        assert qualified["QualificationLedgerSha256"] == digest(ledger_path)
        assert ledger["ParentManifestSha256"] == digest(parent_path)
        original = {s["Date"]: s for s in parent["Sessions"]}
        keep = {s["Date"]: s for s in qualified["Sessions"]}
        assert all(original[date] == value for date, value in keep.items())
        assert set(keep) == set(ledger["Qualified"])
        failures = {f["Date"]: f for f in ledger["Failures"]}
        assert set(original) - set(keep) == set(failures)
        assert len(failures) == 18
        for date, failure in failures.items():
            assert failure["Role"] == original[date]["Role"] and failure["Status"] == "QualificationFailed"
            assert "Missing/empty scheduled interval" in failure["Message"]
            assert not any(key.lower() in ("label", "pnl", "success", "probability") for key in failure)
        for key in ("FitEnd", "TuneEnd", "ValidationStart", "ValidationEnd", "SelectionPolicy", "SourceFacades"):
            assert qualified[key] == parent[key]
        roles = validate_date_roles(qualified["Sessions"])
        assert {r: len(v) for r, v in roles.items()} == {"Fit": 160, "Tune": 42, "Validation": 37}
        return qualified, roles
    manifest = read(manifest_path)
    assert manifest["Schema"] == "IndicatorYear/v1"
    roles = validate_date_roles(manifest["Sessions"])
    assert {r: len(v) for r, v in roles.items()} == {"Fit": 169, "Tune": 44, "Validation": 44}
    assert "Never refit on Tune or Validation" in manifest["SelectionPolicy"]
    frozen = read(manifest_path.parent / "freeze.json")
    inventory = read(manifest_path.parent / "inventory.json")
    assert digest(manifest_path) == frozen["ManifestSha256"]
    assert digest(manifest_path.parent / "inventory.json") == frozen["InventorySha256"]
    assert inventory["Available"] == 258 and inventory["Admitted"] == 257 and not inventory["MetadataViolations"]
    assert inventory["RoleCounts"] == frozen["Counts"] == {r: len(v) for r, v in roles.items()}
    admitted = {s["Date"]: s for s in manifest["Sessions"]}
    assert "2026-04-03" not in admitted
    for item in inventory["Inventory"]:
        assert digest(Path(manifest["InputRoot"]) / item["Date"] / "historical-source-proof.json") == item["ProofSha256"]
    compatibility_path = manifest_path.parent / "compatibility.json"
    compatibility = read(compatibility_path)
    assert digest(compatibility_path) == frozen["CompatibilitySha256"]
    assert compatibility["OnlyMetadataAugmented"] and compatibility["OriginalArchiveFilesUntouched"]
    assert len(compatibility["Entries"]) == len(manifest["SourceFacades"]) == 22
    for entry in compatibility["Entries"]:
        original, normalized = read(entry["OriginalProof"]), read(entry["NormalizedProof"])
        assert digest(entry["OriginalProof"]) == entry["OriginalProofSha256"]
        assert digest(entry["NormalizedProof"]) == entry["NormalizedProofSha256"]
        assert digest(entry["ClockEvidence"]) == entry["ClockEvidenceSha256"]
        assert entry["ClockEvidenceRecord"]["original_ticks_and_clocks_match"]
        assert entry["ClockEvidenceRecord"]["rows"] == original["rows"]
        assert set(normalized) - set(original) == {"contract", "instrument", "original_timestamps_preserved"}
        assert all(normalized[k] == value for k, value in original.items())
        s = admitted[entry["Date"]]
        assert normalized["contract"] == s["Contract"] and normalized["instrument"] == s["Instrument"]
        assert normalized["original_timestamps_preserved"] is True
        assert normalized["canonical_sha256"] == s["TickSha256"] and normalized["warmup_sha256"] == s["WarmupSha256"]
        assert manifest["SourceFacades"][entry["Date"]] == entry["SourceFacade"]
        assert not entry["TickOrWarmupDataModified"]
    return manifest, roles


class Days:
    def __init__(self, manifest, root):
        self.manifest = manifest
        self.sessions = {s["Date"]: s for s in manifest["Sessions"]}
        self.paths = {}
        for path in Path(root).rglob("day-*.json"):
            date = path.stem[4:]
            assert date in self.sessions and date not in self.paths, (date, path)
            self.paths[date] = path
        assert set(self.paths) == set(self.sessions), (set(self.sessions) - set(self.paths))
        self.fine_boundary_rows = 0

    def load(self, date):
        day = read(self.paths[date])
        session = self.sessions[date]
        assert day["Schema"] == "IndicatorYearDay/v1" and day["Date"] == date and day["Role"] == session["Role"]
        assert day["TickHash"] == session["TickSha256"] and day["WarmupHash"] == session["WarmupSha256"]
        labels = {wave["Id"]: wave for wave in day["Waves"]}
        assert len(labels) == len(day["Waves"])
        assert all(w["Reason"] != "IncompleteHistory" for w in day["Waves"])
        rows = []
        seen = set()
        for source in day["Rows"]:
            row = dict(source)
            assert row["Wave"] in labels
            wave = labels[row["Wave"]]
            assert row["Order"] not in seen
            seen.add(row["Order"])
            assert row["AtNs"] < session["CutoffNs"] and row["AtNs"] <= wave["TerminalNs"]
            if wave["TerminalSourceId"]:
                assert row["Order"] < int(wave["TerminalSourceId"].rsplit(":", 1)[1])
            assert row["Direction"] == row["Raw"][0] == wave["Direction"]
            assert row["EmaState"] == ema_state(row["Raw"])
            assert row["Context"] == context(row["Raw"])
            assert row["FineEmaState"] in FINE_STATES
            implied = 1 if row["FineEmaState"] == "20>50>200" else -1 if row["FineEmaState"] == "200>50>20" else 0
            assert implied == row["EmaState"]
            if fine_state(row) != row["FineEmaState"]:
                values = [row["Ema20"], row["Ema50"], row["Ema200"]]
                assert any(abs(a-b) <= 2*max(math.ulp(a), math.ulp(b)) for i, a in enumerate(values) for b in values[i+1:])
                self.fine_boundary_rows += 1  # Original decimal ordering was retained by the adapter.
            assert row["Atr"] > 0
            close((row["Ema20"]-row["Ema50"])/row["Atr"], row["Raw"][4], 1e-8)
            close((row["Ema50"]-row["Ema200"])/row["Atr"], row["Raw"][5], 1e-8)
            if wave["Label"] is None:
                continue
            assert wave["Label"] in (0, 1)
            row["Label"] = wave["Label"]
            row["Session"] = date
            rows.append(row)
        return rows

    def each(self, roles):
        roles = set(roles)
        for date, session in sorted(self.sessions.items()):
            if session["Role"] in roles:
                yield date, self.load(date)


def golden_adapter_check(days):
    old = Path(".test-results/hmm-dynamic-v2-final/first")
    count = 0
    for path in sorted(old.glob("snapshots-*.json")):
        old_day = read(path)
        date = old_day["Date"]
        if date not in days.sessions:
            continue
        current = {r["Order"]: r for r in days.load(date)}
        old_labels = {w["Id"]: w["Label"] for w in old_day["Waves"]}
        previous = {sample["Snapshot"]["Order"]: sample["Snapshot"] for sample in old_day["Samples"]
                    if old_labels[sample["Snapshot"]["Wave"]] is not None}
        assert set(current) == set(previous), date
        for order, a in current.items():
            b = previous[order]
            assert a["Wave"] == b["Wave"] and a["Dc"] == b["Dc"] and a["Native"] == b["Native"]
            assert a["Context"] == b["Context"] and a["Direction"] == b["Direction"] and a["AtNs"] == b["AtNs"]
            for x, y in zip(a["Raw"], b["Raw"][:6]):
                close(x, y, 1e-12)
            close(a["StopDistance"], b["Geometry"][0], 1e-12)
            close(a["TargetDistance"], b["Geometry"][1], 1e-12)
            assert a["Label"] == old_labels[a["Wave"]]
            count += 1
    assert count == 127158
    return count


def validate_model_shape(model, variant):
    t, fit = model["Transform"], model["Fit"]
    assert model["Variant"] == variant
    assert t["Columns"] == CONTINUOUS[variant]
    assert len(fit["Coefficients"]) == {"G": 1, "GEMA": 5, "GADX": 4, "GBoth": 8}[variant]
    assert fit["Converged"] and fit["Coefficients"][0] >= 0
    assert fit["Lambda"] in LAMBDAS
    assert all(math.isfinite(x) for x in [fit["Intercept"], *fit["Coefficients"], *t["Means"], *t["Scales"]])
    assert all(x >= 1e-6 for x in t["Scales"])


def audit_training(models, days):
    stats = {}
    total_rows, waves, sessions = 0, set(), set()
    for variant, model in models.items():
        validate_model_shape(model, variant)
        n = len(model["Fit"]["Coefficients"])
        stats[variant] = {"Mass": 0.0, "Sum": [0.0]*n, "Square": [0.0]*n,
                          "Loss": 0.0, "Gradient": [0.0]*(n+1)}
    for date, rows in days.each(["Fit"]):
        sessions.add(date)
        waves.update(row["Wave"] for row in rows)
        total_rows += len(rows)
        w = phase_weights(rows, True)
        for row, weight in zip(rows, w):
            for variant, model in models.items():
                stat = stats[variant]
                raw = feature(row, variant)
                x = convert(raw, model["Transform"])
                fit = model["Fit"]
                z = fit["Intercept"]+sum(b*v for b, v in zip(fit["Coefficients"], x))
                stat["Mass"] += weight
                stat["Loss"] += weight*stable_loss(z, row["Label"])
                residual = weight*(-sigmoid(-z) if row["Label"] else sigmoid(z))
                stat["Gradient"][0] += residual
                for j, value in enumerate(raw):
                    stat["Sum"][j] += weight*value
                    stat["Square"][j] += weight*value*value
                    stat["Gradient"][j+1] += residual*x[j]
        print(f"Independent uncollapsed Fit audit {date}: {len(rows)} rows", flush=True)
    results = {}
    for variant, model in models.items():
        stat, t, fit = stats[variant], model["Transform"], model["Fit"]
        mass = stat["Mass"]
        close(mass, len(waves), 1e-6)
        for i, col in enumerate(t["Columns"]):
            mean = stat["Sum"][col]/mass
            sd = max(1e-6, math.sqrt(max(0, stat["Square"][col]/mass-mean*mean)))
            close(t["Means"][i], mean, 2e-8)
            close(t["Scales"][i], sd, 2e-8)
        objective = stat["Loss"]/mass+fit["Lambda"]*.5*sum(b*b for b in fit["Coefficients"])
        close(objective, fit["Loss"], 2e-8)
        gradient = [value/mass for value in stat["Gradient"]]
        for j, beta in enumerate(fit["Coefficients"], 1):
            gradient[j] += fit["Lambda"]*beta
        a = fit["Coefficients"][0]
        gradient[1] = a-max(0, a-gradient[1])
        norm = max(abs(g) for g in gradient)
        assert norm <= 1.03e-6, (variant, norm)
        results[variant] = {"UncollapsedObjective": objective, "ProjectedGradientInfinity": norm, "TrainingMass": mass}
    return {"FittingSessions": len(sessions), "FittingWaves": len(waves), "FittingSnapshots": total_rows, "Models": results}


def audit_tuning(days, model_root, artifacts):
    candidates = {}
    sums = {}
    for variant in VARIANTS:
        selected = read(Path(model_root) / variant / "selection.json")
        assert {c["Lambda"] for c in selected["Candidates"]} == set(LAMBDAS)
        candidates[variant] = selected
        for c in selected["Candidates"]:
            if c["Status"] == "Converged":
                validate_model_shape(c["Model"], variant)
                sums[(variant, c["Lambda"])] = {"DC": Sums(), "LATER": Sums()}
    rows_count = 0
    for date, rows in days.each(["Tune"]):
        rows_count += len(rows)
        dc = [r for r in rows if r["Dc"]]
        later = [r for r in rows if not r["Dc"]]
        panels = (("DC", dc, [1.0]*len(dc)), ("LATER", later, phase_weights(later, False)))
        for variant in VARIANTS:
            for c in candidates[variant]["Candidates"]:
                if c["Status"] != "Converged":
                    assert c["TuneScore"] is None
                    continue
                model = c["Model"]
                for panel, data, w in panels:
                    target = sums[(variant, c["Lambda"])][panel]
                    for row, weight in zip(data, w):
                        target.add(predict(row, variant, model), row["Label"], weight, row["Wave"], date)
        print(f"Independent Tune candidate audit {date}: {len(rows)} rows", flush=True)
    selected_info = {}
    checks = 0
    for variant in VARIANTS:
        options = []
        for c in candidates[variant]["Candidates"]:
            if c["Status"] != "Converged":
                options.append({"Valid": False, "Lambda": c["Lambda"]})
                continue
            scored = sums[(variant, c["Lambda"])]
            a, b = scored["DC"].result(), scored["LATER"].result()
            for actual, expected in ((c["TuneScore"]["Dc"], a), (c["TuneScore"]["Later"], b)):
                close(actual["Mass"], expected["Mass"], 1e-6)
                close(actual["MeanBrier"], expected["Brier"])
                close(actual["MeanLoss"], expected["LogLoss"])
            jb, jl = (a["Brier"]+b["Brier"])/2, (a["LogLoss"]+b["LogLoss"])/2
            close(c["TuneScore"]["JointBrier"], jb)
            close(c["TuneScore"]["JointLogLoss"], jl)
            options.append({"Valid": True, "Lambda": c["Lambda"], "JointBrier": jb, "JointLogLoss": jl})
            checks += 1
        winner = choose(options)
        declared = candidates[variant]["Selected"]
        artifact = artifacts[variant]
        assert winner["Lambda"] == declared["Lambda"] == artifact["SelectedLambda"]
        assert declared["Model"] == artifact["Model"], "Selected fitting model must not be refitted on Tune/Validation"
        selected_info[variant] = winner
    return {"CandidateScoreChecks": checks, "TuningRows": rows_count, "Selection": selected_info}


def add_panel(target, rows, variant, weights):
    for row, w in zip(rows, weights):
        target.add(row["_Z"][variant], row["Label"], w, row["Wave"], row["Session"])


def compare_panel(declared, expected):
    if not expected["Mass"]:
        assert declared["Status"] == "InsufficientEvidence"
        return
    assert declared["Status"] == "Computed"
    assert declared["Snapshots"] == expected["Snapshots"]
    assert declared["Waves"] == expected["Waves"] and declared["Sessions"] == expected["Sessions"]
    close(declared["MeanProbability"], expected["MeanProbability"])
    close(declared["ObservedSuccess"], expected["ObservedExtensionRate"])
    close(declared["Metrics"]["MeanBrier"], expected["Brier"])
    close(declared["Metrics"]["MeanLoss"], expected["LogLoss"])


def audit_validation(days, artifacts, evaluation_root):
    evaluation_root = Path(evaluation_root)
    declared = read(evaluation_root / "validation-summary.json")
    records = (json.loads(line) for line in (evaluation_root / "validation-predictions.jsonl").open(encoding="utf-8-sig"))
    models = {v: artifacts[v]["Model"] for v in VARIANTS}
    groups = {}
    overall = {v: {"DC": Sums(), "LATER": Sums()} for v in VARIANTS}
    blocks = {}
    rows_count, waves, sessions = 0, set(), set()
    for date, rows in days.each(["Validation"]):
        sessions.add(date)
        rows_count += len(rows)
        wave_ids = {r["Wave"] for r in rows}
        assert not waves.intersection(wave_ids)
        waves.update(wave_ids)
        local_groups = collections.defaultdict(list)
        for row in rows:
            prediction = next(records)
            assert prediction["Session"] == date and prediction["Label"] == row["Label"]
            assert prediction["Row"] == {k: value for k, value in row.items() if k not in ("Label", "Session", "_Z")}
            expected = {item["Variant"]: item for item in prediction["Predictions"]}
            assert set(expected) == set(VARIANTS)
            row["_Z"] = {}
            for variant in VARIANTS:
                z = predict(row, variant, models[variant])
                close(z, expected[variant]["Logit"])
                close(sigmoid(z), expected[variant]["Probability"])
                row["_Z"][variant] = z
            for key in (("PureEMA", row["Direction"], row["EmaState"]),
                        ("PureEMAFine", row["Direction"], row["FineEmaState"]),
                        ("JointContext", row["Direction"], row["Context"])):
                local_groups[key].append(row)
        dc, later = [r for r in rows if r["Dc"]], [r for r in rows if not r["Dc"]]
        ww = {"DC": [1.0]*len(dc), "LATER": phase_weights(later, False)}
        data = {"DC": dc, "LATER": later}
        blocks[date] = {}
        for variant in VARIANTS:
            blocks[date][variant] = {}
            for panel in ("DC", "LATER"):
                add_panel(overall[variant][panel], data[panel], variant, ww[panel])
                block = Sums()
                add_panel(block, data[panel], variant, ww[panel])
                blocks[date][variant][panel] = block.raw()
        for key, cohort in local_groups.items():
            target = groups.setdefault(key, {v: {"DC": Sums(), "LATER": Sums()} for v in VARIANTS})
            d, l = [r for r in cohort if r["Dc"]], [r for r in cohort if not r["Dc"]]
            lw = phase_weights(l, False)
            for variant in VARIANTS:
                add_panel(target[variant]["DC"], d, variant, [1.0]*len(d))
                add_panel(target[variant]["LATER"], l, variant, lw)
        print(f"Independent reserved Validation audit {date}: {len(rows)} rows", flush=True)
    assert next(records, None) is None
    assert declared["ValidationWaves"] == len(waves) and declared["ValidationSessions"] == len(sessions)
    assert declared["ValidationSnapshots"] == rows_count
    scores = {}
    for item in declared["Models"]:
        v = item["Variant"]
        d, l = overall[v]["DC"].result(), overall[v]["LATER"].result()
        close(item["Score"]["JointBrier"], (d["Brier"]+l["Brier"])/2)
        close(item["Score"]["JointLogLoss"], (d["LogLoss"]+l["LogLoss"])/2)
        close(item["Score"]["Dc"]["MeanBrier"], d["Brier"])
        close(item["Score"]["Later"]["MeanBrier"], l["Brier"])
        scores[v] = {"DC": d, "LATER": l, "JointBrier": (d["Brier"]+l["Brier"])/2,
                     "JointLogLoss": (d["LogLoss"]+l["LogLoss"])/2,
                     "GainIntervalVersusGeometry": paired_bootstrap(blocks, v)}
    cohort_results = []
    expected_groups = {("PureEMA", side, state) for side in (-1, 1) for state in (-1, 0, 1)}
    expected_groups |= {("PureEMAFine", side, state) for side in (-1, 1) for state in FINE_STATES}
    expected_groups |= {("JointContext", side, state) for side in (-1, 1) for state in range(5)}
    declared_groups = {(g["Type"], g["Direction"], g["State"]): g for g in declared["StateGroups"]}
    assert set(declared_groups) == expected_groups
    for key in sorted(expected_groups, key=str):
        actual = declared_groups[key]
        target = groups.get(key, {v: {"DC": Sums(), "LATER": Sums()} for v in VARIANTS})
        result = {"Type": key[0], "Direction": key[1], "State": key[2], "Models": {}}
        for model in actual["Models"]:
            v = model["Variant"]
            d, l = target[v]["DC"].result(), target[v]["LATER"].result()
            compare_panel(model["Dc"], d)
            compare_panel(model["Later"], l)
            result["Models"][v] = {"DC": d, "LATER": l}
        cohort_results.append(result)
    return {"ValidationSessions": len(sessions), "ValidationWaves": len(waves), "ValidationRows": rows_count,
            "Models": scores, "StateGroups": cohort_results}


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        fixtures()
    elif len(sys.argv) == 3 and sys.argv[1] == "--metadata":
        m, roles = audit_metadata(sys.argv[2])
        print(json.dumps({"Status": "Passed", "Roles": {r: len(v) for r, v in roles.items()}}))
    else:
        args = sys.argv[1:]
        fit_only = args and args[0] == "--fit-audit"
        if fit_only:
            args = args[1:]
        if len(args) != (4 if fit_only else 5):
            raise SystemExit("Usage: [--fit-audit] manifest.json replay-root model-root [evaluation-root] new-output.json")
        manifest_path, replay_root, model_root = map(Path, args[:3])
        output = Path(args[-1])
        assert not output.exists(), "Preserve existing verification output"
        allowed = Path(__file__).resolve().parents[1] / ".test-results"
        assert output.resolve().is_relative_to(allowed.resolve())
        manifest, roles = audit_metadata(manifest_path)
        days = Days(manifest, replay_root)
        freeze_path = model_root.parent / "model-freeze.json"
        freeze = read(freeze_path)
        assert freeze["Schema"] == "IndicatorYearModelsFrozen/v1" and freeze["ManifestSha256"] == digest(manifest_path)
        assert not freeze["ValidationModelSelection"] and freeze["SelectedLambdaFrom"] == "Tune dates only"
        assert set(freeze["Models"]) == set(VARIANTS)
        artifacts = {}
        for variant in VARIANTS:
            path = model_root / variant / "model.json"
            assert digest(path) == freeze["Models"][variant]["Sha256"]
            artifact = read(path)
            assert artifact["Schema"] == "IndicatorYearModel/v1" and artifact["ManifestHash"] == digest(manifest_path)
            assert artifact["Variant"] == variant and artifact["SelectionRole"] == "Tune only"
            assert artifact["ValidationStatus"] == "Not opened by fitting/selection"
            lock = read(model_root / variant / "fit-lock.json")
            assert lock["FittingDates"] == roles["Fit"] and lock["TuningDates"] == roles["Tune"]
            assert lock["ValidationUsedForSelection"] is False
            assert lock["Continuous"] == CONTINUOUS[variant] and lock["Lambdas"] == list(LAMBDAS)
            for source in artifact["CodeHashes"]:
                name, expected = source.rsplit("|", 1)
                assert digest(name) == expected, name
            for source in artifact["DataHashes"]:
                name, expected = source.rsplit("|", 1)
                date = name[4:-5]
                assert digest(days.paths[date]) == expected
            artifacts[variant] = artifact
        source = Path("research/FuturesItiHmm.IndicatorYear.Runner/YearRunner.cs").read_text(encoding="utf-8-sig")
        assert 'LoadDays(manifestPath,replayRoot,["Fit","Tune"])' in source
        assert source.index('if(roles is not null&&!roles.Contains(s.Role))continue') < source.index('var day=Read<YearDay>(p)')
        golden = golden_adapter_check(days)
        training = audit_training({v: artifacts[v]["Model"] for v in VARIANTS}, days)
        for v, artifact in artifacts.items():
            assert artifact["FittingWaves"] == training["FittingWaves"]
            assert artifact["FittingSessions"] == training["FittingSessions"]
            assert artifact["FittingSnapshots"] == training["FittingSnapshots"]
        tuning = audit_tuning(days, model_root, artifacts)
        result = {"Status": "Passed", "ResearchOnly": True, "Independent": True,
                  "ManifestSha256": digest(manifest_path), "ModelsFrozenSha256": digest(freeze_path),
                  "Roles": {r: len(v) for r, v in roles.items()}, "Original17SessionGoldenRows": golden,
                  "Training": training, "Tuning": tuning, "FineOrderingFloatBoundaryRows": days.fine_boundary_rows,
                  "Scope": "Chronologically reserved archived validation, prior strategy exposure; not certified untouched fresh data",
                  "VerifierSha256": digest(__file__)}
        if not fit_only:
            result["Validation"] = audit_validation(days, artifacts, args[3])
        output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
        print(json.dumps({k: v for k, v in result.items() if k not in ("Training", "Tuning", "Validation")}))
