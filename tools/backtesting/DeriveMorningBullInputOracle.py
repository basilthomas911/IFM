"""Independent, file-only Morning Bull economics oracle. Never reads run results.

This is an assertion authoring tool, not a strategy/execution replacement. It
derives a source-price plan and lists the normal owning gates that must prove
that plan before the oracle can be accepted as application lifecycle coverage.
"""
from __future__ import annotations
import argparse
import datetime as dt
from decimal import Decimal, ROUND_FLOOR
import hashlib
import json
import math
from pathlib import Path
import re
import struct

NS = 1_000_000_000
SCALE = Decimal(NS)
UTC = dt.timezone.utc


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def instant(text):
    match = re.fullmatch(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,9}))?(?:Z|\+00:00)", text)
    require(match is not None, "Exact UTC timestamp required")
    whole = dt.datetime.fromisoformat(match[1]).replace(tzinfo=UTC)
    delta = whole - dt.datetime(1970, 1, 1, tzinfo=UTC)
    return (delta.days * 86400 + delta.seconds) * NS + int((match[2] or "").ljust(9, "0"))


def utc(ns):
    seconds, remainder = divmod(ns, NS)
    return dt.datetime.fromtimestamp(seconds, UTC).strftime("%Y-%m-%dT%H:%M:%S") + ("." + f"{remainder:09d}".rstrip("0") if remainder else "") + "Z"


def pinned(package, descriptor):
    path = artifact_path(package, descriptor)
    require(path.stat().st_size <= 64 * 1024 * 1024, "Bounded oracle input required")
    raw = path.read_bytes()
    require(len(raw) == descriptor["bytes"] and digest(raw) == descriptor["sha256"], "Pinned input bytes changed: " + descriptor["role"])
    return raw


def artifact_path(package, descriptor):
    if "path" in descriptor:
        relative = descriptor["path"]
        require(not Path(relative).is_absolute() and "\\" not in relative and ":" not in relative
                and all(part not in ("", ".", "..") for part in relative.split("/")), "Canonical package-relative input required")
        path = package / relative
        require(path.resolve().is_relative_to(package.resolve()), "Oracle input escaped package")
    else:
        require(descriptor["contentId"] == "sha256:" + descriptor["sha256"] and re.fullmatch(r"[0-9a-f]{64}", descriptor["sha256"]), "Exact bounded content identity required")
        path = package.parent / "content" / descriptor["sha256"]
    return path


def records(raw):
    require(raw[:4] == b"DBN\x03" and len(raw) >= 128, "Pinned DBNv3 source required")
    offset = 8 + struct.unpack_from("<I", raw, 4)[0]
    require(28 <= offset <= len(raw), "Invalid DBN metadata length")
    schema = struct.unpack_from("<H", raw, 24)[0]
    rows = []
    while offset < len(raw):
        size = raw[offset] * 4
        require(size >= 16 and offset + size <= len(raw), "Truncated DBN record")
        rows.append(raw[offset:offset + size])
        offset += size
    return schema, rows


def quotes(raw, declared_schema=None):
    schema, rows = records(raw)
    require(schema in (1, 2), "Only original MBP1/MBP10 sources are supported")
    codec = "DBN.Mbp1.v3" if schema == 1 else "DBN.Mbp10.v3"
    if declared_schema is not None:
        require(declared_schema == codec, "Declared codec disagrees with original DBN metadata: " + codec)
    result = []
    last_receive = -1
    for ordinal, row in enumerate(rows, 1):
        size, rtype = (80, 1) if schema == 1 else (368, 10)
        require(len(row) == size and row[1] == rtype, "DBN schema/record framing mismatch")
        event = struct.unpack_from("<Q", row, 8)[0]
        receive = struct.unpack_from("<Q", row, 32)[0]
        price, quantity = struct.unpack_from("<qI", row, 16)
        bid, ask, bid_size, ask_size = struct.unpack_from("<qqII", row, 48)
        require(receive >= event and receive >= last_receive, "Original receive order regressed")
        last_receive = receive
        result.append(dict(ordinal=ordinal, event=event, receive=receive, action=chr(row[28]),
                           price=Decimal(price) / SCALE, quantity=quantity, bid=Decimal(bid) / SCALE,
                           ask=Decimal(ask) / SCALE, bid_size=bid_size, ask_size=ask_size,
                           provider_sequence=struct.unpack_from("<I", row, 44)[0], row_sha256=digest(row)))
    return codec, result


