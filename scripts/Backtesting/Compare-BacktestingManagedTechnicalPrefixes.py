"""File-only, predeclared same-native managed-backend technical comparison.

Distinct from Compare-BacktestingTechnicalPrefixes.py, whose distinct-native
contract remains unchanged. Never starts, stops, queries or repairs a runtime.
"""
import argparse
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path


def module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    result = importlib.util.module_from_spec(spec); spec.loader.exec_module(result); return result


existing = module("managed_technical_existing", "Compare-BacktestingTechnicalPrefixes.py")
collector, prefix, require = existing.collector, existing.prefix, existing.require
SOURCE = "653ea130c0d0f29eadd97642b8eced00cc46e28f6c367fb5a1e18b9b6370d408"
PRESET = "86d5a6672f728f917e9e6bddb47f6a2797abaf00fae1f0d08b9ada13051a6ab1"
NATIVE = "90ec31dc94ad24e7ee3e78bb2d2482c9257dcc78618366157a98396db0575711"
LIBRARY = "f0459317a158125d5e0006c956201a2ca5089293590ad38cde70933dc5aa5d5b"
UI = "33c5ff69694bbd1b1e01d5b7a128be5965dbb39c4989578c0e43853c29110cdd"
SCOPE = "BackendPerformanceOnly_SameNativeSourcePreset_ZeroOrderTechnicalPrefix_NotTradingAcceptance"
REQUIRED_ZEROS = ("missingdispositions", "unresolveddispositions", "faileddispositions", "identitymismatches",
    "routingmismatches", "unpublishedoutbox", "unavailableprojectors", "undecodablesources")


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "Duplicate JSON key: " + key); result[key] = value
    return result


def read_file(path, maximum=8 * 1024 * 1024):
    path = Path(path)
    with path.open("rb") as stream: raw = stream.read(maximum + 1)
    require(len(raw) <= maximum, "Original evidence read bound exceeded")
    value = json.loads(raw, object_pairs_hook=unique_object,
        parse_constant=lambda _: (_ for _ in ()).throw(ValueError("Nonfinite JSON value")))
    return raw, value


def pinned(path):
    raw, value = read_file(path)
    return {"Path": str(Path(path).resolve()), "Bytes": len(raw), "Sha256": hashlib.sha256(raw).hexdigest()}, value


def number(value, label):
    require(type(value) in (int, float, Decimal), "Numeric value required: " + label)
    result = Decimal(str(value)); require(result.is_finite() and result >= 0, "Invalid numeric value: " + label)
    return result


def managed_role(role):
    return role == "WorkerExecutable" or (isinstance(role, str)
        and role.startswith(("Worker/TomasAI.IFM.", "Host/TomasAI.IFM."))
        and role.count("/") == 1 and "\\" not in role and role.endswith((".dll", ".pdb")))


def validate_protocol(protocol):
    require(type(protocol.get("Version")) is int and protocol["Version"] == 2 and protocol.get("Scope") == SCOPE,
        "Reviewed v2 managed-backend comparison protocol required")
    for key, value in {"SourceManifestSha256": SOURCE, "StrategyPresetSha256": PRESET,
        "NativeExecutableSha256": NATIVE, "NativeLibrarySha256": LIBRARY, "UiExecutableSha256": UI,
        "ExpectedInputFrames": 2040, "ExpectedTimerFrames": 240, "StartDate": "2026-11-04",
        "EndDateInclusive": "2026-11-04"}.items():
        require(type(protocol.get(key)) is type(value) and protocol[key] == value, "Predeclared value differs: " + key)
    require(number(protocol.get("InitialCapitalUsd"), "capital") == 50000
        and prefix.ticks(protocol.get("ExpectedBusinessStartUtc")) == prefix.ticks("2026-11-03T23:05:02.5246056Z")
        and prefix.ticks(protocol.get("ExpectedEndUtc")) == prefix.ticks("2026-11-03T23:06:02.5246056Z"), "Predeclared window/capital differs")
    for field in ("TradingAcceptance", "FullDayAcceptance", "FourTimesTargetQualified", "SourceDataOrStrategyChangesAllowed", "PaidData", "LiveOrders"):
        require(protocol.get(field) is False, "Protocol cannot grant acceptance or source changes: " + field)
    require(protocol.get("RequireAllThreeReconciliations") is True, "All three reconciliation guards required")
    identities = protocol.get("BaselinePackageIdentities")
    require(isinstance(identities, dict) and identities and "UiExecutable" in identities
        and "WorkerExecutable" in identities, "Pinned baseline package identities required")
    allowed = protocol.get("AllowedManagedRoles")
    require(isinstance(allowed, list) and len(set(allowed)) == len(allowed)
        and all(managed_role(role) for role in allowed) and set(allowed) == set(identities) - {"UiExecutable"},
        "Only explicitly declared managed roles may change")
    for identity in identities.values():
        require(type(identity.get("Bytes")) is int and identity["Bytes"] > 0
            and prefix.hash_value(identity.get("Sha256")), "Invalid pinned baseline package")
    require(identities["UiExecutable"]["Sha256"] == UI, "Pinned UI must be UI-I")


