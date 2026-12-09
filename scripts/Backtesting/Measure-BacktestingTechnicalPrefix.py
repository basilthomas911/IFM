"""Explicit public five-second technical measurement, never trading acceptance.

Invoking this collector deliberately Starts one isolated run. It never changes
the catalog, data, policies or strategy verifier. A successful report says only
Measured and requires completed/drained/reconciled zero-order evidence. Current
public stack ownership remains enforced by the controller.
"""
import argparse
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid


def module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


prefix = module("technical_prefix_builder", "Build-TechnicalReplayPrefix.py")
SCOPE = prefix.SCOPE
require = prefix.require
ZERO_COUNTS = {"TradeOrders", "OrderExecutions", "ExecutionFills", "EstablishedTrades", "Positions",
               "PortfolioOrders", "AcceptedOrders", "ScopedTradeOrders", "ScopedPortfolioOrders"}
SUBSCRIPTION_ZERO_COUNTS = {"observedbusinessauthorities", "expectedworkflows", "expectedorders", "expectedpositions",
    "unknownauthorities", "activebusinessleases", "pendinghandoffs", "pendingprojectionevents", "pendingoutbox",
    "rejectedprojectionevents"}


def lower(value):
    if isinstance(value, dict):
        result = {}
        for key, item in value.items():
            require(key.lower() not in result, "Case-ambiguous response")
            result[key.lower()] = lower(item)
        return result
    return [lower(item) for item in value] if isinstance(value, list) else value


def equal_number(left, right):
    try:
        return Decimal(str(left)) == Decimal(str(right))
    except Exception:
        return False


def guid(value):
    try:
        return isinstance(value, str) and uuid.UUID(value).int != 0
    except ValueError:
        return False


def package_snapshot(config):
    """Read actual bounded packages. No compilation, packaging or publication."""
    worker = Path(config["WorkerExecutablePath"])
    require(worker.is_absolute(), "Absolute configured worker required")
    worker_root = Path(config.get("WorkerAssemblyPath") or worker).parent
    host_root = Path(config["StateRoot"]) / "launcher" / "Host"
    entries = {"WorkerExecutable": worker}
    required = {"TomasAI.IFM.Application.Backtesting.Worker.dll", "TomasAI.IFM.Application.Backtesting.RunHost.dll",
                "TomasAI.IFM.Application.Api.Server.Core.dll", "TomasAI.IFM.Application.Storage.dll",
                "TomasAI.IFM.Application.Backtesting.Control.dll"}
    for role, root in (("Worker", worker_root), ("Host", host_root)):
        files = sorted(root.glob("TomasAI.IFM.*.dll"))
        require(5 <= len(files) <= 256 and (role != "Worker" or required <= {p.name for p in files}),
                "Required actual managed packages missing")
        for path in files:
            entries[role + "/" + path.name] = path
            entries[role + "/" + path.with_suffix(".pdb").name] = path.with_suffix(".pdb")
    if config.get("UiExecutablePath"):
        entries["UiExecutable"] = Path(config["UiExecutablePath"])
    total = 0
    result = []
    for role, path in entries.items():
        require(path.is_absolute() and path.is_file(), "Actual package/PDB missing")
        size = path.stat().st_size
        total += size
        require(0 < size <= 512 * 1024 * 1024 and total <= 2 * 1024 * 1024 * 1024, "Package byte bound exceeded")
        digest = hashlib.sha256()
        with path.open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(block)
        result.append({"Role": role, "Path": str(path), "Bytes": size, "Sha256": digest.hexdigest()})
    return result


def native_snapshot(dataset):
    reference = dataset["ReplayExecutable"]; path = Path(reference["Path"])
    require(path.is_absolute() and 0 < reference["Bytes"] <= 64 * 1024 * 1024, "Bounded pinned native executable required")
    raw = path.read_bytes()
    require(len(raw) == reference["Bytes"] and prefix.sha(raw) == reference["Sha256"], "Actual pinned native executable differs")
    return {"Role": "NativeReplayExecutable", **reference}


