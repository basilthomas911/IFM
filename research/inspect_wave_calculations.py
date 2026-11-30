"""Expand every retained complete-wave forecast into auditable head arithmetic.
Usage: python research/inspect_wave_calculations.py model.json full-waves.jsonl new-output.jsonl
Read-only inputs; no fitting. Compares every recomputed logit with the C# trace.
"""
import hashlib
import json
from pathlib import Path
import sys

from verify_wave_research import features
from verify_pilot import close, logit, read, sigmoid, transform


def main():
    model_path, input_path, output_path = map(Path, sys.argv[1:])
    root = Path(__file__).resolve().parents[1] / ".test-results"
    if not output_path.resolve().is_relative_to(root.resolve()):
        raise ValueError("Calculation traces must remain beneath repository .test-results")
    artifact = read(model_path)
    assert artifact["Schema"] == "FuturesItiHmmResearch/v2"
    models = {m["Family"]: m for m in artifact["Champions"]}
    count = 0
    with input_path.open(encoding="utf-8-sig") as source, output_path.open("x", encoding="utf-8") as output:
        header = {"Role": "CalculationSchema", "ModelSha256": hashlib.sha256(model_path.read_bytes()).hexdigest(),
                  "InspectorSha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                  "Models": [{"Family": m["Family"], "Columns": m["Columns"], "Coefficients": m["Fit"]["Coefficients"],
                              "Transform": m["Transform"]} for m in artifact["Champions"]],
                  "Scope": "Exact fitted development reconstruction; outcome annotations are separate from causal inputs."}
        output.write(json.dumps(header, separators=(",", ":")) + "\n")
        for line in source:
            record = json.loads(line)
            if record["Role"] != "Forecast":
                output.write(json.dumps(record, separators=(",", ":")) + "\n")
                continue
            heads = []
            for prediction in record["Predictions"]:
                model = models[prediction["Family"]]
                raw = features(record["Snapshot"], model["Family"])
                standardized = transform(raw, model["Transform"])
                contributions = [x * b for x, b in zip(standardized, model["Fit"]["Coefficients"])]
                z = model["Fit"]["Intercept"] + sum(contributions)
                close(z, logit(standardized, model["Fit"]))
                close(z, prediction["Logit"])
                close(sigmoid(z), prediction["Probability"])
                heads.append({"Family": model["Family"], "RawFeatures": raw, "StandardizedFeatures": standardized,
                              "Contributions": contributions, "Intercept": model["Fit"]["Intercept"], "Logit": z,
                              "Probability": sigmoid(z)})
            output.write(json.dumps({"Role": "ForecastCalculation", "CausalInputs": record["Snapshot"], "Heads": heads,
                                     "ObservedSeparately": {"Label": record["Observed"], "Reason": record["TerminalReason"]}},
                                    separators=(",", ":")) + "\n")
            count += 1
    print(json.dumps({"Status": "Passed", "ForecastCalculations": count, "Output": str(output_path)}))


if __name__ == "__main__":
    main()