def validate_required(output):
    required = collector.lower(output)["results"].get("requiredprojections") or {}
    require(type(required.get("version")) is int and required["version"] == 1
        and required.get("reconciled") is True and required.get("differences") == [], "Required-source reconciliation failed/missing")
    for key in REQUIRED_ZEROS:
        require(type(required.get(key)) is int and required[key] == 0, "Required-source issue/missing count: " + key)
    for key in ("sourcefence", "sourcesinspected", "requiredsources", "completed", "alreadycompleted", "superseded"):
        require(type(required.get(key)) is int and required[key] >= 0, "Required-source count invalid: " + key)
    require(required["sourcefence"] >= required["sourcesinspected"] >= required["requiredsources"] > 0
        and required["completed"] + required["alreadycompleted"] + required["superseded"] == required["requiredsources"]
        and prefix.hash_value(required.get("contractplansha256")), "Incomplete required-source terminal proof")
    return required


def validate(report, protocol, *, provenance_reader=prefix.verify_provenance):
    validate_protocol(protocol)
    require(type(report.get("Version")) is int, "Report version must not be boolean")
    performance = collector.lower(report.get("Performance") or {})
    for key in ("replaywallmilliseconds", "processcpumilliseconds", "managedallocatedbytes", "throughreconciliationandarchivewallmilliseconds"):
        number(performance.get(key), key)
    proof, dataset, preset, packages = existing.validate(report, provenance_reader=provenance_reader)
    accepted = report["Accepted"]
    require(type(accepted.get("generation")) is int and accepted["generation"] > 0
        and collector.guid(accepted.get("runid")) is True, "Actual run/generation required")
    require(report["Input"]["SourceManifestSha256"] == SOURCE and report["Input"]["StrategyPresetSha256"] == PRESET
        and number(report["Input"]["InitialCapitalUsd"], "capital") == 50000
        and report["Input"]["StartDate"] == report["Input"]["EndDateInclusive"] == "2026-11-04", "Exact source/preset/date/capital differs")
    require(proof["DerivedDataset"]["Sha256"] == SOURCE and proof["StrategyPreset"]["Sha256"] == PRESET
        and prefix.ticks(dataset["BusinessStartUtc"]) == prefix.ticks(protocol["ExpectedBusinessStartUtc"])
        and prefix.ticks(dataset["BusinessExclusiveEndUtc"]) == prefix.ticks(protocol["ExpectedEndUtc"]), "Frozen provenance/window differs")
    require(dataset["ReplayExecutable"]["Sha256"] == NATIVE and dataset["NativeLibrary"]["Sha256"] == LIBRARY
        and packages["UiExecutable"]["Sha256"] == UI, "Native/library/UI cohort changed")
    replay = collector.lower(report["Replay"])
    require(type(replay["inputframes"]) is int and replay["inputframes"] == 2040
        and type(replay["timerframes"]) is int and replay["timerframes"] == 240
        and prefix.ticks(replay["endedatutc"]) == prefix.ticks(protocol["ExpectedEndUtc"]), "Exact raw/timer/end counts differ")
    output = collector.lower(report["OriginalControllerOutput"])
    require("worker" in output and output["worker"] is None and output.get("failure") is None
        and output.get("failureunavailable") is None and output.get("completionunavailable") is None, "Original output is not joined/qualified")
    terminal = collector.lower(report["OriginalControllerTerminalStatus"])
    current = terminal.get("currentrun") or {}
    for key in ("runid", "generation", "operationid", "requestsha256", "targetregistrysha256"):
        require(current.get(key) == report["Accepted"].get(key), "Joined current-run identity differs: " + key)
    require(current.get("stage") == "Completed" and current.get("isterminal") is True
        and terminal.get("workerdiscoveryerror") is None, "Original terminal is not a qualified joined run")
    required = validate_required(report["OriginalControllerOutput"])
    financial = collector.lower(report["Financial"])
    require(number(financial.get("unrealizedpnlusd"), "unrealized PnL") == 0
        and financial["capitalaudit"].get("differences") == [], "Actual zero financial audit differs")
    zero = report["ZeroOrderAudit"]
    require(type(zero.get("Version")) is int and zero["Version"] == 1
        and zero.get("ReadOnly") is True and zero.get("DatabaseWrites") is False and zero.get("ActorQueries") is False
        and zero.get("SnapshotIsolation") == "RepeatableRead", "Actual read-only zero-order audit required")
    require(set(zero["Counts"]) == collector.ZERO_COUNTS
        and all(type(v) is int and v == 0 for v in zero["Counts"].values()), "Exact original nine zero counts required")
    require(all(type(zero.get(k)) is int and zero[k] > 0 for k in ("PortfolioId", "FundId")), "Actual financial audit owners required")
    for field in ("EmulatorOrderCount", "EmulatorPositionCount", "EmulatorObservationCount"):
        require(type(zero.get(field)) is int and zero[field] == 0, "Nonzero/missing emulator count: " + field)
    require(prefix.hash_value(zero.get("EmulatorFileBytesSha256"))
        and zero.get("StartOperationId") == report["Accepted"]["operationid"]
        and zero.get("ReplayOperationId") == output["completion"]["operationid"], "Zero-order audit phase/hash differs")
    return proof, dataset, preset, packages, required


