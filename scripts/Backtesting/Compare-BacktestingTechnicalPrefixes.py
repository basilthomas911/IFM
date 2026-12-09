"""Read-only comparison of completed zero-trade technical measurements.
Never starts a run or modifies strategy acceptance comparators.
"""
import argparse
import copy
from decimal import Decimal
import importlib.util
import json
from pathlib import Path


def load_module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec); spec.loader.exec_module(value)
    return value


collector = load_module("technical_comparison_collector", "Measure-BacktestingTechnicalPrefix.py")
prefix = collector.prefix
require = prefix.require


def packages(report):
    result = {}
    for item in report["RuntimePackages"]:
        role = item["Role"]
        require(role not in result and prefix.hash_value(item.get("Sha256"))
                and type(item.get("Bytes")) is int and item["Bytes"] > 0, "Duplicate or invalid package identity")
        result[role] = item
    require("NativeReplayExecutable" in result and "UiExecutable" in result and "WorkerExecutable" in result,
            "Actual native, worker and UI packages required")
    require(any(key.startswith("Worker/") and key.endswith(".dll") for key in result)
            and any(key.startswith("Host/") and key.endswith(".dll") for key in result), "Managed package inventories required")
    return result


def validate(report, *, provenance_reader=prefix.verify_provenance):
    require(report.get("Version") == 1 and report.get("Result") == "Measured"
            and report.get("TerminalPackagesVerified") is True and report.get("IdempotentStartRetry") is True
            and report.get("PaidData") is False and report.get("LiveOrders") is False,
            "Actual completed technical measurement required")
    proof, dataset, preset = provenance_reader(report["ProvenancePath"])
    output = report["OriginalControllerOutput"]
    checked = collector.validate_terminal(output, report["Accepted"], report["Input"], proof,
        report["RuntimePackagesBefore"], report["RuntimePackages"], report["ZeroOrderAudit"], preset)
    for key in ("Scope", "SourceEvidenceKind", "StrategyAcceptanceQualified", "P4P7TradingAcceptance",
                "Performance", "Replay", "Financial", "Subscriptions", "ZeroOrderAudit"):
        require(report.get(key) == checked.get(key), "Saved report differs from actual terminal evidence: " + key)
    terminal = collector.lower(report["OriginalControllerTerminalStatus"])
    require(terminal.get("worker") is None and terminal.get("activerun") is None
            and terminal.get("currentrun", {}).get("runid") == report["Accepted"]["runid"], "Actual joined controller required")
    inventory = packages(report)
    engine = dataset["ReplayExecutable"]
    require({k: inventory["NativeReplayExecutable"][k] for k in ("Path", "Bytes", "Sha256")} == engine,
            "Native package differs from frozen source")
    return proof, dataset, preset, inventory


