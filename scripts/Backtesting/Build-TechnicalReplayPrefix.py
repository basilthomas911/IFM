"""Prepare a five-second or one-minute historical source slice; never activate a catalog or run.

Only the exclusive end and unused future calendar references may differ. Full
archive verification remains the ordinary worker's responsibility. This is a
technical measurement input, never strategy acceptance or historical returns.
"""
import argparse
import calendar
import copy
import datetime as dt
import hashlib
import json
import re
from pathlib import Path

SCOPE = "TechnicalPerformancePrefix_NoStrategyAcceptance"
NAME = "TECHNICAL PERFORMANCE PREFIX - five seconds - NO strategy acceptance"
MAX_JSON = 1048576
DURATIONS = (5, 60)


def duration(value):
    require(type(value) is int and value in DURATIONS, "Declared duration must be 5 or 60 seconds")
    return value


def choice_name(seconds):
    return NAME if duration(seconds) == 5 else "TECHNICAL PERFORMANCE PREFIX - one minute - NO strategy acceptance"



def require(condition, message):
    if not condition:
        raise ValueError(message)


def pairs(values):
    result = {}
    seen = set()
    for key, value in values:
        require(key.lower() not in seen, "Duplicate or case-ambiguous JSON property")
        seen.add(key.lower())
        result[key] = value
    return result


def read(path, maximum=MAX_JSON):
    path = Path(path)
    require(path.is_absolute(), "Absolute input path required")
    raw = path.read_bytes()
    require(0 < len(raw) <= maximum, "Bounded nonempty JSON required")
    return raw, json.loads(raw, object_pairs_hook=pairs,
                           parse_constant=lambda value: (_ for _ in ()).throw(ValueError("Nonfinite JSON")))


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def hash_value(value):
    return isinstance(value, str) and re.fullmatch("[a-f0-9]{64}", value) is not None


