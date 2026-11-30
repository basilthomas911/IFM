"""Independent additive real-tick/source/cohort cross-check for reserved year validation.

Usage: python research/indicator_year_audit_aggregate.py manifest replay-root evaluation-root new-output.json
This checks aggregates and source counts, not an independent re-execution of every quote predictor.
"""
import json
from pathlib import Path
import random
import sys

from verify_indicator_year import Days, VARIANTS, audit_metadata, close, digest, percentile, read


def check_sums(actual, blocks):
    for field in ("Mass", "Brier", "Loss"):
        close(actual[field], sum(b[field] for b in blocks), 2e-6)
    mass = actual["Mass"]
    close(actual["MeanBrier"], actual["Brier"]/mass)
    close(actual["MeanLoss"], actual["Loss"]/mass)
    for field in ("BinMass", "BinProbability", "BinOutcome"):
        for i in range(10):
            close(actual[field][i], sum(b[field][i] for b in blocks), 2e-6)
    close(actual["Ece"], sum(abs(a-b) for a, b in zip(actual["BinProbability"], actual["BinOutcome"]))/mass)


def main():
    manifest_path, replay_root, evaluation_root, output = map(Path, sys.argv[1:])
    manifest, roles = audit_metadata(manifest_path)
    days = Days(manifest, replay_root)
    data = read(evaluation_root / "validation-summary.json")
    coverage = {c["Date"]: c for c in data["Coverage"]}
    assert set(coverage) == set(roles["Validation"])
    ready = 0
    for date in roles["Validation"]:
        day = read(days.paths[date])
        assert day["Date"] == date and day["Role"] == "Validation"
        assert day["ReadyTicks"] == coverage[date]["Ready"]
        ready += day["ReadyTicks"]
    assert ready == data["RealReadyTicks"]
    models = {m["Variant"]: m for m in data["Models"]}
    assert set(models) == set(VARIANTS)
    assert all(m["RealTick"]["Mass"] == ready-data["RealCensoredTicks"] for m in models.values())
    intervals = {}
    for variant, model in models.items():
        sessions = model["BySession"]
        assert set(sessions) == set(coverage)
        check_sums(model["RealTick"], list(sessions.values()))
        for index, b in enumerate(model["RealCalibration"]):
            mass = model["RealTick"]["BinMass"][index]
            close(b["Mass"], mass, 2e-6)
            assert b["Forecasts"] == int(round(mass))
            if mass:
                close(b["MeanProbability"], model["RealTick"]["BinProbability"][index]/mass)
                close(b["SuccessRate"], model["RealTick"]["BinOutcome"][index]/mass)
        for kind in ("PureEMA", "FineEMA", "JointContext"):
            blocks = [next(m["Metrics"] for m in g["Models"] if m["Variant"] == variant)
                      for g in data["RealStateGroups"] if g["Group"].startswith(kind+":")]
            check_sums(model["RealTick"], blocks)
        randomizer = random.Random(20261129)
        draws = []
        dates = sorted(sessions)
        for _ in range(2000):
            sample = [dates[randomizer.randrange(len(dates))] for _ in dates]
            mass = sum(sessions[s]["Mass"] for s in sample)
            gain = sum(models["G"]["BySession"][s]["Brier"]-sessions[s]["Brier"] for s in sample)/mass
            draws.append(gain)
        intervals[variant] = {"BrierGainVsGeometry": [percentile(draws, .025), percentile(draws, .975)],
                              "Bootstrap": "2000 paired whole-session blocks; Python MT19937 seed20261129, descriptive"}
    result = {"Status": "Passed", "ResearchOnly": True, "ValidationSessions": len(coverage),
              "MatchedRealReadyTicks": ready, "SourceReadyCounts": "matched independent replay day counts",
              "AggregateChecks": "pooled/session/calibration and three exhaustive EMA/context partitions",
              "IndependentPairedIntervals": intervals, "VerifierSha256": digest(__file__)}
    allowed = Path(__file__).resolve().parents[1] / ".test-results"
    assert output.resolve().is_relative_to(allowed.resolve()) and not output.exists()
    output.write_text(json.dumps(result, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