def owner_meters(report, override=None, *, reader=read_file):
    value = collector.lower(report["OriginalControllerOutput"])["results"]["performance"].get("ownermetertimings")
    if value is None:
        require(override is None, "Cannot attach measurements absent from original completion")
        return {"Availability": "NoCoverage", "Reason": "Original completion contains no owner-meter descriptor."}
    descriptor = collector.lower(value)
    require(descriptor.get("availability") in ("Ready", "Unavailable"), "Explicit owner-meter availability required")
    if descriptor["availability"] == "Unavailable":
        require(descriptor.get("path") is None and descriptor.get("sha256") is None, "Unavailable owner descriptor is inconsistent")
        require(override is None, "Cannot replace original unavailable diagnostics")
        return {"Availability": "Unavailable", "OriginalDescriptor": value}
    require(isinstance(descriptor.get("path"), str) and Path(descriptor["path"]).is_absolute()
        and prefix.hash_value(descriptor.get("sha256")), "Invalid owner-meter descriptor path/hash")
    path = override or descriptor["path"]
    try: raw, artifact = reader(path, 1024 * 1024)
    except FileNotFoundError:
        return {"Availability": "Unavailable", "OriginalDescriptor": value, "Reason": "Original or retained file is unavailable."}
    require(hashlib.sha256(raw).hexdigest() == descriptor["sha256"], "Owner-meter original bytes differ")
    artifact = collector.lower(artifact); scope = artifact.get("scope") or {}; accepted = report["Accepted"]
    for key in ("runid", "generation", "requestsha256", "targetregistrysha256"):
        require(scope.get(key) == accepted[key], "Owner-meter scope differs: " + key)
    require(scope.get("sourcemanifestsha256") == SOURCE and scope.get("strategypresetsha256") == PRESET
        and artifact.get("excludesstartupandwarmup") is True
        and artifact.get("measurementsareoverlappingnotadditive") is True, "Owner-meter phase/input differs")
    timings = artifact.get("timings") or {}; measurements = timings.get("measurements")
    require(type(timings.get("version")) is int and timings["version"] == 1 and timings.get("physicaldiagnosticsonly") is True
        and type(timings.get("droppedmeasurements")) is int and timings["droppedmeasurements"] >= 0
        and isinstance(measurements, list) and len(measurements) <= 128, "Bounded owner-meter schema required")
    for row in measurements:
        require(all(isinstance(row.get(k), str) and len(row[k]) <= limit for k, limit in [("instrument", 256), ("unit", 64), ("tags", 4096)])
            and type(row.get("count")) is int and row["count"] > 0, "Owner-meter row schema differs")
        require(number(row.get("maximum"), "maximum") <= number(row.get("total"), "total"), "Owner-meter totals invalid")
    availability = "Partial" if timings["droppedmeasurements"] else "Ready" if measurements else "NoCoverage"
    return {"Availability": availability,
        "OriginalDescriptor": value, "EvidencePath": str(path), "Sha256": descriptor["sha256"],
        "DroppedMeasurements": timings["droppedmeasurements"], "MeasurementsAreOverlappingNotAdditive": True,
        "ListenerFailureCountersAreProcessLifetime": artifact.get("listenerfailurecountersareprocesslifetime"), "Measurements": measurements}


