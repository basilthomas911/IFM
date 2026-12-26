"""Offline preserved-source report. No evaluator, research import, DB or original-path I/O."""
from __future__ import annotations
import argparse
import hashlib
import json
import pathlib
import struct
from decimal import Decimal

MAX_METADATA = 64 * 1024 * 1024
RULES = {"MorningBull": "MorningBull", "MorningBearATR10DD2000": "MorningBear",
         "AfternoonBull": "AfternoonBullFade", "EarlyBearExtension": "AfternoonBearExtension",
         "LateBearExtension": "AfternoonBearExtension"}
REFERENCES = {
    "three": (r"es-daily-three-strategy-implementation\reference\trades.json", ("Bars", "Ticks")),
    "four": (r"es-four-strategy-morning-bear-dd2000-two-raw-years-v1\trades.json", ("ExistingThree", "PlusMorningBear")),
}

def sha(data):
    return hashlib.sha256(data).hexdigest()

def text_json(data):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError("Duplicate JSON property: " + key)
            result[key] = value
        return result
    def invalid(value):
        raise ValueError("Nonfinite JSON: " + value)
    return json.loads(data.decode("utf-8-sig"), parse_float=Decimal, parse_constant=invalid, object_pairs_hook=unique)

def bounded(path, maximum, expected=None):
    with path.open("rb") as stream:
        size = stream.seek(0, 2)
        if size < 1 or size > maximum:
            raise ValueError("Metadata byte bound: " + str(path))
        stream.seek(0)
        result = stream.read(maximum + 1)
    if len(result) != size or len(result) > maximum or expected is not None and sha(result) != expected:
        raise ValueError("File length/hash conflict: " + str(path))
    return result

def pin(item):
    return {key: item[key] for key in ("OriginalPath", "Bytes", "Sha256", "ArchiveBlob")}

class Archive:
    def __init__(self, root, baseline_sha, source_budget):
        if not 1 <= source_budget <= 4 * 1024**3:
            raise ValueError("Finite source byte budget required")
        self.root = root.resolve()
        self.baseline_sha = baseline_sha
        self.baseline = text_json(bounded(self.root / "baseline-index.json", MAX_METADATA, baseline_sha))
        if self.baseline["Schema"] != "IFM.LegacyResearch.BaselineIndex.v1":
            raise ValueError("Unsupported baseline")
        pins = self.baseline["Files"]
        if len(pins) > 128 or len({x["Path"] for x in pins}) != len(pins):
            raise ValueError("Baseline pin roster")
        self.metadata = {}
        for row in pins:
            name = row["Path"]
            if pathlib.PurePosixPath(name).name != name or "\\" in name:
                raise ValueError("Unsafe baseline metadata path")
            data = bounded(self.root / name, MAX_METADATA, row["Sha256"])
            if len(data) != row["Bytes"]:
                raise ValueError("Baseline declared length conflict")
            if name.endswith(".json"):
                self.metadata[name] = text_json(data)
        manifest = self.metadata["archive-manifest.json"]
        if manifest["Schema"] != "IFM.LegacyResearch.VerifiedArchive.v1" or len(manifest["ArchiveFiles"]) > 100_000:
            raise ValueError("Unsupported archive roster")
        self.entries = {}
        for item in manifest["ArchiveFiles"]:
            digest = item["Sha256"]
            if len(digest) != 64 or any(c not in "0123456789abcdef" for c in digest) or item["ArchiveBlob"] != f"blobs/{digest[:2]}/{digest}" or item["CopySha256"] != digest or not item["OriginalStableDuringCopy"] or not item["DeclaredExpectedHashMatches"]:
                raise ValueError("Invalid preserved blob receipt")
            key = item["OriginalPath"].replace("/", "\\").casefold()
            if key in self.entries or item["Bytes"] < 0:
                raise ValueError("Duplicate/invalid original identity")
            self.entries[key] = item
        self.remaining, self.verified = source_budget, {}

    def reference(self, original):
        return self.entries[original.replace("/", "\\").casefold()]

    def suffix(self, suffix):
        found = [x for key, x in self.entries.items() if key.endswith("\\" + suffix.casefold())]
        if len(found) != 1:
            raise ValueError("Exact unique archived suffix required: " + suffix)
        return found[0]

    def verify(self, item):
        digest, path = item["Sha256"], self.root / item["ArchiveBlob"]
        if digest not in self.verified:
            if item["Bytes"] > self.remaining:
                raise ValueError("Declared source byte budget exceeded")
            h = hashlib.sha256()
            with path.open("rb") as stream:
                size = stream.seek(0, 2)
                if size != item["Bytes"]:
                    raise ValueError("Archived source length conflict")
                stream.seek(0)
                for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                    h.update(chunk)
            if h.hexdigest() != digest:
                raise ValueError("Archived source hash conflict")
            self.remaining -= size
            self.verified[digest] = pin(item)
        return path

    def json(self, item):
        return text_json(bounded(self.verify(item), MAX_METADATA, item["Sha256"]))