def validate_window_receipt(value, accepted, executable):
    require(type(value.get("Version")) is int and value["Version"] == 1
            and value.get("RunId") == accepted["runid"] and type(value.get("Generation")) is int
            and value["Generation"] == accepted["generation"]
            and value.get("ExecutableSha256") == executable["Sha256"] and value.get("ProviderFree") is True
            and value.get("SupportsArchiveWindow") is True, "Actual range-capable native process receipt required")


class Control:
    def __init__(self, config):
        port = config["Port"]
        require(type(port) is int and 1 <= port <= 65535, "Explicit loopback controller port required")
        token = Path(config["ControlTokenPath"]).read_text().strip()
        require(re.fullmatch("[a-f0-9]{64}", token) is not None, "Private controller capability required")
        self.base = f"http://127.0.0.1:{port}/api/backtesting"
        self.headers = {"Authorization": "Bearer " + token}
        class NoRedirect(urllib.request.HTTPRedirectHandler):
            def redirect_request(self, req, fp, code, msg, headers, newurl):
                raise ValueError("Controller redirects are forbidden")
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def call(self, path, body=None):
        require(path.startswith("/") and ".." not in path and "?" not in path, "Fixed controller route required")
        data = None if body is None else json.dumps(body, separators=(",", ":")).encode()
        request = urllib.request.Request(self.base + path, data=data,
            headers={**self.headers, "Content-Type": "application/json"}, method="GET" if body is None else "POST")
        with self.opener.open(request, timeout=30) as response:
            raw = response.read(32 * 1024 * 1024 + 1)
        require(len(raw) <= 32 * 1024 * 1024, "Control response exceeds bound")
        return json.loads(raw, object_pairs_hook=prefix.pairs)


def validate_accepted(accepted, retry, input_value):
    first, second = lower(accepted), lower(retry)
    require(guid(first.get("runid")) and type(first.get("generation")) is int and first["generation"] > 0,
            "Actual accepted run identity required")
    for key in ("runid", "generation", "requestsha256", "targetregistrysha256", "operationid"):
        require(first.get(key) == second.get(key), "Start retry changed accepted identity")
    require(first.get("operationid") == input_value["OperationId"] and prefix.hash_value(first.get("requestsha256"))
            and prefix.hash_value(first.get("targetregistrysha256")), "Accepted operation/hash mismatch")
    return first


