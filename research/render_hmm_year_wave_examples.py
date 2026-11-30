"""Render deterministic archived validation examples; never fit or select models."""
import argparse
import csv
import datetime as dt
import json
import math
import os
from pathlib import Path
from zoneinfo import ZoneInfo


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def features(row, family):
    g, raw, mode, context, sign = (row[k] for k in ("Geometry", "Raw", "LastMode", "Context", "Direction"))
    ratio = math.log(g[0]) - math.log(g[1])
    if family == "GOnly":
        return [ratio]
    x = [ratio, *[int(mode == i) for i in range(5)], sign, g[2], g[3], g[4],
         raw[1], raw[2], sign * raw[3], raw[4], raw[5],
         *[int(context == i) for i in (0, 1, 2, 4)], raw[3], raw[6], math.log1p(row["EventAge"]), int(row["Native"])]
    if family in ("GHMM", "GNoMemory"):
        x += row["NoMemoryAlpha" if family == "GNoMemory" else "Alpha"][:2]
    return x


def predict(row, family, model):
    x = features(row, family)
    t, f = model["Transform"], model["Fit"]
    for j, col in enumerate(t["Columns"]):
        x[col] = (x[col] - t["Means"][j]) / t["Scales"][j]
    z = f["Intercept"] + sum(a * b for a, b in zip(x, f["Coefficients"]))
    return 1 / (1 + math.exp(-z)) if z >= 0 else math.exp(z) / (1 + math.exp(z))


