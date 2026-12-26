"""Independent supplied-data ATR assertion authoring; no application or financial execution."""
from __future__ import annotations

import argparse
from fractions import Fraction
import hashlib
import json
from pathlib import Path

from DeriveMorningBullInputOracle import quotes

FIVE_MINUTES = 300_000_000_000


def author(source: Path, expected_sha256: str, fill_ns: int) -> dict:
    raw = source.read_bytes()
    actual_hash = hashlib.sha256(raw).hexdigest()
    if actual_hash != expected_sha256:
        raise ValueError("Original source pin changed")
    _, rows = quotes(raw)
    trades = [r for r in rows if r["action"] == "T" and r["quantity"] > 0]
    groups: dict[int, list] = {}
    for row in trades:
        if row["event"] <= fill_ns and row["receive"] <= fill_ns:
            groups.setdefault(row["event"] // FIVE_MINUTES * FIVE_MINUTES, []).append(row)
    bars = []
    seed = []
    previous_close = None
    atr = None
    for start, observed in sorted(groups.items()):
        end = start + FIVE_MINUTES
        # The original later observation proves the interval has closed. This
        # is source evidence, not a claim of an application publication receipt.
        close_witness = next((r for r in trades if r["event"] >= end and r["receive"] <= fill_ns), None)
        if end > fill_ns or close_witness is None:
            continue
        prices = [Fraction(r["price"]) for r in observed]
        high, low, close = max(prices), min(prices), prices[-1]
        tr = high - low
        if previous_close is not None:
            tr = max(tr, abs(high - previous_close), abs(low - previous_close))
        if atr is None:
            seed.append(tr)
            if len(seed) == 14:
                atr = sum(seed) / 14
        else:
            atr = (atr * 13 + tr) / 14
        previous_close = close
        bars.append({"startNs": start, "endNs": end,
                     "firstOriginalRecord": observed[0]["ordinal"],
                     "lastOriginalRecord": observed[-1]["ordinal"],
                     "intervalClosedByOriginalRecord": close_witness["ordinal"],
                     "open": str(prices[0]), "high": str(high), "low": str(low), "close": str(close),
                     "trueRangeExact": str(tr), "atr14Exact": str(atr) if atr is not None else None})
    if atr is None or atr <= 0:
        raise ValueError("Original completed bars do not supply a positive warmed ATR14")
    ticks = (atr * 4).__ceil__()
    return {"schema": "MorningBull.IndependentOriginalBarsAtrOracle.v1",
            "classification": "SyntheticControlledOriginalSource",
            "source": {"path": str(source.resolve()), "bytes": len(raw), "sha256": actual_hash},
            "actualFillCutNs": fill_ns, "period": 14, "timeframeNs": FIVE_MINUTES,
            "method": "Exact rational OHLC true ranges; arithmetic mean first14; Wilder recurrence thereafter; no empty-bar fill",
            "completedBars": bars, "frozenAtr14Exact": str(atr),
            "frozenAtr14Display": float(atr), "tickCeilingDistance": str(Fraction(ticks, 4)),
            "applicationPublicationProved": False, "applicationResultsRead": False,
            "expectedTradeOutcomesRead": False, "financialActionsPerformed": False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--source-sha256", required=True)
    parser.add_argument("--fill-ns", type=int, required=True)
    parser.add_argument("--new-output", type=Path, required=True)
    args = parser.parse_args()
    result = author(args.source, args.source_sha256, args.fill_ns)
    result["authorSha256"] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    with args.new_output.open("x", encoding="utf-8") as output:
        json.dump(result, output, indent=2)
        output.write("\n")
    print(json.dumps({"output": str(args.new_output), "completedBars": len(result["completedBars"]),
                      "frozenAtr14Display": result["frozenAtr14Display"],
                      "tickCeilingDistance": result["tickCeilingDistance"],
                      "applicationPublicationProved": False, "financialActionsPerformed": False}))


if __name__ == "__main__":
    main()