def raw12_checks(path, item, trade):
    if item["Bytes"] % 12:
        raise ValueError("Raw12 partial record")
    checks = []
    with path.open("rb") as stream:
        if stream.seek(0, 2) != item["Bytes"]:
            raise ValueError("Raw12 source length changed")
        stream.seek(0)
        if hashlib.file_digest(stream, "sha256").hexdigest() != item["Sha256"]:
            raise ValueError("Raw12 held source hash conflict")
        for field in ("DC", "Signal", "Entry", "Exit"):
            row, expected_ns = trade[field + "Row"], trade[field + "Ns"]
            if not isinstance(row, int) or row < 1 or row > item["Bytes"] // 12:
                raise ValueError("Raw12 original ordinal out of range")
            stream.seek((row - 1) * 12)
            ns, quarter = struct.unpack("<qi", stream.read(12))
            price = Decimal(quarter) / 4
            expected_price = trade.get(field + "Price") if field in ("Entry", "Exit") else None
            checks.append({"Field": field, "OriginalRow": row, "ExpectedNs": expected_ns, "ActualNs": ns,
                           "ExpectedPrice": None if expected_price is None else str(expected_price), "ActualPrice": str(price),
                           "Exact": ns == expected_ns and (expected_price is None or price == expected_price)})
        stream.seek(0)
        if hashlib.file_digest(stream, "sha256").hexdigest() != item["Sha256"]:
            raise ValueError("Raw12 source changed during observation")
    return checks

def source_plans(coverage, trade):
    plans = [p for p in coverage["Plans"] if p["Mode"] == "Ticks" and p["Raw"] and p["Daily"] and
             p["Contract"] == trade["Contract"] and p["FirstDate"] <= trade["Date"] <= p["LastDate"] and trade["Date"] not in p["ExcludedCalendarDates"]]
    if len(plans) != 1:
        raise ValueError("Exact unique original raw plan required; no nearest-time/range fallback")
    return plans[0]

def statistics(rows):
    output = []
    for rule in sorted({r["Rule"] for r in rows}):
        selected = [r for r in rows if r["Rule"] == rule]
        output.append({"OriginalRule": rule, "Count": len(selected),
                       **{key: str(sum((Decimal(r[key]) for r in selected), Decimal(0))) for key in ("Gross", "Costs", "Net")},
                       "OriginalPerTradeCosts": [str(c) for c in sorted({Decimal(r["Costs"]) for r in selected})],
                       "Classification": "SavedOriginalResearchStatistics_NotNewParity_NotFinancialReceipts"})
    return output

