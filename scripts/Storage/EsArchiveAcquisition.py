"""File-first ES historical acquisition. Planning never uses a provider or database.

Monthly requests split at UTC day boundaries; ad hoc requests acquire only missing
intervals. Paid requests require an explicit cumulative cap, freshly checked before
each attempt. Original archives and research inputs are never rewritten.
"""
import argparse
import contextlib
import datetime as dt
from decimal import Decimal, InvalidOperation
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import sys

SECOND = 1_000_000_000
DAY = 86400 * SECOND
SCHEMAS = {"mbp-1": 1, "mbp-10": 2, "trades": 4, "definition": 9}
VERSION = "IFM.ES.ArchivePublication.v1"


def read_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def atomic_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".pending")
    with temporary.open("w", encoding="utf-8", newline="\n") as stream:
        json.dump(value, stream, indent=2, sort_keys=True)
        stream.write("\n")
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)


def sha(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def key(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def ns(text):
    match = re.fullmatch(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,9}))?(?:Z|\+00:00)", text)
    if not match:
        raise ValueError("Use an explicit UTC timestamp ending in Z or +00:00.")
    at = dt.datetime.strptime(match[1], "%Y-%m-%dT%H:%M:%S").replace(tzinfo=dt.timezone.utc)
    return int(at.timestamp()) * SECOND + int((match[2] or "").ljust(9, "0"))


