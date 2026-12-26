"""Read-only DR1/SB1 verification against existing, pinned manifests; new receipt only."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path


def sha(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--new-output", required=True, type=Path)
    args = parser.parse_args()
    if args.new_output.exists():
        raise SystemExit("Existing verification receipt must not be overwritten")
    prior_path = Path(".artifacts/f0-f3-rev14/f0/baseline-preservation.json")
    config_path = Path(".artifacts/f0-f3-rev14/f0/preserved-configuration-receipt-pins.json")
    prior = json.loads(prior_path.read_text())
    scopes, errors, cache, manifests = [], [], {}, {}

    def check(scope, root, rows):
        local = []
        for row in rows:
            path = root / row["Path"]
            try:
                key = str(path.absolute())
                if key not in cache:
                    cache[key] = (path.stat().st_size, sha(path))
                if cache[key] != (row["Bytes"], row["Sha256"]):
                    local.append({"path": str(path), "reason": "size-or-hash"})
            except (OSError, ValueError) as error:
                local.append({"path": str(path), "reason": type(error).__name__})
        scopes.append({"scope": scope, "entries": len(rows), "passed": not local, "errors": local})
        errors.extend(local)

    for item in prior["checks"]:
        name = item["manifest"]
        if name not in manifests:
            if sha(name) != item["manifestSha256"]:
                raise SystemExit("Original frozen manifest changed: " + name)
            manifests[name] = json.loads(Path(name).read_text(encoding="utf-8-sig"))
    dr1 = Path("C:/Users/basil/.codex/worktrees/ifm-dr1/ifm")
    sb1 = Path("C:/Users/basil/.codex/worktrees/ifm-snapshot-sb1/ifm")
    for name, document in manifests.items():
        if name.endswith("materialized-source-files.json"):
            check("DR1Source", dr1, document["Files"])
        elif name.endswith("development-package-manifest.json"):
            check("DR1Package", dr1, document["Files"])
        elif name.endswith("materialized-source-manifest.json"):
            check("SB1Source", sb1, document["Files"])
        elif name.endswith("complete-package-manifest.json"):
            for role in document["PackageRoles"]:
                check("SB1Package:" + role["Role"], sb1 / role["Root"], role["Files"])
    config = json.loads(config_path.read_text())
    config_errors = []
    for row in config["files"]:
        path = Path(row["path"])
        if path.stat().st_size != row["bytes"] or sha(path) != row["sha256"]:
            config_errors.append(str(path))
    count = sum(scope["entries"] for scope in scopes)
    result = {
        "schema": "ResearchFrozenReferences.ReadOnlyVerification.v1",
        "capturedAtUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "priorReceiptSha256": sha(prior_path),
        "configurationPinReceiptSha256": sha(config_path),
        "verifierSha256": sha(__file__),
        "entries": count, "scopes": scopes,
        "configurationReceipts": len(config["files"]), "configurationErrors": config_errors,
        "passed": not errors and not config_errors and count == 40797,
        "originalsWritten": False, "applicationStarted": False,
    }
    with args.new_output.open("x") as stream:
        json.dump(result, stream, indent=2)
    print(json.dumps({key: value for key, value in result.items() if key != "scopes"}))
    raise SystemExit(0 if result["passed"] else 1)


if __name__ == "__main__":
    main()
