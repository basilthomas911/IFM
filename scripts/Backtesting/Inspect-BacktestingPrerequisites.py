"""Read-only P0 inventory. Never downloads data, starts workers or changes stores."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
from datetime import datetime, timezone
from pathlib import Path
from urllib.request import HTTPError, urlopen

ROOT = Path(__file__).resolve().parents[2]


def storage_boundary(authenticator: str | None, authorizer: str | None) -> dict:
    """Configuration can disprove isolation; it cannot certify a role's permissions."""
    failures = []
    for name, value in [("authenticator", authenticator), ("authorizer", authorizer)]:
        if not value:
            failures.append(f"Scylla {name} could not be established.")
        elif value.rsplit(".", 1)[-1].lower().startswith("allowall"):
            failures.append(f"Scylla {name}={value}: no restricted keyspace boundary is enforced.")
    return {"Status": "Blocked" if failures else "PermissionProofRequired",
            "Authenticator": authenticator, "Authorizer": authorizer,
            "BlockingFacts": failures,
            "RestrictedCredentialProbe": "NotRun; configuration alone is not permission evidence",
            "CanAdmitDestructiveReset": False}


def read_storage_boundary(container: str) -> dict:
    # Only these two nonsecret settings are requested; never dump credentials/configuration.
    # SELECT JSON on this virtual table produces malformed escaping in current cqlsh.
    # Match only these two simple class-name values in the ordinary noncolored table.
    raw = command("docker", "exec", container, "cqlsh", "--no-color", "-e",
                  "SELECT name,value FROM system.config WHERE name IN ('authenticator','authorizer');")
    values = {}
    for line in raw.splitlines():
        row = re.fullmatch(r'\s*(authenticator|authorizer)\s*\|\s*"?([A-Za-z0-9_.]+)"?\s*', line)
        if row:
            values[row[1]] = row[2]
    return storage_boundary(values.get("authenticator"), values.get("authorizer"))


def digest(path: Path) -> str:
    value = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(4 * 1024 * 1024), b""):
            value.update(chunk)
    return value.hexdigest()


def command(*args: str) -> str:
    return subprocess.run(args, cwd=ROOT, text=True, check=True, capture_output=True).stdout.strip()


def inspect(output: Path, verify_archive: str | None, scylla_container: str = "ifm-scylladb") -> dict:
    status = command("git", "status", "--porcelain=v1")
    files = [line[3:] for line in status.splitlines() if line[3:] and (ROOT / line[3:]).is_file()]
    interfaces = sorted((ROOT / "TomasAI.IFM.Application.MarketData/Contracts").glob("IMarketDataApi*.cs"))
    api = []
    for path in interfaces:
        # Source inventory, not an assertion that every candidate has been implemented.
        for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
            if re.search(r"\b(?:Task|ValueTask|bool|void|I[A-Z]\w*|MarketData\w+)\b.*(?:\(|=>)", line):
                api.append({"Path": str(path.relative_to(ROOT)), "Line": number, "Source": line.strip(),
                            "Disposition": "RequiresCurrentContractReview"})
    archive_path = ROOT / ".test-results/es-orderflow-mbp10-v1/archive-verification.json"
    archive = json.loads(archive_path.read_text(encoding="utf-8-sig"))
    archive_rows = []
    for row in archive["Archives"]:
        if "ArchivePath" not in row:
            if row.get("Status") != "Empty" or row.get("MarketRecords") != 0:
                raise ValueError(f"Archive lacks required provenance: {row.get('Date')}")
            archive_rows.append({"Date": row["Date"], "PreviouslyVerified": row["Status"],
                                 "ArchiveNotExpected": True})
            continue
        path = Path(row["ArchivePath"])
        item = {"Date": row["Date"], "Path": str(path), "PreviouslyVerified": row["Status"],
                "Exists": path.is_file(), "ExpectedSha256": row["ArchiveSha256"],
                "Bytes": path.stat().st_size if path.is_file() else None}
        if row["Date"] == verify_archive:
            item["CurrentSha256"] = digest(path)
            item["CurrentHashMatches"] = item["CurrentSha256"] == item["ExpectedSha256"]
            if not item["CurrentHashMatches"]:
                raise ValueError(f"Historical archive checksum mismatch: {path}")
        archive_rows.append(item)
    if verify_archive and not any(row["Date"] == verify_archive for row in archive_rows):
        raise ValueError(f"Selected archive date is absent: {verify_archive}")
    try:
        with urlopen("http://localhost:22543/health/ready", timeout=5) as response:
            health = json.load(response)
    except HTTPError as error:
        health = json.load(error)
    except OSError as error:
        health = {"status": "Unavailable", "reason": str(error)}
    existing = json.loads((ROOT / ".test-results/es-daily-three-strategy-implementation/final-qualification.json").read_text(encoding="utf-8-sig"))
    try:
        boundary = read_storage_boundary(scylla_container)
    except (subprocess.CalledProcessError, ValueError, KeyError) as error:
        boundary = storage_boundary(None, None)
        boundary["ProbeErrorType"] = type(error).__name__
    report = {
        "ObservedUtc": datetime.now(timezone.utc).isoformat(),
        "PlanVersion": "0.4", "Scope": "P0ReadOnlyInventory", "RepositoryHead": command("git", "rev-parse", "HEAD"),
        "SelectedSdk": command("dotnet", "--version"), "ApplicationTarget": "net11.0 (candidate; qualification required)",
        "PreExistingChanges": [{"Path": name, "Sha256": digest(ROOT / name)} for name in files],
        "DevelopmentBaseline": {"Status": health["status"], "Failures": [
            {"Name": name, "Status": row["status"], "Reason": row.get("description")}
            for name, row in health.get("entries", {}).items() if row["status"] != "Healthy"]},
        "MarketDataApiSourceCandidates": api,
        "LocalEsMbp10": {"ManifestSha256": digest(archive_path), "Archives": archive_rows},
        "ExistingStrategyQualification": {"Status": existing["Status"],
            "AutomaticRoundTrips": existing["NormalAutomaticRoundTrips"] + existing["AdditionalAutomaticRoundTrips"],
            "CanQualifyNewBacktestingProduct": False},
        "P1StorageIsolationGate": boundary,
        "RemainingP0Gates": ["Current API capability disposition", "Exact causal strategy/reference/warmup fixture manifest",
                              "Per-policy executable quote and trigger qualification", "Restricted storage and transport boundary proof"],
        "PaidDataRequested": False, "LiveOrders": False, "DevelopmentMutated": False,
    }
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--verify-archive-date", help="Rehash one selected local DBN archive; no acquisition.")
    parser.add_argument("--scylla-container", default="ifm-scylladb")
    parser.add_argument("--require-storage-isolation", action="store_true", help="Refuse without a proven restricted reset boundary.")
    args = parser.parse_args()
    report = inspect(args.output.resolve(), args.verify_archive_date, args.scylla_container)
    print(json.dumps({"Report": str(args.output), "DevelopmentBaseline": report["DevelopmentBaseline"],
                      "Archives": len(report["LocalEsMbp10"]["Archives"]),
                      "ApiSourceCandidates": len(report["MarketDataApiSourceCandidates"]),
                      "P1StorageIsolationGate": report["P1StorageIsolationGate"]}))
    if args.require_storage_isolation and not report["P1StorageIsolationGate"]["CanAdmitDestructiveReset"]:
        raise SystemExit(2)