def quantile(values, q):
    # Independent explicit NumPy-linear convention; no invocation of application calculations.
    values = sorted(values)
    require(values and all(math.isfinite(value) for value in values), "Finite original guard observations required")
    position = (len(values) - 1) * q
    lo = int(position)
    hi = min(lo + 1, len(values) - 1)
    weight = position - lo
    difference = values[hi] - values[lo]
    return values[lo] + difference * weight if weight < .5 else values[hi] - difference * (1 - weight)


def guard_context(history, date):
    first = date.replace(day=1)
    month = first.month - 6
    year = first.year
    if month <= 0:
        year -= 1
        month += 12
    start = first.replace(year=year, month=month)
    entries = [entry for entry in history["Entries"] if start.isoformat() <= entry["Key"] < first.isoformat()]
    require(entries, "Original guard session roster required")
    eligible = [entry for entry in entries if entry["Result"]["Summary"]["Eligible"]]
    rows = [row for entry in eligible for row in entry["Result"]["Summary"]["MorningRows"]]
    cutoffs = {key: quantile([row[key] for row in rows if row.get(key) is not None], q)
               for key, q in [("AtrRatio", .4), ("ReversalEfficiency", .4), ("VwapDistanceT", .8), ("RthReturnT", .8), ("First15DownsideT", .6)]}
    return dict(start=start.isoformat(), end_exclusive=first.isoformat(), sessions=len(entries), eligible_sessions=len(eligible), observations=len(rows), cutoffs=cutoffs)


def path_plan(rows, rth_open, end, tick, threshold):
    trades = [row for row in rows if row["action"] == "T" and row["quantity"] > 0 and rth_open <= row["event"] < end]
    require(trades and all(row["price"] > 0 and row["price"] % tick == 0 for row in trades), "Original tick-aligned RTH executions required")
    initial = trades[0]
    down = next((row for row in trades if row["price"] <= initial["price"] - threshold), None)
    require(down is not None, "No preceding original down direction change")
    # For this first-case proof the original down path cannot advance to a lower structural anchor.
    up = next((row for row in trades if row["ordinal"] > down["ordinal"] and row["price"] >= down["price"] + threshold), None)
    require(up is not None, "No original upward direction change")
    require(min(row["price"] for row in trades if down["ordinal"] <= row["ordinal"] <= up["ordinal"]) == down["price"], "Down anchor changed; broader detector oracle required")
    candidates = []
    for fraction in (Decimal("0.15"), Decimal("0.25")):
        entry = next((row for row in trades if row["ordinal"] > up["ordinal"] and row["price"] >= up["price"] + fraction * threshold), None)
        require(entry is not None, "Guard-selected crossing absent")
        candidates.append(entry)
    require(candidates[0]["ordinal"] == candidates[1]["ordinal"], "Guard fractions select different source events; exact guard branch must be qualified")
    entry = candidates[0]
    extension = next((row for row in trades if row["ordinal"] > entry["ordinal"] and row["price"] > up["price"] + threshold), None)
    require(extension is not None, "Normal strictly-greater-than-one-threshold extension absent")
    require(max(row["price"] for row in trades if up["ordinal"] <= row["ordinal"] <= entry["ordinal"]) <= up["price"] + threshold, "Extension preceded entry")
    return initial, down, up, entry, extension


def first_fill(rows, after, signed_quantity, limit, deadline, slippage_ticks, tick):
    for row in rows:
        if row["ordinal"] < after["ordinal"] or row["receive"] >= deadline:
            continue
        price = row["ask"] + tick * slippage_ticks if signed_quantity > 0 else row["bid"] - tick * slippage_ticks
        size = row["ask_size"] if signed_quantity > 0 else row["bid_size"]
        if row["bid"] > 0 and row["ask"] >= row["bid"] and size >= abs(signed_quantity) and (price <= limit if signed_quantity > 0 else price >= limit):
            return row, price
    raise ValueError("No original executable quote before normal order deadline")