def stamp(value):
    seconds, fraction = divmod(value, SECOND)
    return dt.datetime.fromtimestamp(seconds, dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S") + f".{fraction:09d}Z"


def money(value):
    try:
        amount = Decimal(str(value))
    except InvalidOperation as error:
        raise ValueError("Cost and approval cap must be finite nonnegative USD amounts.") from error
    if not amount.is_finite() or amount < 0:
        raise ValueError("Cost and approval cap must be finite nonnegative USD amounts.")
    return amount


def make_request(symbol, contract, schema, start, end):
    match = re.fullmatch(r"ES([HMUZ])(\d{1,2})", symbol)
    if not match or not re.fullmatch(r"ES20\d{6}", contract) or schema not in ("mbp-1", "trades", "definition"):
        raise ValueError("Select one exact ES outright raw symbol, application contract and supported schema.")
    expiry = dt.date.fromisoformat(contract[2:6] + "-" + contract[6:8] + "-" + contract[8:10])
    if expiry.month != {"H": 3, "M": 6, "U": 9, "Z": 12}[match[1]] or not str(expiry.year).endswith(match[2]):
        raise ValueError("Raw symbol year/month differs from the application contract.")
    if start <= 0 or start >= end:
        raise ValueError("A positive half-open UTC range is required.")
    return dict(dataset="GLBX.MDP3", symbols=symbol, stype_in="raw_symbol", schema=schema,
                start=stamp(start), end=stamp(end))


def provider_request(method, fields, post=False):
    # Reuse the existing authenticated Databento HTTP helper; its database entry
    # points are never called and importing it performs no provider operation.
    path = Path(__file__).resolve().parents[1] / "Databento" / "import_es_october_backtest.py"
    spec = importlib.util.spec_from_file_location("ifm_existing_databento_http", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.request(method, fields, post=post)


class ExternalValidator:
    """Explicit existing native verifier, not a provider client or SDK installer."""
    def __init__(self, executable):
        self.executable = str(Path(executable).resolve())
        if not Path(self.executable).is_file():
            raise ValueError("DBN validator executable is unavailable.")
        ready = subprocess.run([self.executable, "--capabilities"], capture_output=True, timeout=15, check=False)
        if ready.returncode or len(ready.stdout) > 65536:
            raise ValueError("DBN validator readiness failed before acquisition.")
        capabilities = json.loads(ready.stdout)
        if capabilities.get("Protocol") != "IFM.ES.ArchiveValidator.v1" or capabilities.get("Offline") is not True or not set(SCHEMAS).issubset(capabilities.get("Schemas", [])):
            raise ValueError("DBN validator does not advertise the required offline schema protocol.")

    def __call__(self, path):
        result = subprocess.run([self.executable, str(Path(path).resolve())], capture_output=True,
                                timeout=300, check=False)
        if result.returncode or len(result.stdout) > 16 * 1024 * 1024:
            raise ValueError("Native DBN verification failed; original file is retained.")
        return json.loads(result.stdout)


def validate_metadata(metadata, request):
    actual_schema = metadata.get("Schema")
    if isinstance(actual_schema, int):
        actual_schema = next((name for name, number in SCHEMAS.items() if number == actual_schema), None)
    if metadata.get("Dataset") != request["dataset"] or actual_schema != request["schema"]:
        raise ValueError("Actual DBN dataset/schema differs from the request.")
    if metadata.get("Partial") or metadata.get("NotFound") or metadata.get("Limit") is not None:
        raise ValueError("Partial, unresolved or record-limited archives cannot establish complete coverage.")
    if request["symbols"] not in metadata.get("Symbols", []):
        raise ValueError("Actual DBN metadata does not contain the selected exact raw symbol.")
    if int(metadata["StartNs"]) > ns(request["start"]) or int(metadata["EndNs"]) < ns(request["end"]):
        raise ValueError("Actual DBN metadata does not cover the declared interval.")
    if int(metadata.get("Records", -1)) < 0:
        raise ValueError("A completed native record scan is required, including verified empty archives.")
    return metadata


def publication_source(receipt_path, validator=None, metadata_override=None):
    receipt_path = Path(receipt_path)
    receipt = read_json(receipt_path)
    canonical = receipt.get("version") == VERSION
    request = receipt.get("request") if canonical else receipt.get("Parameters")
    path = Path(receipt.get("path") if canonical else receipt.get("Path", ""))
    if not path.is_absolute():
        path = receipt_path.parent / path
    elif not path.exists() and not canonical:
        # A copied legacy receipt retains its original absolute Path. A sibling
        # copy is reusable only after the same length/digest checks below.
        sibling = receipt_path.parent / path.name
        if sibling.is_file():
            path = sibling
    size = receipt.get("bytes") if canonical else receipt.get("Bytes")
    digest = receipt.get("sha256") if canonical else receipt.get("Sha256")
    if not isinstance(request, dict) or not digest or not path.is_file() or path.stat().st_size != size or sha(path) != digest.lower():
        raise ValueError("Selected local archive/receipt is incomplete, missing or changed.")
    request = {k: request[k] for k in ("dataset", "symbols", "stype_in", "schema", "start", "end")}
    if request["dataset"] != "GLBX.MDP3" or request["stype_in"] != "raw_symbol":
        raise ValueError("Select exact-symbol GLBX archive receipts; parent archives need an explicit mapping adapter.")
    metadata = (receipt.get("actualMetadata") if canonical else receipt.get("ActualMetadata")) or metadata_override
    if validator is not None:
        metadata = validate_metadata(validator(path), request)
    elif metadata is not None:
        validate_metadata(metadata, request)
    elif not (receipt.get("CompletedAtUtc") and receipt.get("ActualDbnVersion")
              and receipt.get("ActualMetadataSchema") == SCHEMAS.get(request["schema"])):
        raise ValueError("Local receipt needs explicit DBN metadata verification before reuse.")
    if canonical and receipt.get("publicationStatus") != "Complete":
        raise ValueError("Unpublished source cannot supply coverage.")
    return dict(path=str(path.resolve()), bytes=size, sha256=digest.lower(), request=request,
                actualSchema=request["schema"], actualMetadata=metadata, receipt=str(receipt_path.resolve()))


def compatible(requested, actual):
    return actual == requested or requested == "trades" and actual in ("mbp-1", "mbp-10") or requested == "mbp-1" and actual == "mbp-10"


def build_plan(request, contract, root, manifests=(), validator=None, validated_sources=()):
    root = Path(root).resolve()
    paths = list(map(Path, manifests))
    if root.exists():
        paths.extend(root.rglob("*.publication.json"))
    candidates = []
    seen = set()
    already_validated = {s["receipt"]: s.get("actualMetadata") for s in validated_sources}
    start, end = ns(request["start"]), ns(request["end"])
    for path in paths:
        for receipt_path in expand_manifest(path):
            receipt_path = Path(receipt_path).resolve()
            if str(receipt_path) in seen:
                continue
            seen.add(str(receipt_path))
            receipt = read_json(receipt_path)
            original = receipt.get("request") if receipt.get("version") == VERSION else receipt.get("Parameters")
            if not isinstance(original, dict):
                raise ValueError("Selected manifest is not an archive publication or legacy acquisition receipt.")
            if original["symbols"] != request["symbols"] or not compatible(request["schema"], original["schema"]):
                continue
            if ns(original["end"]) <= start or ns(original["start"]) >= end:
                continue
            candidates.append((receipt_path, original))
    cursor = start; selected = []; verified = {}
    # Deterministic source selection: longest existing range first at each cut.
    while cursor < end:
        available = [(path, r) for path, r in candidates if ns(r["start"]) <= cursor < ns(r["end"])]
        if not available:
            next_start = min((ns(r["start"]) for _, r in candidates if ns(r["start"]) > cursor), default=end)
            until = min(end, next_start)
            selected.append(dict(kind="Missing", start=stamp(cursor), end=stamp(until)))
        else:
            path, _ = sorted(available, key=lambda item: (-ns(item[1]["end"]), str(item[0])))[0]
            if str(path) not in verified:
                verified[str(path)] = publication_source(path, validator, already_validated.get(str(path)))
            source = verified[str(path)]
            until = min(end, ns(source["request"]["end"]))
            selected.append(dict(kind="Reuse", start=stamp(cursor), end=stamp(until), source=source))
        cursor = until
    missing = []
    for selection in selected:
        if selection["kind"] != "Missing":
            continue
        cursor, until = ns(selection["start"]), ns(selection["end"])
        while cursor < until:
            boundary = min(until, (cursor // DAY + 1) * DAY)
            missing.append(dict(request, start=stamp(cursor), end=stamp(boundary)))
            cursor = boundary
    return dict(version="IFM.ES.ArchivePlan.v1", request=request, contract=contract, root=str(root),
                planId=key(dict(request=request, contract=contract)), selections=selected, missing=missing)


def expand_manifest(path):
    value = read_json(path)
    if value.get("version") in ("IFM.ES.ArchiveManifest.v1", "IFM.ES.ArchiveAcquisition.v1", "IFM.ES.ArchivePlan.v1"):
        rows = value.get("receipts", []) if value.get("version") != "IFM.ES.ArchivePlan.v1" else [
            item["source"]["receipt"] for item in value["selections"] if item["kind"] == "Reuse"]
        for row in rows:
            p = Path(row)
            yield p if p.is_absolute() else path.parent / p
    else:
        yield path


def estimate(plan, request_fn=provider_request):
    rows = []
    for request in plan["missing"]:
        with request_fn("metadata.get_cost", request) as response:
            cost = money(response.read().decode())
        rows.append(dict(request=request, costUsd=str(cost)))
    return dict(planId=plan["planId"], estimates=rows, totalCostUsd=str(sum((money(r["costUsd"]) for r in rows), Decimal(0))))


def own_root(root):
    root = Path(root).resolve()
    marker = root / ".archive-root.json"
    if root.exists() and any(root.iterdir()) and not marker.is_file():
        raise ValueError("Use a new empty acquisition root; existing research/baseline directories are read-only inputs.")
    if marker.is_file() and read_json(marker).get("version") != "IFM.ES.ArchiveRoot.v1":
        raise ValueError("Acquisition root marker differs.")
    root.mkdir(parents=True, exist_ok=True)
    if not marker.exists():
        atomic_json(marker, dict(version="IFM.ES.ArchiveRoot.v1"))
    return root


@contextlib.contextmanager
def root_lease(root):
    """One local acquisition owner; no distributed coordinator or stale-lock deletion."""
    with (root / ".acquisition.lock").open("a+b") as stream:
        if stream.tell() == 0:
            stream.write(b"0"); stream.flush()
        stream.seek(0)
        if os.name == "nt":
            import msvcrt
            try:
                msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
            except OSError as error:
                raise ValueError("Another acquisition owner holds this root; no request was sent.") from error
            try:
                yield
            finally:
                stream.seek(0); msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)
        else:
            import fcntl
            try:
                fcntl.flock(stream.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
            except OSError as error:
                raise ValueError("Another acquisition owner holds this root; no request was sent.") from error
            try:
                yield
            finally:
                fcntl.flock(stream.fileno(), fcntl.LOCK_UN)


def acquire(plan, approved_cost_cap_usd="0", validator=None, request_fn=provider_request):
    cap = money(approved_cost_cap_usd)
    if not plan["missing"]:
        ledger = Path(plan["root"]) / ".acquisition" / plan["planId"]
        spent = sum((money(read_json(p)["reservedCostUsd"]) for p in ledger.glob("*.attempt.json")), Decimal(0))
        return acquisition_result(plan, spent, [])
    if plan["missing"] and validator is None:
        raise ValueError("Supply the existing native DBN validator before acquisition; no provider request was made.")
    root = own_root(plan["root"])
    with root_lease(root):
        # Another owner may have published after this plan was produced. Refresh
        # under the lock before estimating/charging, retaining original metadata
        # qualification while rechecking file bytes rather than rescanning DBN.
        selected = [item["source"] for item in plan["selections"] if item["kind"] == "Reuse"]
        refreshed = build_plan(plan["request"], plan["contract"], root,
            [source["receipt"] for source in selected], validated_sources=selected)
        return acquire_owned(refreshed, root, cap, validator, request_fn)


def acquire_owned(plan, root, cap, validator, request_fn):
    ledger = root / ".acquisition" / plan["planId"]
    ledger.mkdir(parents=True, exist_ok=True)
    spent = sum((money(read_json(p)["reservedCostUsd"]) for p in ledger.glob("*.attempt.json")), Decimal(0))
    if spent > cap:
        raise ValueError("Approval cap is below the already reserved/attempted amount.")
    results = []
    for request in plan["missing"]:
        identity = key(request)
        at = ledger / (identity + ".attempt.json")
        folder = root / request["symbols"] / request["schema"] / request["start"][:7]
        name = request["start"].replace(":", "").replace("-", "") + "--" + request["end"].replace(":", "").replace("-", "")
        target = folder / (name + ".dbn.zst")
        receipt_path = target.with_suffix(target.suffix + ".publication.json")
        previous = read_json(at) if at.exists() else None
        if receipt_path.exists():
            results.append(publication_source(receipt_path)); continue
        pending = target.with_suffix(target.suffix + ".pending")
        if previous and previous["state"] in ("Validated", "Downloaded", "Published"):
            available = target if target.exists() else pending
            if not available.is_file() or available.stat().st_size != previous["bytes"] or sha(available) != previous["sha256"]:
                raise ValueError("Validated acquisition differs from its saved publication state; no reacquisition attempted.")
            metadata = validate_metadata(validator(available), request)
            if not target.exists():
                os.rename(available, target)
            publish_receipt(receipt_path, target, request, metadata, previous["reservedCostUsd"])
            previous["state"] = "Published"; atomic_json(at, previous)
            results.append(publication_source(receipt_path)); continue
        if previous and money(previous["reservedCostUsd"]) > 0:
            raise ValueError("An earlier paid attempt is unresolved; reconcile it before any retry.")
        if target.exists():
            raise ValueError("Unpublished archive conflicts with this request; retained for explicit inspection.")
        # Refuse overlapping unresolved paid attempts, even when a new plan narrows the requested range.
        for other in (root / ".acquisition").rglob("*.attempt.json"):
            old = read_json(other); old_request = old["request"]
            if old.get("state") != "Published" and money(old["reservedCostUsd"]) > 0 and old_request["symbols"] == request["symbols"] and old_request["schema"] == request["schema"] and ns(old_request["start"]) < ns(request["end"]) and ns(old_request["end"]) > ns(request["start"]):
                raise ValueError("An overlapping paid request has an unresolved outcome; automatic reacquisition is blocked.")
        with request_fn("metadata.get_cost", request) as response:
            cost = money(response.read().decode())
        if spent + cost > cap:
            raise ValueError(f"Fresh estimate USD {cost} exceeds remaining approved cap USD {cap - spent}; nothing downloaded for this interval.")
        folder.mkdir(parents=True, exist_ok=True)
        attempt = dict(request=request, reservedCostUsd=str(cost), state="Started")
        atomic_json(at, attempt)  # Reserve before a potentially charged request, including lost-response failures.
        spent += cost
        fields = dict(request, encoding="dbn", compression="zstd", stype_out="instrument_id")
        with request_fn("timeseries.get_range", fields, post=True) as response, pending.open("wb") as output:
            expected = response.headers.get("Content-Length") if hasattr(response, "headers") else None
            count = 0
            while block := response.read(1024 * 1024):
                output.write(block); count += len(block)
            output.flush(); os.fsync(output.fileno())
        if count == 0 or expected is not None and count != int(expected):
            raise ValueError("Incomplete HTTP body; pending bytes are retained and not published.")
        metadata = validate_metadata(validator(pending), request)
        attempt.update(state="Validated", bytes=target.with_suffix(target.suffix + ".pending").stat().st_size,
                       sha256=sha(pending))
        atomic_json(at, attempt)
        if target.exists():
            raise ValueError("Immutable target appeared during acquisition; pending data retained.")
        os.rename(pending, target)
        attempt["state"] = "Downloaded"; atomic_json(at, attempt)
        publish_receipt(receipt_path, target, request, metadata, str(cost))
        attempt["state"] = "Published"; atomic_json(at, attempt)
        results.append(publication_source(receipt_path))
    return acquisition_result(plan, spent, results)


def acquisition_result(plan, spent, publications):
    reused = [item for item in plan["selections"] if item["kind"] == "Reuse"]
    receipts = list(dict.fromkeys([item["source"]["receipt"] for item in reused] + [p["receipt"] for p in publications]))
    return dict(version="IFM.ES.ArchiveAcquisition.v1", request=plan["request"], contract=plan["contract"],
                root=plan["root"], planId=plan["planId"], reservedCostUsd=str(spent), publications=publications,
                reusedSources=reused, receipts=receipts, researchIndependent=True)


def publish_receipt(receipt_path, target, request, metadata, cost):
    atomic_json(receipt_path, dict(version=VERSION, path=target.name, bytes=target.stat().st_size,
        sha256=sha(target), request=request, actualMetadata=metadata, records=int(metadata["Records"]),
        publicationStatus="Complete", reservedCostUsd=str(cost)))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("plan", "estimate", "acquire", "verify"))
    parser.add_argument("--symbol", required=True)
    parser.add_argument("--contract", required=True)
    parser.add_argument("--schema", choices=("mbp-1", "trades", "definition"), default="mbp-1")
    parser.add_argument("--month")
    parser.add_argument("--start")
    parser.add_argument("--end")
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--manifest", type=Path, action="append", default=[])
    parser.add_argument("--validator", type=Path)
    parser.add_argument("--approved-cost-cap-usd", default="0")
    args = parser.parse_args(argv)
    if args.month:
        if args.start or args.end or not re.fullmatch(r"\d{4}-\d\d", args.month):
            parser.error("Use either --month YYYY-MM or --start/--end.")
        first = dt.datetime.strptime(args.month, "%Y-%m").replace(tzinfo=dt.timezone.utc)
        after = dt.datetime(first.year + (first.month == 12), first.month % 12 + 1, 1, tzinfo=dt.timezone.utc)
        start, end = int(first.timestamp()) * SECOND, int(after.timestamp()) * SECOND
    else:
        if not args.start or not args.end:
            parser.error("--start and --end are required for an ad hoc request.")
        start, end = ns(args.start), ns(args.end)
    if end > int(dt.datetime.now(dt.timezone.utc).timestamp()) * SECOND:
        raise ValueError("Only completed historical intervals can be acquired.")
    request = make_request(args.symbol, args.contract, args.schema, start, end)
    validator = ExternalValidator(args.validator) if args.validator else None
    plan = build_plan(request, args.contract, args.root, args.manifest, validator)
    if args.command == "plan":
        result = plan
    elif args.command == "estimate":
        result = dict(plan=plan, estimate=estimate(plan))
    elif args.command == "verify":
        if validator is None:
            raise ValueError("Explicit DBN validator is required for record-level verification.")
        result = dict(plan=plan, verifiedSources=len([s for s in plan["selections"] if s["kind"] == "Reuse"]))
    else:
        result = acquire(plan, args.approved_cost_cap_usd, validator)
    print(json.dumps(result, indent=2, sort_keys=True))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (ValueError, OSError, KeyError, subprocess.SubprocessError) as error:
        print(f"Acquisition stopped: {type(error).__name__}: {error}", file=sys.stderr)
        raise SystemExit(1)
