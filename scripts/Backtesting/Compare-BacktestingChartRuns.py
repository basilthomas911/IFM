"""Offline comparison of two completed public runs, not a replay benchmark.

No network, actor messages, process lifecycle or trading calls.  Original
qualification reports remain unchanged.  See --help for required local evidence.
"""
import argparse
import hashlib
import json
import re
from decimal import Decimal
from pathlib import Path


MAX_JSON_BYTES = 32 * 1024 * 1024
SCOPES = {"Historical": "ActualPublicHistoricalWorker",
          "SyntheticControlled": "ActualPublicSyntheticControlledWorker_NotHistoricalReturns"}
IDS = {"runid", "operationid", "worker generation", "workergeneration", "sessionepoch",
       "clockdomainid", "closeoperationid", "tradeid", "openingworkflowid", "decisionid",
       "executionfillid", "executionattemptid", "componentid", "tradelegid", "externalexecutionid"}
OPAQUE_HASHES = {"emulatorledgersha256", "journalevidencesha256", "completedhistoryevidencesha256"}
REQUIRED_PACKAGES = {"WorkerExecutable"} | {"Worker/" + name for name in (
    "TomasAI.IFM.Application.Api.Server.Core.dll", "TomasAI.IFM.Application.Storage.dll",
    "TomasAI.IFM.Domain.MarketData.Feed.dll", "TomasAI.IFM.Application.Backtesting.dll",
    "TomasAI.IFM.Application.Backtesting.Worker.dll", "TomasAI.IFM.Application.Backtesting.RunHost.dll",
    "TomasAI.IFM.Application.Backtesting.Control.dll")}


def read_json(path):
    raw = Path(path).read_bytes()
    if not 0 < len(raw) <= MAX_JSON_BYTES:
        raise ValueError("Evidence must be bounded nonempty JSON")
    def pairs(items):
        result = {}
        for key, value in items:
            if key.lower() in result:
                raise ValueError("Duplicate or case-ambiguous JSON property")
            result[key.lower()] = value
        return result
    return json.loads(raw, parse_float=Decimal, object_pairs_hook=pairs,
                      parse_constant=lambda value: (_ for _ in ()).throw(ValueError("Nonfinite number")))


def verified_json(path, expected):
    raw = Path(path).read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise ValueError("Frozen local input hash differs from public report")
    return read_json(path)


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def engines(source):
    datasets = []
    if source.get("kind") == "ES.Daily.SessionRange.v1":
        require(2 <= len(source["sessions"]) <= 2048, "Invalid session range")
        for ref in source["sessions"]:
            path = Path(ref["path"])
            require(path.stat().st_size == ref["bytes"], "Dated source size differs")
            datasets.append(verified_json(path, ref["sha256"]))
    else:
        datasets.append(source)
    result = []
    for dataset in datasets:
        ref = dataset["replayexecutable"]
        path = Path(ref["path"])
        require(path.stat().st_size == ref["bytes"], "Engine size differs")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        require(digest == ref["sha256"], "Engine hash differs")
        result.append(digest)
    return result


def completed(report, *, expected_scope="ActualPublicHistoricalWorker"):
    require(expected_scope in ("ActualPublicHistoricalWorker", "ActualPublicSyntheticControlledWorker_NotHistoricalReturns"), "Unsupported explicit qualification scope")
    require(report.get("scope") == expected_scope and report.get("result") == "Passed",
            "Requires a passed actual-public qualification report")
    require(report.get("paiddata") is False and report.get("liveorders") is False, "Unsafe or absent scope evidence")
    terminal, output = report["terminal"], report["output"]
    completion, results = output["completion"], output["results"]
    require(terminal["stage"] == "Completed" and terminal["isterminal"] is True,
            "Stopped/failed/incomplete runs cannot establish parity")
    require(completion["outcome"] == "Completed" and completion["admissionstopped"] is True
            and completion["causalworkdrained"] is True and completion["financialreconciled"] is True,
            "Actual drained financial completion is required")
    run = terminal["runid"]
    require(all(item["runid"] == run and item["generation"] == terminal["generation"]
                for item in (report["accepted"], completion, output["run"])), "Run identity is inconsistent")
    effective = {key: value for key, value in output["effectiveinput"].items() if key != "operationid"}
    original = {key: value for key, value in report["input"].items() if key != "operationid"}
    require(effective == original, "Effective input differs from requested frozen input")
    require(results["chartsenabled"] in (True, False) and isinstance(results["chartsenabled"], bool),
            "Actual charts-enabled evidence is required")
    replay, financial = results["replay"], results["financial"]
    require(replay["stopped"] is False and "endedatutc" in replay, "Final logical clock is required")
    require(financial["reconciled"] is True and financial["differences"] == [], "Financial evidence is not reconciled")
    for field in ("openpositions", "heldcapacityrows", "workingcapacityrows", "positioncapacityrows"):
        require(financial[field] == 0, "Final exposure/reserves are not flat")
    require(financial["capitalaudit"]["verified"] is True and financial["capitalaudit"]["differences"] == [],
            "Actual capital journal audit is required")
    require(financial["strategytrades"] and financial["brokerfills"] > 0, "Empty runs cannot prove trade parity")
    subscriptions(results)
    for trade in financial["strategytrades"]:
        require(trade["status"] == "Closed" and trade["openingfills"] and trade["closingfills"]
                and trade["closedatutc"], "Each actual trade must have opening and closing fill evidence")
        for fill in trade["openingfills"] + trade["closingfills"]:
            for field in ("signedquantity", "price", "commission", "filledatutc", "contractid", "externalexecutionid"):
                require(field in fill, "Incomplete actual fill evidence")
    return effective, results