def validate_terminal(output, accepted, input_value, proof, packages_before, packages_after, zero_audit, expected_settings):
    require(proof.get("Scope") == SCOPE and proof.get("SourceEvidenceKind") == "Historical"
            and proof.get("StrategyAcceptanceQualified") is False,
            "Explicit technical scope required")
    require(packages_before == packages_after and packages_before, "Actual runtime packages changed")
    out = lower(output); run = out.get("run") or {}; completion = out.get("completion") or {}
    require(out.get("effectivesettings") == lower(expected_settings), "Effective frozen costs/settings changed")
    for key in ("runid", "generation", "requestsha256", "targetregistrysha256"):
        require(run.get(key) == accepted.get(key) and completion.get(key) == accepted.get(key), "Terminal identity fenced")
    require(run.get("operationid") == accepted.get("operationid"), "Accepted start operation differs")
    replay_operation = module("technical_zero_orders", "Read-BacktestingTechnicalZeroOrders.py").replay_operation_id(
        accepted["runid"], accepted["generation"], accepted["targetregistrysha256"])
    require(completion.get("operationid") == replay_operation, "Canonical replay effect operation differs")
    require(run.get("stage") == "Completed" and run.get("isterminal") is True
            and completion.get("outcome") == "Completed", "Completed technical run required")
    require(all(completion.get(key) is True for key in ("admissionstopped", "causalworkdrained", "financialreconciled")),
            "Drained and financially reconciled completion required")
    actual_input = out.get("effectiveinput") or {}
    for key, value in input_value.items():
        current = actual_input.get(key.lower())
        require(equal_number(current, value) if key == "InitialCapitalUsd" else current == value, "Effective input changed: " + key)
    require(input_value["SourceManifestSha256"] == proof["DerivedDataset"]["Sha256"]
            and input_value["StrategyPresetSha256"] == proof["StrategyPreset"]["Sha256"], "Frozen source/preset differs")
    results = out.get("results") or {}; financial = results.get("financial") or {}; replay = results.get("replay") or {}
    subscriptions = results.get("subscriptions") or {}
    require(type(subscriptions.get("version")) is int and subscriptions["version"] == 1
            and subscriptions.get("reconciled") is True and subscriptions.get("differences") == [],
            "Explicit successful subscription reconciliation required")
    require(all(type(subscriptions.get(key)) is int and subscriptions[key] == 0 for key in SUBSCRIPTION_ZERO_COUNTS),
            "Technical zero-trading subscription counts must be explicit zeros, including rejected sources")
    require(financial.get("reconciled") is True and not financial.get("differences"), "Financial evidence failed")
    for key in ("brokerfills", "establishedtrades", "closedtrades", "openpositions", "heldcapacityrows", "workingcapacityrows", "positioncapacityrows"):
        require(type(financial.get(key)) is int and financial[key] == 0, "Nonzero/missing trading count: " + key)
    for key in ("grosspnlusd", "commissionsusd", "netpnlusd", "marginheldusd", "cashfundingreservedusd", "fundingabovemarginusd", "financialmarginreservedusd"):
        require(equal_number(financial.get(key), 0), "Nonzero/missing trading amount: " + key)
    require(financial.get("strategytrades") == [] and equal_number(financial.get("ledgercashusd"), input_value["InitialCapitalUsd"])
            and equal_number(financial.get("emulatorcashusd"), input_value["InitialCapitalUsd"]), "Technical cash/trade evidence differs")
    capital = financial.get("capitalaudit") or {}
    require(capital.get("verified") is True and type(capital.get("capitaljournalcount")) is int
            and type(capital.get("journalcount")) is int and capital["capitaljournalcount"] == 1 and capital["journalcount"] == 1
            and equal_number(capital.get("capitalcashusd"), input_value["InitialCapitalUsd"]), "Exactly one unchanged capital journal required")
    require(replay.get("stopped") is False and prefix.ticks(replay.get("endedatutc")) == prefix.ticks(proof["BusinessExclusiveEndUtc"])
            and type(replay.get("inputframes")) is int and replay["inputframes"] > 0
            and type(replay.get("timerframes")) is int and replay["timerframes"] >= 0, "Exact complete technical range/counts required")
    performance = results.get("performance") or {}
    require(performance.get("phase") == "ReplayThroughCausalDrain" and performance.get("excludesstartupandwarmup") is True
            and performance.get("includesconcurrentobserver") is True, "Explicit physical performance scope required")
    for key in ("replaywallmilliseconds", "processcpumilliseconds", "managedallocatedbytes", "throughreconciliationandarchivewallmilliseconds"):
        require(key in performance and Decimal(str(performance[key])).is_finite() and Decimal(str(performance[key])) >= 0,
                "Invalid performance measurement")
    require(performance["replaywallmilliseconds"] > 0
            and performance["throughreconciliationandarchivewallmilliseconds"] >= performance["replaywallmilliseconds"], "Invalid measured chronology")
    require(zero_audit.get("Verified") is True and zero_audit.get("RunId") == accepted["runid"]
            and zero_audit.get("Generation") == accepted["generation"]
            and zero_audit.get("RequestSha256") == accepted["requestsha256"]
            and zero_audit.get("TargetRegistrySha256") == accepted["targetregistrysha256"], "Independent actual zero-order audit required")
    counts = zero_audit.get("Counts")
    require(isinstance(counts, dict) and ZERO_COUNTS <= set(counts)
            and all(type(counts[key]) is int and counts[key] == 0 for key in ZERO_COUNTS), "Actual zero-order counts required")
    return {"Version": 1, "Scope": SCOPE, "SourceEvidenceKind": "Historical", "Result": "Measured",
            "StrategyAcceptanceQualified": False, "P4P7TradingAcceptance": False,
            "Input": input_value, "Accepted": accepted, "Performance": results["performance"],
            "Replay": results["replay"], "Financial": results["financial"], "ZeroOrderAudit": zero_audit,
            "Subscriptions": results["subscriptions"],
            "RuntimePackages": packages_before, "TerminalPackagesVerified": True,
            "Limitations": ["Five-second technical workload only, outside unchanged strategy entry windows.",
                "Not historical profitability, strategy roundtrip acceptance, or a full-session throughput forecast.",
                "Managed worker CPU/allocation includes in-worker observer and excludes separate Rust/UI/controller costs.",
                "Cold verification/import/warmup is excluded from ReplayThroughCausalDrain and retained separately."],
            "PaidData": False, "LiveOrders": False}