def build(archive):
    coverage = archive.metadata["coverage-register.json"]
    counts = archive.metadata["saved-reference-counts.json"]["Counts"]
    references, corpora = [], {}
    for name, (suffix, datasets) in REFERENCES.items():
        item, document = archive.suffix(suffix), None
        document = archive.json(item)
        for dataset in datasets:
            rows = document[dataset]
            if not isinstance(rows, list) or len(rows) > 100_000 or len(rows) != counts[suffix.replace("\\", "/")][dataset]:
                raise ValueError("Saved reference array/count conflict")
            references.append({"Reference": pin(item), "Dataset": dataset, "Mode": "Bars" if dataset == "Bars" else "Ticks",
                               "OriginalCount": len(rows), "ByOriginalRule": statistics(rows)})
        corpora[name] = (item, document)
    calibration = []
    for item in archive.entries.values():
        if item["OriginalPath"].lower().endswith(("calibration-path-proof.json", "initial-calibration-coverage.json", "calibration-thresholds.json")):
            archive.verify(item)
            calibration.append({**pin(item), "Disposition": "PreservedOriginalCalibrationEvidence_NotNewTrainingOrParameterPublication"})
    expected, drafts = [], []
    reference_item, four = corpora["four"]
    for rule, target in RULES.items():
        rows = [r for r in four["PlusMorningBear"] if r["Rule"] == rule]
        if not rows:
            raise ValueError("Saved original rule absent: " + rule)
        trade = min(rows, key=lambda r: (r["Date"], r["Contract"], r["SignalRow"], r["OfferID"]))
        plan = source_plans(coverage, trade)
        source = archive.reference(plan["PreparedPath"])
        if plan["DeclaredInputSha256"] != source["Sha256"]:
            raise ValueError("Original plan source declaration conflict")
        checks = raw12_checks(archive.verify(source), source, trade)
        warmup_path = plan["WarmupPaths"].get(trade["Date"])
        warmup = archive.reference(warmup_path) if warmup_path is not None else None
        if warmup is not None:
            if plan["DeclaredWarmupSha256"] != warmup["Sha256"]:
                raise ValueError("Warmup source declaration conflict")
            archive.verify(warmup)
        case_id = "SP15.SourceDraft." + rule + "." + trade["Date"]
        expected.append({"CaseId": case_id, "SavedReference": pin(reference_item), "Dataset": "PlusMorningBear",
                         "OriginalRecord": trade, "SourceTupleChecks": checks,
                         "SourceTupleVerdict": "ExactSourceTupleOnly" if all(c["Exact"] for c in checks) else "UnexplainedSourceMismatch",
                         "WorkflowParity": "NotQualifiedForScope", "FinancialParity": "NotQualifiedForScope"})
        drafts.append({"CaseId": case_id, "RuntimeConsumable": False, "Profile": "SnapshotWorkflowResearchComparison",
                       "Mode": "Ticks", "Target": target, "OriginalRuleScope": rule,
                       "Contract": trade["Contract"], "Session": trade["Date"], "OriginalPlanKey": plan["Key"],
                       "Source": pin(source), "Warmup": None if warmup is None else pin(warmup),
                       "NativeOpportunityMapping": "NotQualified: exact causal source/native DC+signal ordinal proof required",
                       "RequiredInputOwners": ["HistoricalNativeSnapshotAdapter: full original prefix and explicit availability model",
                         "Guard/H2 owner: original eligible-session/calendar/month lineage and completed causal history",
                         "HistoricalProducerManifest: pinned algorithm, independent field origins and sealed four-target groups",
                         "Owning profile: pinned published C# configuration/catalog/funding/construction/capability recipe",
                         "Declared quote/feed/calendar model or authentic observations; never Ready inferred from saved trades",
                         "CaseSnapshotWorker: admitted package/effect/clock/private audit ownership after SP10/SP11b",
                         "HistoricalAuditedAssertions: expectations only AFTER actual persisted source-owned readback"],
                       "ExplicitAbsences": ["Original observed native ITI publication/event/log identity and physical knowledge receipts",
                         "Historical observed bid/ask/depth/feed-health and calendar download receipts",
                         "Actual historical financial authority, grant, broker submissions and fills"],
                       "Handoff": "Nonexecuting decision-only; no financial permission supplied"})
    return {"Schema": "IFM.SP15.PreservedResearchSourceReport.v1", "BaselineIndexSha256": archive.baseline_sha,
            "ArchiveManifestSha256": next(p["Sha256"] for p in archive.baseline["Files"] if p["Path"] == "archive-manifest.json"),
            "ResearchExecuted": False, "StrategyExecuted": False,
            "OriginalReferencesRegenerated": False, "WorkflowParity": "NotQualifiedForScope", "FinancialParity": "NotQualifiedForScope",
            "Coverage": {"PlanCount": len(coverage["Plans"]), "ModeCounts": coverage["ModeCounts"], "RawAndBarsCombined": False},
            "SavedReferences": references, "CalibrationEvidence": calibration, "VerifiedBlobs": list(archive.verified.values()),
            "SelectedSourceTupleChecks": expected, "DraftResearchSourceBindings": drafts}

def write_report(report, output):
    output.mkdir(parents=True, exist_ok=False)
    # Exact Decimal strings are diagnostic saved-reference fields, never new runtime inputs.
    data = json.dumps(report, ensure_ascii=False, indent=2, default=str).encode()
    (output / "report.json").write_bytes(data)
    return {"Path": str((output / "report.json").resolve()), "Bytes": len(data), "Sha256": sha(data)}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive-root", required=True, type=pathlib.Path)
    parser.add_argument("--baseline-sha256", required=True)
    parser.add_argument("--output-root", required=True, type=pathlib.Path)
    parser.add_argument("--source-byte-budget", type=int, default=536_870_912)
    args = parser.parse_args()
    report = build(Archive(args.archive_root, args.baseline_sha256, args.source_byte_budget))
    print(json.dumps(write_report(report, args.output_root)))
    return 2 if any(x["SourceTupleVerdict"] != "ExactSourceTupleOnly" for x in report["SelectedSourceTupleChecks"]) else 0

if __name__ == "__main__":
    raise SystemExit(main())