def mechanical_oracle(rows, rth_open, end, point_value, fee, tick, threshold=Decimal("10")):
    initial, down, up, entry, extension = path_plan(rows, rth_open, end, tick, threshold)
    mid = (entry["ask"] + entry["bid"]) / 2
    limit = ((mid + Decimal("0.50") * (entry["ask"] - mid)) / tick).to_integral_value(rounding=ROUND_FLOOR) * tick
    opened, open_price = first_fill(rows, entry, 1, limit, entry["receive"] + 2 * NS, 0, tick)
    require(opened["receive"] < extension["receive"], "Opening did not precede extension")
    # Normal source-joined monitor sees the extension before subsequent source quote probes.
    close_limit = extension["price"]
    closed, close_price = first_fill(rows, extension, -1, close_limit, extension["receive"] + 2 * NS, 0, tick)
    observed_trades = [row for row in rows if row["action"] == "T" and opened["receive"] <= row["event"] <= extension["event"]]
    extreme = open_price
    for row in observed_trades:
        extreme = max(extreme, row["price"])
        require(row["price"] > extreme - threshold, "Trailing stop precedes intended native extension")
    gross = (close_price - open_price) * point_value
    fees = fee * 2
    require(gross - fees > 0, "Pinned inputs do not imply after-fee profit")
    return dict(initial=initial, down=down, up=up, entry=entry, extension=extension, opening=opened, closing=closed,
                opening_limit=limit, closing_limit=close_limit, opening_price=open_price, closing_price=close_price,
                gross=gross, fees=fees, net=gross - fees)


def source_fact(row):
    return {"OriginalRecordOrdinal": row["ordinal"], "ProviderSequence": row["provider_sequence"],
            "EventNs": row["event"], "ReceiveNs": row["receive"], "EventUtc": utc(row["event"]),
            "AvailabilityUtc": utc(row["receive"]), "Price": str(row["price"]), "Bid": str(row["bid"]),
            "Ask": str(row["ask"]), "OriginalRecordSha256": row["row_sha256"]}


