"""Freeze the single-actor Morning Bull profit case from existing controlled files.

File-only preparation: no controller, database, broker, provider or order calls.
Economic settings and market paths are retained, not retuned to manufacture a pass.
"""
from __future__ import annotations
import argparse
import datetime as dt
import hashlib
import json
from pathlib import Path

CASE = "MorningBullProfit.SingleActor.v1"


def reference(path: Path) -> dict:
    return {"Path": str(path.resolve()), "Bytes": path.stat().st_size,
            "Sha256": hashlib.file_digest(path.open("rb"), "sha256").hexdigest()}


def verify(item: dict) -> None:
    actual = reference(Path(item["Path"]))
    if actual["Bytes"] != item["Bytes"] or actual["Sha256"].lower() != item["Sha256"].lower():
        raise ValueError("Original frozen dependency changed")


def prepare(source: Path, preset: Path, output: Path) -> dict:
    if output.exists():
        raise FileExistsError("A new immutable qualification directory is required")
    source_bytes = source.read_bytes()
    market = json.loads(source_bytes)
    settings = json.loads(preset.read_bytes())
    if market.get("Contract") != "ES20261218" or settings.get("QualificationCase") is not None:
        raise ValueError("Original controlled ES source and unmodified base preset required")
    start = dt.datetime.fromisoformat(market["BusinessStartUtc"])
    end = dt.datetime.fromisoformat(market["BusinessExclusiveEndUtc"])
    if start.utcoffset() != dt.timedelta(0) or not dt.timedelta(0) < end-start <= dt.timedelta(minutes=30):
        raise ValueError("A short explicit UTC business interval is required")
    archives = market["MarketArchives"]
    if len(archives) != 1 or "SYNTHETIC" not in Path(archives[0]["Path"]).name.upper():
        raise ValueError("Use the explicitly labelled controlled market archive")
    verify(archives[0])
    verify(settings["HistoricalManifest"])
    if settings["BrokerResponseLatency"] != "00:00:00" or settings["CommissionPerContractSideUsd"] < 0:
        raise ValueError("First qualification requires the pinned zero-response-latency emulator profile and explicit fees")
    recipe = settings["FinancialRecipe"]
    if recipe["Limits"]["MaximumContracts"] != 1 or recipe["Limits"]["MaximumOpenPositions"] != 1:
        raise ValueError("One-contract, one-position financial recipe required")
    settings["QualificationCase"] = CASE
    output.mkdir(parents=True)
    frozen_source = output / "SYNTHETIC-morning-bull-profit-source.json"
    frozen_source.write_bytes(source_bytes)
    frozen_preset = output / "single-actor-morning-bull-profit-preset.json"
    frozen_preset.write_text(json.dumps(settings, indent=2)+"\n", encoding="utf-8")
    source_ref, preset_ref = reference(frozen_source), reference(frozen_preset)
    date = market["ValueDate"]
    inputs = [{"Choice": {"Name": "SYNTHETIC CONTROLLED Morning Bull profit — single actor full lifecycle",
                           "SourceManifestSha256": source_ref["Sha256"], "StrategyPresetSha256": preset_ref["Sha256"],
                           "FirstDate": date, "LastDate": date},
               "SourceManifestPath": source_ref["Path"], "StrategyPresetPath": preset_ref["Path"]}]
    (output/"inputs.json").write_text(json.dumps(inputs, indent=2)+"\n", encoding="utf-8")
    receipt = {"Version": 1, "QualificationCase": CASE, "EvidenceKind": "SyntheticControlled",
               "Scope": "One profitable Morning Bull round trip through the actual single actor",
               "MarketSynthetic": True, "PolicyRetuned": False, "FinancialRecipeChanged": False,
               "CasePreparedOnly": True, "OrdersCreated": False, "DatabaseWrites": False,
               "OriginalSource": reference(source), "OriginalPreset": reference(preset),
               "Source": source_ref, "Preset": preset_ref, "Inputs": reference(output/"inputs.json"),
               "StartDate": date, "EndDateInclusive": date,
               "Acceptance": "Exactly one normal Morning Bull opening and closing; net realized P&L after fees > 0; all owners reconciled and joined"}
    (output/"prepared-case.json").write_text(json.dumps(receipt, indent=2)+"\n", encoding="utf-8")
    return receipt


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path)
    parser.add_argument("--preset", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    print(json.dumps(prepare(args.source, args.preset, args.output), indent=2))
