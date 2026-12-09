"""Offline, same-mode repeatability of completed public runs.

No launcher, actor, database, provider or process calls. Original reports remain
unchanged. Economic equality does not independently prove reset-store emptiness.
"""
import argparse
import hashlib
import importlib.util
import json
import re
import uuid
from datetime import datetime, timezone
from decimal import Decimal
from pathlib import Path

spec = importlib.util.spec_from_file_location("repeat_common", Path(__file__).with_name("Compare-BacktestingChartRuns.py"))
common = importlib.util.module_from_spec(spec)
spec.loader.exec_module(common)
SCOPES = {"Historical": "ActualPublicHistoricalWorker",
          "SyntheticControlled": "ActualPublicSyntheticControlledWorker_NotHistoricalReturns"}
POLICIES = {"ES.Daily.MorningBull.GuardedEntry.v1", "ES.Daily.AfternoonBull.ExtensionFade.v1",
            "ES.Daily.AfternoonBear.ExtensionShort.v1"}
RESULTS = {"replay", "sessionrange", "financial", "subscriptions", "chartsenabled", "chartarchive",
           "quoteprojection", "performance", "historicalstrategyroundtrips"}


def guid(value):
    try:
        return isinstance(value, str) and uuid.UUID(value).int != 0
    except (ValueError, AttributeError):
        return False