def compare(baseline, candidate, baseline_engine_sha256, candidate_engine_sha256, *,
            provenance_reader=prefix.verify_provenance, native_parity=None):
    require(prefix.hash_value(baseline_engine_sha256) and prefix.hash_value(candidate_engine_sha256)
            and baseline_engine_sha256 != candidate_engine_sha256, "Explicit distinct allowed engine hashes required")
    left = validate(baseline, provenance_reader=provenance_reader)
    right = validate(candidate, provenance_reader=provenance_reader)
    for report, frozen, expected in ((baseline, left, baseline_engine_sha256), (candidate, right, candidate_engine_sha256)):
        require(frozen[1]["ReplayExecutable"]["Sha256"] == expected, "Unexpected native engine change")
        require(report["Input"]["SourceManifestSha256"] == frozen[0]["DerivedDataset"]["Sha256"], "Source input hash differs")
    require(baseline["Accepted"]["runid"] != candidate["Accepted"]["runid"], "Two distinct actual runs required")
    for index in (1,):
        a, b = copy.deepcopy(left[index]), copy.deepcopy(right[index])
        del a["ReplayExecutable"]; del b["ReplayExecutable"]
        require(a == b, "Input data, mappings, seeds, calendar or logical range changed")
    # verify_provenance individually binds each derived source to its original;
    # compare those original JSON documents too, allowing exactly the engine ref.
    for label in ("OriginalDataset",):
        _, a = prefix.read(left[0][label]["Path"]); _, b = prefix.read(right[0][label]["Path"])
        a = copy.deepcopy(a); b = copy.deepcopy(b); del a["ReplayExecutable"]; del b["ReplayExecutable"]
        require(a == b, "Original source changed beyond explicit engine reference")
    require(left[2] == right[2] and left[0]["StrategyPreset"]["Sha256"] == right[0]["StrategyPreset"]["Sha256"], "Frozen preset changed")
    a, b = copy.deepcopy(baseline["Input"]), copy.deepcopy(candidate["Input"])
    for item in (a, b):
        del item["OperationId"]; del item["SourceManifestSha256"]
    require(a == b, "Capital, dates or preset input changed")
    managed_left = {key: value for key, value in left[3].items() if key != "NativeReplayExecutable"}
    managed_right = {key: value for key, value in right[3].items() if key != "NativeReplayExecutable"}
    require(managed_left == managed_right, "Managed/UI package inventory changed")
    require(baseline["Replay"] == candidate["Replay"], "Input/timer counts or final logical clock changed")
    # Financial revisions and run-scoped hashes legitimately differ; all actual
    # trading amounts/counts and one-grant assertions were independently checked.
    native = {"Status": "NoCoverage", "Reason": "Collector reports do not contain native business output hashes."}
    for key in ("NativeBusinessOutputs",):
        if key in baseline or key in candidate:
            require(key in baseline and key in candidate and isinstance(baseline[key], dict)
                    and baseline[key] == candidate[key], "Available native business outputs differ")
            outputs = baseline[key]
            require(outputs.get("Version") == 1
                    and outputs.get("InputFrames") == collector.lower(baseline["Replay"])["inputframes"]
                    and type(outputs.get("NativeTrades")) is int and outputs["NativeTrades"] >= 0
                    and all(prefix.hash_value(outputs.get(field)) for field in ("RawFrameSha256", "NativePublicationSha256")),
                    "Explicit native output count/digest schema required")
            native = {"Status": "EqualReportedOutputs", "Outputs": baseline[key]}
    if native_parity is not None:
        require(native_parity.get("Scope") == "ActualOriginalBoundedDecoderAndNativeParity_NotFullActorOrFinancialAcceptance"
                and native_parity.get("OriginalEngine", {}).get("Sha256") == baseline_engine_sha256
                and native_parity.get("CandidateEngine", {}).get("Sha256") == candidate_engine_sha256,
                "Independent native parity engine scope differs")
        for key in ("InitialHistoryStartUtc", "InitializationPublicationStartUtc", "BusinessStartUtc", "BusinessExclusiveEndUtc"):
            require(native_parity.get(key) == left[1].get(key) or
                    prefix.ticks(native_parity.get(key)) == prefix.ticks(left[1].get(key)), "Native parity range differs")
        archive = native_parity.get("SourceArchive") or {}
        def same_archive(actual):
            return all(archive.get(k) == actual.get(k) for k in ("Path", "Bytes", "Sha256", "SourceId", "NativeSource")) and all(
                prefix.ticks(archive.get(k)) == prefix.ticks(actual.get(k)) for k in ("CoverageStartUtc", "CoverageExclusiveEndUtc"))
        require(any(same_archive(actual) for actual in left[1]["MarketArchives"])
                and native_parity.get("BusinessFrames") == collector.lower(baseline["Replay"])["inputframes"]
                and all(prefix.hash_value(native_parity.get(k)) for k in ("RawFrameSha256", "BusinessRawFrameSha256", "BusinessNativePublicationSha256"))
                and type(native_parity.get("BusinessNativeTrades")) is int and native_parity["BusinessNativeTrades"] >= 0,
                "Native parity source/count/digest evidence differs")
        native = {"Status": "IndependentComponentParity", "Evidence": native_parity,
                  "FullActorIndicatorParityQualified": False}
    metrics = {}
    for key in ("replaywallmilliseconds", "processcpumilliseconds", "managedallocatedbytes", "throughreconciliationandarchivewallmilliseconds"):
        a = Decimal(str(collector.lower(baseline["Performance"])[key])); b = Decimal(str(collector.lower(candidate["Performance"])[key]))
        metrics[key] = {"Baseline": float(a), "Candidate": float(b), "ChangePercent": float((b-a)*100/a) if a else None}
    return {"Version": 1, "Scope": "TechnicalZeroTradingSinglePairComparison_NotStrategyAcceptance",
            "Result": "Comparable", "StrategyAcceptanceQualified": False, "P4P7TradingAcceptance": False,
            "BaselineRunId": baseline["Accepted"]["runid"], "CandidateRunId": candidate["Accepted"]["runid"],
            "AllowedEngineChange": {"BaselineSha256": baseline_engine_sha256, "CandidateSha256": candidate_engine_sha256},
            "ManagedAndUiPackagesEqual": True, "InputDataSeedsRangePresetCapitalEqual": True,
            "FinancialAndSubscriptionsStrictZero": True, "IndependentZeroOrderAuditsVerified": True,
            "NativeBusinessParity": native, "Metrics": metrics,
            "Limitations": ["One technical zero-trade pair; no replicated statistical performance claim.",
                "Includes managed concurrent observer; separate native/UI/controller costs are not included in worker CPU/allocation.",
                "No historical strategy roundtrip, profitability, full-session throughput or P9 completion claim.",
                "Native component parity does not prove full actor indicator output parity."],
            "LifecycleActions": False, "PaidData": False, "LiveOrders": False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("baseline", "candidate", "baseline-engine-sha256", "candidate-engine-sha256", "report"):
        parser.add_argument("--" + name, required=True)
    parser.add_argument("--native-parity-report")
    args = parser.parse_args()
    _, left = prefix.read(args.baseline); _, right = prefix.read(args.candidate)
    native = prefix.read(args.native_parity_report)[1] if args.native_parity_report else None
    result = compare(left, right, args.baseline_engine_sha256, args.candidate_engine_sha256, native_parity=native)
    with Path(args.report).open("x", encoding="utf-8") as stream: json.dump(result, stream, indent=2)
    print(json.dumps({"Result": result["Result"], "Scope": result["Scope"], "StrategyAcceptanceQualified": False}))


if __name__ == "__main__": main()