def ticks(value):
    require(isinstance(value, str), "UTC string required")
    match = re.fullmatch(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(Z|\+00:00)", value)
    require(match is not None, "Exact zero-offset UTC timestamp required")
    seconds = calendar.timegm(dt.datetime.strptime(match[1], "%Y-%m-%dT%H:%M:%S").timetuple())
    return seconds * 10000000 + int((match[2] or "").ljust(7, "0"))


def instant(value):
    seconds, fraction = divmod(value, 10000000)
    return dt.datetime.fromtimestamp(seconds, dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S") + f".{fraction:07d}+00:00"


def calendar_at(reference):
    require(isinstance(reference, dict) and hash_value(reference.get("Sha256")), "Original calendar reference required")
    raw, value = read(reference["Path"], 4 * 1024 * 1024)
    require(len(raw) == reference["Bytes"] and sha(raw) == reference["Sha256"], "Original calendar bytes differ")
    return value["AsOfUtc"]


def derive(original, *, duration_seconds=5, calendar_reader=calendar_at):
    duration_seconds = duration(duration_seconds)
    require(isinstance(original, dict) and "Kind" not in original and original.get("Version") == 1,
            "One original single-session dataset required")
    require("synthetic" not in json.dumps(original).lower(), "Synthetic source cannot be labelled a historical prefix")
    start = ticks(original["BusinessStartUtc"])
    end = start + duration_seconds * 10000000
    require(ticks(original["InitialHistoryStartUtc"]) < start < end <= ticks(original["BusinessExclusiveEndUtc"]),
            "Declared prefix end must remain within original source window")
    require(ticks(calendar_reader(original["EconomicCalendar"])) <= start, "Original base calendar unavailable at start")
    require(original.get("ReplayExecutable") and original.get("MarketArchives"), "Pinned executable and original archives required")
    kept, omitted = [], []
    previous = start
    for reference in original.get("AdditionalEconomicCalendars") or []:
        at = calendar_reader(reference)
        require(ticks(at) > previous, "Original calendar availability order invalid")
        previous = ticks(at)
        if ticks(at) >= end:
            omitted.append({"Reference": copy.deepcopy(reference), "AsOfUtc": at,
                            "Reason": "Original publication is unavailable before this exclusive end; file remains unchanged."})
        else:
            kept.append(copy.deepcopy(reference))
    result = copy.deepcopy(original)
    result["BusinessExclusiveEndUtc"] = instant(end)
    if "AdditionalEconomicCalendars" in original:
        result["AdditionalEconomicCalendars"] = kept
    verify_delta(original, result, omitted, duration_seconds=duration_seconds, calendar_reader=calendar_reader)
    return result, omitted


def verify_delta(original, derived, omitted, *, duration_seconds=5, calendar_reader=calendar_at):
    duration_seconds = duration(duration_seconds)
    require(isinstance(derived, dict) and set(original) == set(derived), "Source fields added or removed")
    for key in original:
        if key not in ("BusinessExclusiveEndUtc", "AdditionalEconomicCalendars"):
            require(original[key] == derived[key], "Immutable source field changed: " + key)
    start = ticks(original["BusinessStartUtc"])
    end = ticks(derived["BusinessExclusiveEndUtc"])
    require(end == start + duration_seconds * 10000000 and end <= ticks(original["BusinessExclusiveEndUtc"]), "Exact declared prefix window required")
    expected_kept, expected_omitted = [], []
    for reference in original.get("AdditionalEconomicCalendars") or []:
        at = calendar_reader(reference)
        if ticks(at) >= end:
            expected_omitted.append({"Reference": reference, "AsOfUtc": at,
                                    "Reason": "Original publication is unavailable before this exclusive end; file remains unchanged."})
        else:
            expected_kept.append(reference)
    require((derived.get("AdditionalEconomicCalendars") or []) == expected_kept and omitted == expected_omitted,
            "Future calendar reference provenance differs")


def verify_provenance(path):
    _, proof = read(path)
    if "RuntimeEngineVariant" in proof:
        import importlib.util
        spec = importlib.util.spec_from_file_location("technical_engine_variant", Path(__file__).with_name("Build-TechnicalReplayEngineVariant.py"))
        variant = importlib.util.module_from_spec(spec); spec.loader.exec_module(variant)
        result = variant.verify_provenance(path)
        seconds = duration(proof.get("DurationSeconds", 5))
        require(ticks(result[1]["BusinessExclusiveEndUtc"]) - ticks(result[1]["BusinessStartUtc"]) == seconds * 10000000,
                "Variant declared duration differs from frozen window")
        return result
    require(proof.get("Version") == 1 and proof.get("Scope") == SCOPE
            and proof.get("SourceEvidenceKind") == "Historical"
            and proof.get("StrategyAcceptanceQualified") is False, "Explicit technical-only historical scope required")
    values = []
    for key in ("OriginalDataset", "DerivedDataset", "StrategyPreset"):
        reference = proof[key]
        require(hash_value(reference.get("Sha256")), "Frozen reference SHA required")
        raw, value = read(reference["Path"])
        require(len(raw) == reference["Bytes"] and sha(raw) == reference["Sha256"], "Frozen provenance bytes differ: " + key)
        values.append(value)
    original, derived, preset = values
    seconds = duration(proof.get("DurationSeconds", 5))
    require(proof.get("CatalogChoiceName", NAME if seconds == 5 else None) == choice_name(seconds), "Declared duration/catalog label differs")
    expected, expected_omitted = derive(original, duration_seconds=seconds)
    require(derived == expected and proof["OmittedFutureCalendarReferences"] == expected_omitted,
            "Derivative is not the exact reviewed transformation")
    verify_delta(original, derived, proof["OmittedFutureCalendarReferences"], duration_seconds=seconds)
    require(proof["BusinessStartUtc"] == derived["BusinessStartUtc"]
            and proof["BusinessExclusiveEndUtc"] == derived["BusinessExclusiveEndUtc"], "Provenance window mismatch")
    return proof, derived, preset


def build(original_path, expected_hash, preset_path, expected_preset_hash, output_directory, *, duration_seconds=5):
    duration_seconds = duration(duration_seconds)
    raw, original = read(original_path)
    preset_raw, _ = read(preset_path)
    require(hash_value(expected_hash) and sha(raw) == expected_hash, "Original dataset hash differs")
    require(hash_value(expected_preset_hash) and sha(preset_raw) == expected_preset_hash, "Frozen preset hash differs")
    derived, omitted = derive(original, duration_seconds=duration_seconds)
    directory = Path(output_directory)
    require(directory.is_absolute() and not directory.exists(), "New absolute review directory required")
    directory.mkdir(parents=True)
    dataset = directory / ("TECHNICAL-five-second-original-es-source.json" if duration_seconds == 5 else "TECHNICAL-one-minute-original-es-source.json")
    data = (json.dumps(derived, indent=2, ensure_ascii=False) + "\n").encode()
    dataset.write_bytes(data)
    reference = lambda path, content: {"Path": str(Path(path).resolve()), "Bytes": len(content), "Sha256": sha(content)}
    proof = {"Version": 1, "DurationSeconds": duration_seconds, "CatalogChoiceName": choice_name(duration_seconds), "Scope": SCOPE, "SourceEvidenceKind": "Historical", "StrategyAcceptanceQualified": False,
             "OriginalDataset": reference(original_path, raw), "DerivedDataset": reference(dataset, data),
             "StrategyPreset": reference(preset_path, preset_raw), "BusinessStartUtc": derived["BusinessStartUtc"],
             "BusinessExclusiveEndUtc": derived["BusinessExclusiveEndUtc"], "OmittedFutureCalendarReferences": omitted,
             "OriginalArchiveBytesRehashedByBuilder": False,
             "Qualification": "Metadata-only derivative. Ordinary strict worker preflight must verify original source bytes, seeds, references, executable quotes and readiness.",
             "ExpectedTrading": "Zero orders outside unchanged strategy windows; not a strategy acceptance fixture.",
             "CatalogActivated": False, "PaidData": False, "LiveOrders": False}
    provenance = directory / "TECHNICAL-prefix-provenance.json"
    provenance.write_text(json.dumps(proof, indent=2) + "\n", encoding="utf-8")
    fragment = [{"Choice": {"Name": choice_name(duration_seconds), "SourceManifestSha256": sha(data), "StrategyPresetSha256": sha(preset_raw),
                            "FirstDate": derived["ValueDate"], "LastDate": derived["ValueDate"]},
                 "SourceManifestPath": str(dataset), "StrategyPresetPath": str(Path(preset_path).resolve())}]
    (directory / "REVIEW-ONLY-catalog-fragment.json").write_text(json.dumps(fragment, indent=2) + "\n", encoding="utf-8")
    verify_provenance(provenance)
    return proof


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("original-manifest", "expected-original-sha256", "strategy-preset", "expected-preset-sha256", "output-directory"):
        p.add_argument("--" + name, required=True)
    p.add_argument("--duration-seconds", type=int, choices=DURATIONS, default=5)
    a = p.parse_args()
    proof = build(a.original_manifest, a.expected_original_sha256, a.strategy_preset, a.expected_preset_sha256, a.output_directory, duration_seconds=a.duration_seconds)
    print(json.dumps({"Scope": proof["Scope"], "Dataset": proof["DerivedDataset"], "CatalogActivated": False}))


if __name__ == "__main__":
    main()