def subscriptions(results):
    """Require newly captured semantic ownership proof; old reports stay absent."""
    value = results.get("subscriptions")
    count_fields = {"observedbusinessauthorities", "expectedworkflows", "expectedorders", "expectedpositions",
                    "unknownauthorities", "activebusinessleases", "pendinghandoffs", "pendingprojectionevents", "rejectedprojectionevents", "pendingoutbox"}
    require(isinstance(value, dict) and set(value) == count_fields | {"version", "reconciled", "differences"},
            "Complete reviewed subscription reconciliation proof is required")
    require(type(value["version"]) is int and value["version"] == 1 and value["reconciled"] is True
            and value["differences"] == [], "Subscription ownership did not reconcile")
    require(all(type(value[key]) is int and 0 <= value[key] <= 1_000_000 for key in count_fields),
            "Subscription proof counts must be bounded nonnegative integers")
    require(all(value[key] > 0 for key in ("expectedworkflows", "expectedorders", "expectedpositions")),
            "Nonempty actual trade ownership proof is required")
    require(value["observedbusinessauthorities"] >= sum(value[key] for key in ("expectedworkflows", "expectedorders", "expectedpositions")),
            "Observed subscription authorities do not cover the expected owners")
    require(all(value[key] == 0 for key in ("unknownauthorities", "activebusinessleases", "pendinghandoffs", "pendingprojectionevents", "rejectedprojectionevents", "pendingoutbox")),
            "Subscription ownership or delivery work remains pending")
    return value


def economic(value, identities=None, key=""):
    """Preserve all economic fields and logical timestamps; alpha-rename IDs only.

    Identifier relationships, array order and duplicates remain comparable. Opaque
    hashes include run IDs and cannot be economic checksums; retain separately.
    """
    if identities is None:
        identities = {}
    if key in OPAQUE_HASHES:
        return "<run-specific opaque hash; provenance retained>"
    if key in IDS and value is not None:
        group = identities.setdefault(key, {})
        return group.setdefault(str(value), f"<{key}:{len(group)}>")
    if isinstance(value, dict):
        return {name: economic(item, identities, name) for name, item in sorted(value.items())}
    if isinstance(value, list):
        return [economic(item, identities) for item in value]
    # Preserve all seven .NET fractional-second digits. datetime.fromisoformat
    # truncates to microseconds and could conceal a changed replay tick.
    return value


def differences(left, right, path="$"):
    if isinstance(left, dict) and isinstance(right, dict):
        return [item for key in sorted(left.keys() | right.keys()) for item in
                ([path + "." + key] if key not in left or key not in right else differences(left[key], right[key], path + "." + key))]
    if isinstance(left, list) and isinstance(right, list):
        if len(left) != len(right):
            return [path + ".length"]
        return [item for index, (a, b) in enumerate(zip(left, right)) for item in differences(a, b, f"{path}[{index}]")]
    return [] if left == right else [path]


def performance(left, right):
    measurements = []
    for result in (left, right):
        item = result.get("performance")
        if item is None:
            return {"Status": "Unavailable", "Reason": "Both reports must capture actual physical worker replay measurements. Controller acceptance/completion includes preparation and is not replay duration."}
        require(item.get("version") == 1 and item.get("phase") == "ReplayThroughCausalDrain"
                and item.get("excludesstartupandwarmup") is True
                and item.get("includesconcurrentobserver") is result["chartsenabled"],
                "Physical measurement phase/scope evidence is inconsistent")
        for key in ("replaywallmilliseconds", "processcpumilliseconds", "managedallocatedbytes", "throughreconciliationandarchivewallmilliseconds"):
            require(isinstance(item.get(key), (int, Decimal)) and not isinstance(item[key], bool) and item[key] >= 0,
                    "Physical measurement is absent or invalid")
        require(item["throughreconciliationandarchivewallmilliseconds"] >= item["replaywallmilliseconds"],
                "Physical replay/archive chronology is invalid")
        measurements.append(item)
    on = measurements[0] if left["chartsenabled"] else measurements[1]
    off = measurements[1] if left["chartsenabled"] else measurements[0]
    base = off["replaywallmilliseconds"]
    return {"Status": "Captured", "ChartsOn": on, "ChartsOff": off,
            "ReplayWallDifferenceMilliseconds": on["replaywallmilliseconds"] - base,
            "ReplayWallPercentChange": None if base == 0 else (on["replaywallmilliseconds"] - base) * 100 / base,
            "Scope": "Worker replay through causal drain; concurrent in-worker observer included. Startup/warmup excluded. Separate UI/GPU process cost and full end-to-end duration are not measured."}