def main():
    parser = argparse.ArgumentParser()
    for name in ("manifest", "clocks", "heads", "output"):
        parser.add_argument("--" + name, required=True)
    args = parser.parse_args()
    output = Path(args.output).resolve()
    if not output.is_relative_to((Path.cwd() / ".test-results").resolve()) or output.exists():
        raise ValueError("Choose a new output directory below .test-results")
    manifest = read(args.manifest)
    dates = {s["Date"] for s in manifest["Sessions"] if s["Role"] == "Validation"}
    families = ("GOnly", "GDirect", "GHMM", "GNoMemory")
    models = {f: read(Path(args.heads) / f / "model.json")["Model"] for f in families}
    selected = {}
    for path in sorted(Path(args.clocks).glob("shard*/clock-20*.json"), key=lambda p: p.name):
        if path.stem[6:] not in dates:
            continue
        day = read(path)
        waves = {w["Id"]: w for w in day["Waves"]}
        rows = {}
        for row in day["Rows"]:
            rows.setdefault(row["Wave"], []).append(row)
        for wave_id, rs in rows.items():
            w = waves[wave_id]
            if w["Reason"] not in ("FirstExtension", "StopFirst") or not any(r["Dc"] for r in rs):
                continue
            key = (w["Direction"], w["Reason"])
            if key not in selected:
                selected[key] = (day["Date"], w, rs)
        if len(selected) == 4:
            break
    if len(selected) != 4:
        raise ValueError("Four direction/outcome examples with initial DC required")
    os.environ.setdefault("MPLCONFIGDIR", str(output.parent / "plot-cache"))
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    import matplotlib.dates as mdates
    output.mkdir()
    zone = ZoneInfo("America/New_York")
    summary = []
    colors = {"GOnly": "#808080", "GDirect": "#377eb8", "GHMM": "#6a3d9a", "GNoMemory": "#e68613"}
    for (direction, reason), (date, wave, rows) in selected.items():
        name = ("up" if direction == 1 else "down") + "-" + reason
        times = [dt.datetime.fromtimestamp(r["AtNs"] / 1e9, dt.timezone.utc).astimezone(zone) for r in rows]
        probabilities = {f: [predict(r, f, models[f]) for r in rows] for f in families}
        records = []
        for i, row in enumerate(rows):
            records.append({"TimeET": times[i].isoformat(), "NativeEvent": row["Native"], "Mode": row["LastMode"],
                            "LastAcceptedITIEvent": ("DC", "TrendExtreme", "Reversal", "OvershootExtended", "OvershootReversal", "Trending")[row["LastMode"]],
                            "WaveDirection": direction,
                            "Price": row["Price"], "ProjectedExtension": row["Target"], "Stop": row["Stop"],
                            "ThresholdAtDC": row["Threshold"], "CurrentATR5m": row["Atr"],
                            "StopTightened": bool(row["Geometry"][2]), "StopExtreme": row["Extreme"],
                            "StopDistanceThresholds": row["Geometry"][0], "TargetDistanceThresholds": row["Geometry"][1],
                            "PureEMAState": {1: "Bullish stack", 0: "Mixed/equal", -1: "Bearish stack"}[row["EmaState"]],
                            "EMA20_5m": row["Ema20"], "EMA50_5m": row["Ema50"], "EMA200_5m": row["Ema200"],
                            "ADX_1m": row["Raw"][1] * 100, "ADXChange": row["Raw"][2] * 100,
                            "DIBalance": row["Raw"][3], "EventAgeSeconds": row["EventAge"],
                            **{f"HMMState{j}": v for j, v in enumerate(row["Alpha"])},
                            **{f"Probability_{f}": probabilities[f][i] for f in families}})
        with (output / (name + ".csv")).open("w", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(records[0]))
            writer.writeheader()
            writer.writerows(records)
        fig, (price_axis, probability_axis) = plt.subplots(2, 1, figsize=(11, 6), sharex=True, layout="constrained")
        for key, label, color in (("Price", "Price", "#222222"), ("Target", "Projected extension", "#228833"), ("Stop", "Carried stop", "#cc3311")):
            price_axis.plot(times, [r[key] for r in rows], label=label, color=color, linewidth=1.4)
        native = [i for i, row in enumerate(rows) if row["Native"]]
        price_axis.scatter([times[i] for i in native], [rows[i]["Price"] for i in native], s=11, color="#222222", zorder=3)
        price_axis.set_ylabel("ES points")
        price_axis.legend(loc="best", fontsize=8)
        for family in families:
            probability_axis.plot(times, probabilities[family], label=family, color=colors[family], linewidth=1.5, linestyle="--" if family == "GNoMemory" else "-")
        probability_axis.set_ylim(0, 1)
        probability_axis.set_ylabel("Extension-first probability")
        probability_axis.xaxis.set_major_formatter(mdates.DateFormatter("%H:%M:%S", tz=zone))
        probability_axis.set_xlabel("Eastern time; native events marked above")
        probability_axis.legend(loc="best", fontsize=8)
        for axis in (price_axis, probability_axis):
            axis.grid(alpha=.18)
        fig.suptitle(f"{date} — {'Up' if direction == 1 else 'Down'} wave — observed {reason}\nFirst chronological example; fitted forecasts, not guaranteed outcomes", fontsize=12)
        fig.savefig(output / (name + ".png"), dpi=150)
        plt.close(fig)
        summary.append({"Date": date, "Wave": wave["Id"], "Direction": direction, "ObservedOutcome": reason,
                        "Policy": "First chronological validation wave of direction/outcome with a numeric DC; no search by probability",
                        "Rows": len(rows), "CSV": name + ".csv", "Plot": name + ".png",
                        "Probabilities": {f: {"Initial": probabilities[f][0], "LastPreterminal": probabilities[f][-1],
                                                "Minimum": min(probabilities[f]), "Maximum": max(probabilities[f])} for f in families},
                        "LastTargetGapPoints": direction * (rows[-1]["Target"] - rows[-1]["Price"]),
                        "LastStopGapPoints": direction * (rows[-1]["Price"] - rows[-1]["Stop"])})
    (output / "summary.json").write_text(json.dumps({"ResearchOnly": True, "Examples": summary}, indent=2), encoding="utf-8")
    print(f"Rendered {len(summary)} examples with full sampled indicator/probability CSVs: {output}")


if __name__ == "__main__":
    main()