def compare(baseline, candidate, protocol, *, provenance_reader=prefix.verify_provenance,
            baseline_owner=None, candidate_owner=None, owner_reader=read_file):
    left = validate(baseline, protocol, provenance_reader=provenance_reader)
    right = validate(candidate, protocol, provenance_reader=provenance_reader)
    require(baseline["Accepted"]["runid"] != candidate["Accepted"]["runid"], "Distinct fresh actual runs required")
    require(baseline["Accepted"]["targetregistrysha256"] != candidate["Accepted"]["targetregistrysha256"],
        "Distinct run-owned target registries required")
    require(left[1] == right[1] and left[2] == right[2], "Source/data/native/history/definitions/calendar/preset changed")
    require(left[0]["OriginalDataset"] == right[0]["OriginalDataset"]
        and left[0]["DerivedDataset"] == right[0]["DerivedDataset"]
        and left[0]["StrategyPreset"] == right[0]["StrategyPreset"], "Provenance dependency identities changed")
    a, b = dict(baseline["Input"]), dict(candidate["Input"])
    del a["OperationId"]; del b["OperationId"]
    require(a == b, "Input changed beyond the distinct start operation")
    require(baseline["Replay"] == candidate["Replay"], "Replay record/timer/end facts differ")
    require(left[4] == right[4], "Original required-source disposition/count/plan facts differ")
    require(all(baseline["ZeroOrderAudit"][k] == candidate["ZeroOrderAudit"][k] for k in ("PortfolioId", "FundId")),
        "Actual financial audit owner changed")
    require(collector.lower(baseline["OriginalControllerOutput"])["results"]["quoteprojection"]
        == collector.lower(candidate["OriginalControllerOutput"])["results"]["quoteprojection"], "Quote projection semantics changed")
    require(set(left[3]) == set(right[3]), "Runtime package role set changed")
    expected = protocol["BaselinePackageIdentities"]
    require(set(left[3]) == set(expected) | {"NativeReplayExecutable"}, "Baseline role set differs from qualified v7")
    changes = []
    for role, original in left[3].items():
        current = right[3][role]
        require(original["Path"] == current["Path"], "Package path changed: " + role)
        if role != "NativeReplayExecutable":
            require({k: original[k] for k in ("Bytes", "Sha256")} == expected[role], "Baseline package differs from qualified v7: " + role)
        if role not in protocol["AllowedManagedRoles"]:
            require(original == current, "Immutable native/UI package changed: " + role)
        elif original != current:
            changes.append({"Role": role, "Baseline": original, "Candidate": current})
    require(changes, "An actual declared managed-backend change is required")
    metrics = {}
    for key in ("replaywallmilliseconds", "processcpumilliseconds", "managedallocatedbytes", "throughreconciliationandarchivewallmilliseconds"):
        a = number(collector.lower(baseline["Performance"])[key], key)
        b = number(collector.lower(candidate["Performance"])[key], key)
        metrics[key] = {"Baseline": float(a), "Candidate": float(b), "Delta": float(b-a),
            "ChangePercent": float((b-a)*100/a) if a else None,
            "ObservedBaselineOverCandidateRatio": float(a/b) if b else None}
    return {"Version": 1, "Result": "Comparable", "Scope": SCOPE,
        "BaselineRun": baseline["Accepted"], "CandidateRun": candidate["Accepted"],
        "AllowedManagedPackageChanges": changes, "NativeAndUiPackagesEqual": True,
        "SourcePresetDateCapitalDependenciesEqual": True, "AllThreeReconciliationsQualified": True,
        "RequiredSourceFacts": left[4], "StrictIndependentZeroOrderAudits": True,
        "ExactReplay": baseline["Replay"], "Metrics": metrics,
        "OwnerMeters": {"Baseline": owner_meters(baseline, baseline_owner, reader=owner_reader),
            "Candidate": owner_meters(candidate, candidate_owner, reader=owner_reader)},
        "TradingAcceptance": False, "FullDayAcceptance": False, "FourTimesTargetQualified": False,
        "Limitations": ["One quiet evening technical minute; not a replicated throughput or RTH/full-day estimate.",
            "Owner meter totals overlap and are never summed as exclusive CPU.",
            "Only the worker process CPU/allocation is reported; UI/controller/native process costs are not folded into it.",
            "Observed ratios are measurements, not a four-times target, strategy acceptance or P0-P9 completion."],
        "LifecycleActions": False, "DatabaseActions": False, "PaidData": False, "LiveOrders": False}