def runtime_packages(report):
    receipt = report.get("runtimepackages", {})
    require(receipt.get("version") == 1 and receipt.get("terminalverified") is True,
            "Actual runtime package receipt verified unchanged at terminal is required")
    files = receipt.get("files", [])
    require(8 <= len(files) <= 260, "Runtime package receipt is incomplete or unbounded")
    result = {}
    for file in files:
        role, size, sha = file.get("role"), file.get("bytes"), file.get("sha256")
        require(isinstance(role, str) and role not in result and len(role) <= 256
                and isinstance(size, int) and not isinstance(size, bool) and 0 < size <= 536870912
                and isinstance(sha, str) and re.fullmatch(r"[0-9a-f]{64}", sha) is not None,
                "Invalid runtime package identity")
        result[role] = {"Bytes": size, "Sha256": sha}
    require(REQUIRED_PACKAGES <= result.keys() and sum(file["Bytes"] for file in result.values()) <= 1073741824,
            "Required worker chain is absent or runtime package evidence is unbounded")
    return result


def compare(left_path, right_path, source_path, preset_path, evidence_kind="Historical"):
    require(evidence_kind in SCOPES, "Explicit supported evidence kind required")
    left, right = read_json(left_path), read_json(right_path)
    for report in (left, right):
        require(report.get("evidencekind") == evidence_kind,
                "Report evidence kind differs from explicit requested scope")
    li, lr = completed(left, expected_scope=SCOPES[evidence_kind])
    ri, rr = completed(right, expected_scope=SCOPES[evidence_kind])
    packages = runtime_packages(left)
    require(packages == runtime_packages(right), "Actual runtime package hashes/sizes differ")
    require(li == ri, "Source/preset/date/capital inputs differ")
    source = verified_json(source_path, li["sourcemanifestsha256"])
    preset = verified_json(preset_path, li["strategypresetsha256"])
    require(left["output"]["effectivesettings"] == preset == right["output"]["effectivesettings"],
            "Effective preset does not match exact frozen preset")
    engine_hashes = engines(source)
    require(lr["chartsenabled"] is not rr["chartsenabled"], "Requires one actual charts-on and one charts-off run")
    select = lambda result: {key: result[key] for key in ("replay", "sessionrange", "financial", "subscriptions") if key in result}
    changed = differences(economic(select(lr)), economic(select(rr)))
    return {"Version": 1, "Scope": "OfflineCompletedPublicRuns", "EvidenceKind": evidence_kind, "EconomicParity": not changed,
            "Differences": changed, "Inputs": li, "VerifiedEngineSha256": engine_hashes, "RuntimePackages": packages,
            "LeftChartsEnabled": lr["chartsenabled"], "RightChartsEnabled": rr["chartsenabled"],
            "EvidenceSha256": [hashlib.sha256(Path(path).read_bytes()).hexdigest() for path in (left_path, right_path)],
            "PhysicalReplayDuration": performance(lr, rr),
            "Limitations": ["Offline evidence comparison, not a new replay or full-product performance measurement.",
                            "SyntheticControlled remains synthetic; no historical profitability is implied.",
                            "Known run-specific IDs are alpha-renamed; economic/logical timestamps are preserved.",
                            "Opaque ledger/journal/history hashes are provenance, not comparable economic checksums."]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("left", type=Path)
    parser.add_argument("right", type=Path)
    parser.add_argument("--source-manifest", type=Path, required=True)
    parser.add_argument("--strategy-preset", type=Path, required=True)
    parser.add_argument("--evidence-kind", choices=SCOPES, default="Historical",
                        help="Reports must explicitly carry the same evidence kind and matching scope; default Historical")
    parser.add_argument("--output", type=Path, required=True, help="New file; existing evidence is never replaced")
    args = parser.parse_args()
    result = compare(args.left, args.right, args.source_manifest, args.strategy_preset, args.evidence_kind)
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2, default=lambda value: str(value) if isinstance(value, Decimal) else value)
    return 0 if result["EconomicParity"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