def instant(value):
    match = re.fullmatch(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(Z|[+-]\d\d:\d\d)", value or "")
    common.require(match is not None, "Actual fill/close timestamp with explicit offset required")
    whole = datetime.fromisoformat(match[1] + match[3].replace("Z", "+00:00")) - datetime(1970, 1, 1, tzinfo=timezone.utc)
    return Decimal(whole.days * 86400 + whole.seconds) + Decimal("0." + (match[2] or "0"))


def validate(report, kind, policies):
    common.require(type(report.get("version")) is int and report["version"] == 1, "Reviewed public report version required")
    common.require(report.get("evidencekind") == kind, "Report evidence kind differs from explicit requested scope")
    inputs, results = common.completed(report, expected_scope=SCOPES[kind])
    common.require(set(results) <= RESULTS, "Unknown result family requires explicit comparison review")
    declared = report.get("requiredclosedpolicies", [])
    common.require(isinstance(declared, list) and len(declared) == len(set(declared))
                   and set(declared) == set(policies), "Required closed-policy coverage differs")
    terminal = report["terminal"]
    common.require(type(terminal.get("generation")) is int and terminal["generation"] > 0,
                   "Positive actual run generation required")
    op = report.get("operationid")
    common.require(guid(terminal["runid"]) and guid(op) and report["input"].get("operationid") == op,
                   "Nonempty actual run and operation identities required")
    for item in (report["accepted"], terminal, report["output"]["run"], report["output"]["completion"]):
        common.require(item.get("operationid") == op, "Operation identity is inconsistent")
        for key in ("requestsha256", "targetregistrysha256"):
            value = item.get(key)
            common.require(isinstance(value, str) and re.fullmatch("[0-9a-f]{64}", value) is not None
                           and value == terminal.get(key), "Request/target identity is inconsistent")
    projection = results.get("quoteprojection", {})
    common.require(projection.get("remaining") is False and projection.get("nativeandinlinebrokereveryrawrecord") is True,
                   "Actual drained raw-record publication mode required")
    external = set()
    for trade in results["financial"]["strategytrades"]:
        common.require(trade.get("policy") in POLICIES and guid(trade.get("decisionid"))
                       and guid(trade.get("openingworkflowid")) and bool(trade.get("tradeid")),
                       "Actual committed decision/workflow/trade policy proof required")
        groups = (trade["openingfills"], trade["closingfills"])
        for fills in groups:
            for fill in fills:
                quantity = fill["signedquantity"]
                common.require(all(not isinstance(fill[key], bool) and isinstance(fill[key], (int, Decimal))
                                   for key in ("signedquantity", "price", "commission")) and quantity != 0
                               and abs(quantity) <= 1 and fill["price"] > 0 and fill["commission"] >= 0
                               and guid(fill.get("executionfillid")) and bool(fill["contractid"])
                               and bool(fill["externalexecutionid"]) and fill["externalexecutionid"] not in external,
                               "Invalid or duplicate actual execution fill evidence")
                external.add(fill["externalexecutionid"])
        opening = sum(fill["signedquantity"] for fill in groups[0])
        closing = sum(fill["signedquantity"] for fill in groups[1])
        common.require(abs(opening) == 1 and closing == -opening
                       and sum(abs(fill["signedquantity"]) for fill in groups[0]) == 1
                       and sum(abs(fill["signedquantity"]) for fill in groups[1]) == 1
                       and len({fill["contractid"] for fills in groups for fill in fills}) == 1,
                       "A completely offset single ES contract is required")
        common.require(max(instant(fill["filledatutc"]) for fill in groups[0])
                       <= min(instant(fill["filledatutc"]) for fill in groups[1])
                       <= instant(trade["closedatutc"]), "Actual opening/closing chronology is invalid")
    actual = {trade["policy"] for trade in results["financial"]["strategytrades"]}
    common.require(set(policies) <= actual, "Missing automatic fully closed required policy")
    return inputs, results


def compare(left_path, right_path, source_path, preset_path, evidence_kind, required_policies):
    common.require(evidence_kind in SCOPES, "Explicit supported evidence kind required")
    common.require(required_policies and len(required_policies) == len(set(required_policies))
                   and set(required_policies) <= POLICIES, "Explicit unique supported policy coverage required")
    left, right = common.read_json(left_path), common.read_json(right_path)
    li, lr = validate(left, evidence_kind, required_policies)
    ri, rr = validate(right, evidence_kind, required_policies)
    common.require(uuid.UUID(left["terminal"]["runid"]) != uuid.UUID(right["terminal"]["runid"])
                   and uuid.UUID(left["operationid"]) != uuid.UUID(right["operationid"])
                   and left["terminal"]["targetregistrysha256"] != right["terminal"]["targetregistrysha256"],
                   "Two distinct accepted runs, operations and isolated targets required")
    common.require(li == ri, "Exact source/preset/date/capital inputs differ")
    packages = common.runtime_packages(left)
    common.require(packages == common.runtime_packages(right), "Actual runtime package hashes/sizes differ")
    source = common.verified_json(source_path, li["sourcemanifestsha256"])
    preset = common.verified_json(preset_path, li["strategypresetsha256"])
    common.require(left["output"]["effectivesettings"] == preset == right["output"]["effectivesettings"],
                   "Effective execution/cost/strategy settings differ from frozen preset")
    common.require(lr["chartsenabled"] is rr["chartsenabled"], "Repeatability requires identical observer modes")
    expected = preset.get("quoteprojection") or {"policyversion": "Immediate.v1", "capacity": 1}
    common.require(type(expected.get("capacity")) is int and
        ((expected.get("policyversion") == "Immediate.v1" and expected["capacity"] == 1) or
         (expected.get("policyversion") == "Replay.FlatRawQuoteProjection.v1" and 2 <= expected["capacity"] <= 512)),
        "Reviewed quote publication policy required")
    for result in (lr, rr):
        mode = result["quoteprojection"]
        common.require(type(mode.get("capacity")) is int and mode.get("policy") == expected["policyversion"] and mode.get("capacity") == expected["capacity"],
                       "Actual quote publication mode differs from exact frozen preset")
    select = lambda result: {key: value for key, value in result.items() if key not in {"performance", "chartarchive"}}
    changed = common.differences(common.economic(select(lr)), common.economic(select(rr)))
    return {"Version": 1, "Scope": "OfflineSameModeCompletedPublicRepeatability_" + evidence_kind,
            "EvidenceKind": evidence_kind, "EconomicRepeatability": not changed, "Differences": changed,
            "RequiredClosedPolicies": list(required_policies), "Inputs": li, "ChartsEnabled": lr["chartsenabled"],
            "VerifiedEngineSha256": common.engines(source), "RuntimePackages": packages,
            "EvidenceSha256": [hashlib.sha256(Path(path).read_bytes()).hexdigest() for path in (left_path, right_path)],
            "Limitations": ["Offline retained report comparison, not a new replay, reset test or performance benchmark.",
                "SyntheticControlled remains synthetic; no historical profitability is implied.",
                "Distinct run/operation/target receipts do not independently prove empty reset stores or denied predecessor access.",
                "Only existing reviewed IDs and opaque run-specific ledger hashes are normalized; economics and seven-digit timestamps remain exact.",
                "Physical performance and run-specific chart archive descriptors are retained in original reports, not economic equality fields."]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("left", type=Path)
    parser.add_argument("right", type=Path)
    parser.add_argument("--source-manifest", type=Path, required=True)
    parser.add_argument("--strategy-preset", type=Path, required=True)
    parser.add_argument("--evidence-kind", choices=SCOPES, required=True)
    parser.add_argument("--required-closed-policy", choices=sorted(POLICIES), action="append", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = compare(args.left, args.right, args.source_manifest, args.strategy_preset, args.evidence_kind, args.required_closed_policy)
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2, default=lambda item: str(item) if isinstance(item, Decimal) else item)
    return 0 if result["EconomicRepeatability"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