def wait_joined_output(client, accepted, deadline, *, monotonic=time.monotonic, sleep=time.sleep):
    """Terminal persistence can precede supervisor join. Keep the original
    physical deadline and fetch output only after the actual owner is absent.
    """
    while True:
        require(monotonic() < deadline, "Physical technical worker-join deadline expired")
        status = lower(client.call("/status"))
        require(status.get("currentrun", {}).get("runid") == accepted["runid"], "Joined current run changed")
        if status.get("worker") is None and status.get("activerun") is None:
            require(monotonic() < deadline, "Physical technical worker-join deadline expired")
            return client.call("/runs/" + accepted["runid"] + "/output"), status
        sleep(min(1, max(0, deadline - monotonic())))


def collect(config_path, provenance_path, capital, report_path, timeout, *, control_factory=Control,
            packages=package_snapshot, zero_reader=None):
    _, config = prefix.read(config_path)
    proof, dataset, preset = prefix.verify_provenance(provenance_path)
    report = Path(report_path); state = Path(config["StateRoot"])
    require(state.is_absolute(), "Absolute dedicated StateRoot required")
    state = state.resolve()
    require(report.is_absolute() and report.resolve().is_relative_to(state / "qualification") and not report.exists(),
            "New dedicated qualification report required")
    amount = Decimal(str(capital))
    require(amount.is_finite() and amount > 0 and amount == amount.quantize(Decimal(".01"))
            and Decimal(str(float(amount))) == amount, "Exact positive USD capital required")
    require(30 <= timeout <= 86400, "Bounded physical qualification deadline required")
    client = control_factory(config); before = packages(config) + [native_snapshot(dataset)]
    status = lower(client.call("/status"))
    require(status.get("mode") == "Backtesting" and status.get("bootstrapready") is True and status.get("canstart") is True,
            "Exclusive ready Backtesting controller required")
    choices = lower(client.call("/inputs"))
    selected = [c for c in choices if c.get("sourcemanifestsha256") == proof["DerivedDataset"]["Sha256"]
                and c.get("strategypresetsha256") == proof["StrategyPreset"]["Sha256"]]
    require(len(selected) == 1 and selected[0].get("name") == proof.get("CatalogChoiceName", prefix.NAME)
            and selected[0].get("firstdate") == dataset["ValueDate"] == selected[0].get("lastdate"),
            "Exact reviewed technical-only catalog choice required")
    value = {"OperationId": str(uuid.uuid4()), "StartDate": dataset["ValueDate"], "EndDateInclusive": dataset["ValueDate"],
             "InitialCapitalUsd": float(amount), "SourceManifestSha256": proof["DerivedDataset"]["Sha256"],
             "StrategyPresetSha256": proof["StrategyPreset"]["Sha256"]}
    accepted = None
    output = None
    terminal_status = None
    try:
        first = client.call("/start", value); retry = client.call("/start", value)
        accepted = validate_accepted(first, retry, value)
        deadline = time.monotonic() + timeout
        while True:
            current = lower(client.call("/runs/" + accepted["runid"]))
            require(all(current.get(key) == accepted[key] for key in ("runid", "generation", "requestsha256", "targetregistrysha256")),
                    "Current attempt changed")
            if current.get("isterminal") is True:
                break
            require(time.monotonic() < deadline, "Physical technical measurement deadline expired")
            time.sleep(1)
        output, terminal_status = wait_joined_output(client, accepted, deadline)
        invocation_path = state / "control" / "workers" / uuid.UUID(accepted["runid"]).hex / "invocation.json"
        _, invocation = prefix.read(invocation_path)
        if zero_reader is None:
            zero_reader = module("technical_zero_orders", "Read-BacktestingTechnicalZeroOrders.py").audit
        zero = zero_reader(config, invocation, output)
        native_receipt = None
        if "RuntimeEngineVariant" in proof:
            require(zero.get("Verified") is True, "Actual target audit required before native receipt")
            receipt_path = Path(invocation["MutableDirectory"]).resolve() / "market-data-process.json"
            require(receipt_path.is_relative_to(state / "runs"), "Native receipt escaped run-owned storage")
            receipt_raw, native_receipt = prefix.read(receipt_path, 65536)
            validate_window_receipt(native_receipt, accepted, dataset["ReplayExecutable"])
            native_receipt = {"Path": str(receipt_path), "Sha256": prefix.sha(receipt_raw), "Receipt": native_receipt}
        result = validate_terminal(output, accepted, value, proof, before, packages(config) + [native_snapshot(dataset)], zero, preset)
        result.update({"ProvenancePath": str(Path(provenance_path).resolve()), "IdempotentStartRetry": True,
                       "RuntimePackagesBefore": before, "OriginalControllerOutput": output,
                       "OriginalControllerTerminalStatus": terminal_status, "NativeProcessEvidence": native_receipt})
    except Exception as error:
        result = {"Version": 1, "Scope": SCOPE, "Result": "Failed", "StrategyAcceptanceQualified": False,
                  "ErrorType": type(error).__name__, "Error": str(error), "Accepted": accepted,
                  "RuntimePackagesBefore": before, "ProvenancePath": str(Path(provenance_path).resolve()),
                  "OriginalControllerOutput": output, "OriginalControllerTerminalStatus": terminal_status,
                  "PaidData": False, "LiveOrders": False}
        if accepted:
            try:
                current = lower(client.call("/runs/" + accepted["runid"]))
                if current.get("isterminal") is not True and current.get("generation") == accepted["generation"]:
                    result["SafetyStop"] = client.call("/stop", {"RunId": accepted["runid"], "Generation": accepted["generation"],
                        "ExpectedRevision": current["revision"], "OperationId": str(uuid.uuid4())})
            except Exception as stop_error:
                result["StopRequiresReconciliation"] = type(stop_error).__name__
        with report.open("x", encoding="utf-8") as stream:
            json.dump(result, stream, indent=2)
        raise
    with report.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2)
    return result


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("configuration", "provenance", "initial-capital-usd", "report"):
        p.add_argument("--" + key, required=True)
    p.add_argument("--physical-timeout-seconds", type=int, default=1800)
    a = p.parse_args()
    result = collect(a.configuration, a.provenance, a.initial_capital_usd, a.report, a.physical_timeout_seconds)
    print(json.dumps({"Scope": result["Scope"], "Result": result["Result"], "StrategyAcceptanceQualified": False}))


if __name__ == "__main__":
    main()