def write_report(path, result):
    with Path(path).open("x", encoding="utf-8") as stream: json.dump(result, stream, indent=2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("protocol", "baseline", "candidate", "report"): parser.add_argument("--" + key, type=Path, required=True)
    parser.add_argument("--baseline-owner-meters", type=Path); parser.add_argument("--candidate-owner-meters", type=Path)
    args = parser.parse_args()
    protocol_pin, protocol = pinned(args.protocol); validate_protocol(protocol)
    require(args.baseline.resolve() == Path(protocol["BaselinePath"]).resolve(), "Exact predeclared fresh baseline path required")
    publication_pin, publication = pinned(protocol["BaselinePublication"]["Path"])
    require(publication_pin == protocol["BaselinePublication"], "Qualified baseline publication receipt changed")
    extracted = {}
    for item in publication["files"]:
        path = item["path"].replace("\\", "/")
        role = "WorkerExecutable" if path == "Worker/TomasAI.IFM.Application.Backtesting.RunHost.exe" else "UiExecutable" if path == "UI/ifm-ui-egui.exe" else path
        if role == "UiExecutable" or managed_role(role):
            require(role not in extracted, "Duplicate publication package role")
            extracted[role] = {"Bytes": item["bytes"], "Sha256": item["sha256"]}
    require(extracted == protocol["BaselinePackageIdentities"], "Baseline packages are not the pinned qualified publication")
    baseline_pin, baseline = pinned(args.baseline); candidate_pin, candidate = pinned(args.candidate)
    if protocol.get("BaselineSha256") is not None:
        require(baseline_pin["Sha256"] == protocol["BaselineSha256"], "Pinned baseline report changed")
    result = compare(baseline, candidate, protocol, baseline_owner=args.baseline_owner_meters, candidate_owner=args.candidate_owner_meters)
    result["OriginalFiles"] = {"Protocol": protocol_pin, "Baseline": baseline_pin, "Candidate": candidate_pin,
        "BaselinePublication": publication_pin}
    write_report(args.report, result)
    print(json.dumps({"Result": result["Result"], "Scope": result["Scope"], "TradingAcceptance": False}))


if __name__ == "__main__": main()