def derive(package, reference_root, allow_protocol_mismatch=False, pricing_proof=None):
    case = json.loads((package / "case.json").read_bytes())
    sources = json.loads(pinned(package, case["sources"][0]))["sources"]
    require(len({source["id"] for source in sources}) == len(sources), "Unique economic source identities required")
    def source_identity(value):
        # Locators are packaging choices; every semantic field and original pin
        # remains bound, including availability, coverage and provenance.
        if isinstance(value, dict):
            return {key: source_identity(item) for key, item in value.items() if key not in ("path", "contentId")}
        if isinstance(value, list):
            return [source_identity(item) for item in value]
        return value
    for source in sources:
        pinned(package, source["artifact"])
    source_pins = [source_identity(source) for source in sorted(sources, key=lambda source: source["id"])]
    market = next(source for source in sources if source["id"] == "es-events")
    raw = pinned(package, market["artifact"])
    actual_codec, rows = quotes(raw)
    mismatch = actual_codec != market["format"] or actual_codec != market["artifact"]["schemaId"]
    require(not mismatch or allow_protocol_mismatch, "Correct ES source descriptor to " + actual_codec + " before oracle acceptance")
    execution = json.loads(pinned(package, case["executionProfile"]))
    state = json.loads(pinned(package, case["startingState"]))
    calendar = json.loads(pinned(package, case["time"]["calendar"]))
    require(execution["slippageTicks"] == 0 and execution["brokerResponseLatency"] == {"value": 0, "unit": "Milliseconds"}, "This exact oracle requires the pinned zero latency/slippage execution profile")
    require(execution["quantity"]["value"] == 1 and state["maximumContracts"] == 1, "One-contract input oracle required")
    tick = Decimal(execution["tickSize"]["value"])
    fee = Decimal(execution["commissionPerContractSide"]["amount"])
    point_value = Decimal(execution["pointValue"]["amount"])
    rth = instant(calendar["rthStartUtc"])
    end = instant(case["time"]["businessEndExclusiveUtc"])
    plan = mechanical_oracle(rows, rth, end, point_value, fee, tick)
    prep = json.loads(pinned(package, case["reusablePreparation"][0]))
    history = json.loads(pinned(package, prep["artifact"]))
    guard = guard_context(history, dt.date.fromisoformat(case["time"]["firstExchangeDate"]))
    rth_return = (plan["up"]["price"] - plan["initial"]["price"]) / Decimal("10")
    require(float(rth_return) <= guard["cutoffs"]["RthReturnT"], "Overextension guard cannot be eliminated without full causal VWAP/guard branch proof")
    source_files = ["TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailySessionCalculation.cs",
                    "TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyCalculations.cs",
                    "TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyMonitoring.cs",
                    "TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/OrderComposer/Model/CompositionDefaultProfiles.cs",
                    "TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/OrderComposer/Model/OrderComposer.cs",
                    "TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyExecutionCommandProducer.cs",
                    "TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyNativeSessionIngress.cs",
                    "TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyPaperOwner.Monitor.cs",
                    "TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator/Engine/EmulatorLedger.cs",
                    "TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator/Engine/EmulatorLedger.ReplayExecution.cs"]
    rules = [{"Path": name, "Sha256": digest((reference_root / name).read_bytes())} for name in source_files]
    configuration = json.loads(pinned(package, case["configurationBaseline"]))
    worker_adapter = case.get("workerAdapter")
    if worker_adapter is not None:
        pinned(package, worker_adapter)
    economic_input = {
        "Version": 2, "CaseId": case["caseId"], "StrategyPolicy": "ES.Daily.MorningBull.GuardedEntry.v1",
        "SourcePins": source_pins,
        "WorkerAdapterSha256": worker_adapter["sha256"] if worker_adapter else None,
        "ReferenceSha256": case["reference"]["sha256"],
        "Time": {key: instant(case["time"][key]) for key in ["preparationStartUtc", "admissionUtc", "businessEndExclusiveUtc", "indicatorSeedAsOfUtc"]},
        "CalendarSha256": case["time"]["calendar"]["sha256"], "MarketSha256": digest(raw), "ActualMarketCodec": actual_codec,
        "HistoricalFeaturesSha256": prep["artifact"]["sha256"],
        "StartingState": {key: value for key, value in state.items() if key not in ["references", "normalOwnerCommands"]},
        "NormalFinancialRecipePins": [{key: descriptor[key] for key in ["schemaId", "sha256", "bytes"]} for descriptor in state["normalOwnerCommands"]],
        "Execution": {key: value for key, value in execution.items() if key not in ["references", "policyPublications"]},
        "NormalPolicyPublicationPins": [{key: descriptor[key] for key in ["schemaId", "sha256", "bytes"]} for descriptor in execution["policyPublications"]],
        "Configuration": {key: value for key, value in configuration["configuration"].items() if key != "parameterPublications"},
        "NormalRuleSourceFingerprints": rules
    }
    economic_sha = digest(json.dumps(economic_input, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8"))
    pricing_evidence = None
    if pricing_proof is not None:
        proof_bytes = pricing_proof.read_bytes()
        proof = json.loads(proof_bytes)
        require(Decimal(proof["MidpointToNaturalFraction"]) == Decimal("0.50") and proof["MaximumAdverseMoveTicks"] == 0
                and proof["ParameterImportOverridesComposition"] is False and proof["ApplicationStarted"] is False,
                "Frozen normal pricing evidence differs")
        imports = {descriptor["sha256"] for descriptor in execution["policyPublications"]}
        require(proof["TypedParameterImportSha256"] in imports, "Typed import evidence does not bind this economic input")
        reference = json.loads(pinned(package, case["reference"]))
        reference_dlls = {descriptor["sha256"] for descriptor in reference["artifacts"]}
        require(all(item["Sha256"] in reference_dlls for item in proof["FrozenAssemblies"] if item["Path"].endswith(("TomasAI.IFM.Domain.Trade.dll", "TomasAI.IFM.Application.Contracts.Trade.dll"))),
                "Frozen pricing DLL does not match selected reference")
        pricing_evidence = {"Sha256": digest(proof_bytes), "Bytes": len(proof_bytes), "Path": pricing_proof.name,
                            "NormalReferenceDefaultsAndTypedImportVerified": True, "RuntimePublicationReadbackRequired": True}
    expected = {"Contract": execution["quantity"]["instrument"], "OpeningQuantity": 1, "ClosingQuantity": -1,
                "OpeningSignal": source_fact(plan["entry"]), "ExitSignal": source_fact(plan["extension"]),
                "OpeningQuote": source_fact(plan["opening"]), "ClosingQuote": source_fact(plan["closing"]),
                "OpeningLimitPrice": str(plan["opening_limit"]), "ClosingLimitPrice": str(plan["closing_limit"]),
                "OpeningFillPrice": str(plan["opening_price"]), "ClosingFillPrice": str(plan["closing_price"]),
                "OpeningFillLogicalUtc": utc(plan["opening"]["receive"]), "ClosingFillLogicalUtc": utc(plan["closing"]["receive"]),
                "PointValueUsd": str(point_value), "GrossPnlUsd": str(plan["gross"]), "FeesUsd": str(plan["fees"]),
                "NetPnlUsd": str(plan["net"]), "InitialCashUsd": state["capital"]["amount"],
                "FinalCashUsd": str(Decimal(state["capital"]["amount"]) + plan["net"]),
                "NormalExitReason": "PLAN.ES_DAILY.NATIVE_EXTENSION", "FinalOpenPositions": 0}
    return {"SchemaId": "IndependentMorningBullInputOracle.v1", "Version": 1,
            "Status": "InputDerived_NormalReferenceBound" if pricing_evidence else "InputDerived_NormalPricingReferencePending", "CaseId": case["caseId"], "EvidenceKind": "SyntheticControlled",
            "ProvenanceOnlyInputCaseSha256": digest((package / "case.json").read_bytes()), "MarketSha256": digest(raw),
            "IdentityContract": "EconomicInputProjection.v2: all source semantic descriptors and byte pins, sorted ordinal object keys, UTF8 JSON, integer nanosecond cuts, exact decimal money text; whole-case hash is provenance only to avoid oracle self-reference",
            "EconomicInputProjection": economic_input, "EconomicInputProjectionSha256": economic_sha,
            "NormalPricingEvidence": pricing_evidence,
            "MarketDeclaredCodec": market["format"], "MarketActualCodec": actual_codec, "DescriptorCorrectionRequired": mismatch,
            "HistoricalFeatureInputSha256": prep["artifact"]["sha256"], "NormalRuleSourceFingerprints": rules,
            "Expected": expected, "GuardDerivation": guard,
            "EntryBranchProof": {"RthReturnT": str(rth_return), "OverextensionRejected": False,
                                 "NormalPossibleFractions": ["0.15", "0.25"], "BothFractionsSelectSameOriginalEvent": True},
            "RequiredNormalAcceptanceAssertions": ["Causal warm bullish EMA20>EMA50>EMA200 and ATR<=10 at original upward DC; owning producer receipts must match prepared source proof",
                                       "Actual published composition policy must match the frozen normal reference midpoint-to-natural0.50 and adverse-move0, no adjustment rules",
                                       "Normal source frame joins opening workflow/actor submission before the next quote",
                                       "Normal committed native exit frame joins EsDailyPaperOwner monitor before subsequent quote probes",
                                       "Original record receive time is the replay logical admission cut; zero scheduled broker latency",
                                       "Normal parameter, financial, freshness, source-cohort and authority checks pass without bypass",
                                       "Validate source protocol identity and the complete history/pressure coverage through normal owning adapters"],
            "ObservedFinancialOutputsRead": False, "TradingAuthorized": False, "FullLifecycleQualified": False}


def compare_witness_economics(oracle, witness):
    """Read-only contract fixture port, not a full financial/originals verifier.

    Actual run ownership, durable journal/receipt linkage and restart recovery
    must be verified by W07. Matching these economic fields cannot waive them.
    """
    expected = oracle["Expected"]
    require(witness["caseId"] == oracle["CaseId"] and witness["marketSha256"] == oracle["MarketSha256"], "Foreign case/source witness")
    fills = witness.get("fills", [])
    require(len(fills) == 2 and sorted(fill["signedQuantity"] for fill in fills) == [-1, 1], "Exactly two offsetting original fills required")
    for key, side in [("Opening", 1), ("Closing", -1)]:
        fill = next(fill for fill in fills if fill["signedQuantity"] == side)
        require(fill["contract"] == expected["Contract"] and Decimal(fill["price"]) == Decimal(expected[key + "FillPrice"]), "Wrong original fill instrument/price")
        require(instant(fill["occurredAtUtc"]) == instant(expected[key + "FillLogicalUtc"]) and fill["quoteRecordSha256"] == expected[key + "Quote"]["OriginalRecordSha256"], "Wrong original quote/time witness")
    for field in ["GrossPnlUsd", "FeesUsd", "NetPnlUsd", "FinalCashUsd"]:
        require(Decimal(witness[field]) == Decimal(expected[field]), "Financial arithmetic differs: " + field)
    require(witness["exitReason"] == expected["NormalExitReason"] and witness["openPositions"] == 0 and witness["reconciled"] is True, "Normal terminal/reconciliation evidence missing")
    return {"MatchesExpectedEconomics": True, "ActualRunOwnershipQualified": False,
            "FinancialDurabilityQualified": False, "FullLifecycleQualified": False}


def admit_package_assertions(package, reference_root):
    """Reject mismatched economic assertions even after all enclosing pins change.

    Call after strict portable-schema acceptance. This adds an independent
    derivation gate; it does not authenticate future runtime financial witnesses.
    """
    case_bytes = (package / "case.json").read_bytes()
    case = json.loads(case_bytes)
    assertions_bytes = pinned(package, case["assertions"])
    assertions = json.loads(assertions_bytes)
    def role(name):
        matches = [item for item in assertions.get("references", []) if item["role"] == name]
        require(len(matches) == 1, "Exactly one pinned oracle/reference proof role required: " + name)
        return matches[0]
    oracle_descriptor = role("independent-lifecycle-input-oracle")
    proof_descriptor = role("normal-pricing-reference-proof")
    oracle = json.loads(pinned(package, oracle_descriptor))
    pinned(package, proof_descriptor)
    derived = derive(package, reference_root, pricing_proof=artifact_path(package, proof_descriptor))
    require(oracle["EconomicInputProjectionSha256"] == derived["EconomicInputProjectionSha256"]
            and oracle["EconomicInputProjection"] == derived["EconomicInputProjection"], "Oracle economic input projection is stale or foreign")
    require(oracle["Expected"] == derived["Expected"], "Oracle prices/economics/time differ from independent input derivation")
    require(oracle["NormalPricingEvidence"]["Sha256"] == proof_descriptor["sha256"], "Normal pricing proof pin differs")
    expected = derived["Expected"]
    state = json.loads(pinned(package, case["startingState"]))
    policy = derived["EconomicInputProjection"]["StrategyPolicy"]
    specs = {
        "opening-fill-exactly-once": ("ExactlyOnce", "broker-fill-originals", "/opening", {"type": "Integer", "value": 1, "unit": "Count"}),
        "closing-fill-exactly-once": ("ExactlyOnce", "broker-fill-originals", "/closing", {"type": "Integer", "value": 1, "unit": "Count"}),
        "no-extra-positions": ("NoUnexpected", "broker-fill-originals", "/additionalPositions", {"type": "Integer", "value": 0, "unit": "Count"}),
        "final-open-quantity-zero": ("Equals", "broker-fill-originals", "/finalOpenQuantity", {"type": "Integer", "value": 0, "unit": "Contracts", "instrument": expected["Contract"]}),
        "round-trip-fees": ("Equals", "financial-journal", "/attributedFeesUsd", {"type": "Decimal", "value": expected["FeesUsd"], "unit": "USD", "currency": "USD", "financialRole": "Fee"}),
        "normal-exit": ("Equals", "workflow-originals", "/exitReason", {"type": "String", "value": expected["NormalExitReason"], "unit": "Text"}),
        "gross-net-and-cash-exact": ("Reconciles", "financial-journal", "/closedTrade", {"type": "String", "value": "SourceLinkedFillsPointValueFeesAndCash.v1", "unit": "Text"}),
        "fills-match-source-and-profile": ("LinkedTo", "broker-fill-originals", "/fills", {"type": "String", "value": "OriginalExecutableQuoteAndPinnedExecutionProfile.v1", "unit": "Text"}),
        "no-duplicate-financial-posts": ("ExactlyOnce", "financial-journal", "/operationPostings", {"type": "Integer", "value": 1, "unit": "Count"})
    }
    for side in ("Opening", "Closing"):
        lower = side.lower()
        specs[lower + "-fill-price"] = ("Equals", "broker-fill-originals", "/" + lower + "/price", {"type": "Decimal", "value": expected[side + "FillPrice"], "unit": "PricePoints", "instrument": expected["Contract"]})
        specs[lower + "-fill-logical-utc"] = ("Equals", "broker-fill-originals", "/" + lower + "/occurredAtUtc", {"type": "Timestamp", "value": expected[side + "FillLogicalUtc"], "unit": "UtcTimestamp"})
        specs[lower + "-original-quote"] = ("LinkedTo", "broker-fill-originals", "/" + lower + "/quoteRecordSha256", {"type": "String", "value": expected[side + "Quote"]["OriginalRecordSha256"], "unit": "Text"})
    for identifier, field, key, financial_role in [("exact-gross-pnl", "/attributedGrossPnlUsd", "GrossPnlUsd", "RealizedPnl"),
                                                 ("exact-net-pnl", "/attributedNetPnlUsd", "NetPnlUsd", "RealizedPnl"),
                                                 ("exact-final-cash", "/finalCashUsd", "FinalCashUsd", "Cash")]:
        specs[identifier] = ("Equals", "financial-journal", field, {"type": "Decimal", "value": expected[key], "unit": "USD", "currency": "USD", "financialRole": financial_role})
    rows = {item["id"]: item for item in assertions["assertions"]}
    require(len(rows) == len(assertions["assertions"]), "Duplicate assertion identity")
    for identifier, (operator, source, field, value) in specs.items():
        require(identifier in rows, "Required economic assertion missing: " + identifier)
        row = rows[identifier]
        require(row["operator"] == operator and row["actual"] == {"sourceRole": source, "field": field}
                and row["expected"] == value, "Economic assertion differs: " + identifier)
        require(row["comparator"] == "Exact" and "tolerance" not in row and row["missingEvidence"] == "Fail"
                and source in row["sourceRoles"] and row["caseId"] == case["caseId"], "Economic assertion permits a weakened comparison: " + identifier)
        require(row["scope"] == {"strategy": policy, "contract": expected["Contract"], "accountRole": state["accountRole"], "horizon": "Daily"}, "Economic assertion scope differs: " + identifier)
    for side in ("Opening", "Closing"):
        at = instant(expected[side + "FillLogicalUtc"])
        for suffix in ("fill-price", "fill-logical-utc", "original-quote"):
            interval = rows[side.lower() + "-" + suffix]["interval"]
            require(instant(interval["startUtc"]) <= at < instant(interval["endExclusiveUtc"]), "Expected fill is outside assertion interval")
    intent = [row for row in assertions["intendedItiEvents"] if row["role"] == "Execution" and row["kind"] == "Trending"]
    require(any(instant(row["interval"]["startUtc"]) <= expected["OpeningSignal"]["EventNs"] < instant(row["interval"]["endExclusiveUtc"]) for row in intent),
            "Declared execution ITI window excludes the actual input-derived crossing")
    return {"Version": 1, "Gate": "IndependentMorningBullEconomicAssertionAdmission.v1", "Complete": True,
            "ExactCaseSha256": digest(case_bytes), "AssertionsSha256": digest(assertions_bytes),
            "OracleSha256": oracle_descriptor["sha256"], "NormalPricingProofSha256": proof_descriptor["sha256"],
            "EconomicInputProjectionSha256": derived["EconomicInputProjectionSha256"], "RequiredAssertionsVerified": len(specs),
            "Expected": expected, "ExpectedDerivedFromInputs": True, "ObservedFinancialOutputsRead": False,
            "RuntimeWitnessQualified": False, "CoverageValidated": False, "TradingAuthorized": False, "FullLifecycleQualified": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True, type=Path)
    parser.add_argument("--reference-root", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--pricing-proof", type=Path)
    parser.add_argument("--allow-declared-protocol-mismatch", action="store_true", help="Diagnostic derivation only; leaves descriptor correction mandatory")
    args = parser.parse_args()
    require(not args.output.exists(), "New immutable oracle output required")
    result = derive(args.package, args.reference_root, args.allow_declared_protocol_mismatch, args.pricing_proof)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"Status": result["Status"], "Expected": result["Expected"], "DescriptorCorrectionRequired": result["DescriptorCorrectionRequired"]}, indent=2))
