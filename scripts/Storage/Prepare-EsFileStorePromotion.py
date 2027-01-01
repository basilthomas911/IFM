#!/usr/bin/env python3
"""Read-only SF06 source-promotion preflight. Never copies files, changes git, or starts services."""
import argparse
import hashlib
import json
import pathlib
import subprocess


def git(root, *arguments, optional=False):
    result = subprocess.run(["git", "-C", str(root), *arguments], capture_output=True, text=True)
    if result.returncode and not optional:
        raise ValueError(f"Git precondition failed: {' '.join(arguments)}")
    return result.stdout.strip() if not result.returncode else None


def selected_path(root, relative):
    item = pathlib.PurePosixPath(relative)
    if item.is_absolute() or ".." in item.parts or not item.parts or item.parts[0] == ".git" or "\\" in relative or ":" in relative:
        raise ValueError(f"Unsafe source allowlist path: {relative}")
    path = root.joinpath(*item.parts)
    for ancestor in [path, *path.parents]:
        if ancestor.is_symlink() or ancestor.is_junction():
            raise ValueError(f"Source promotion cannot traverse a link: {relative}")
        if ancestor == root:
            break
    return path


def facts(path):
    if not path.exists():
        return None
    if not path.is_file():
        raise ValueError(f"Allowlist target is not a file: {path}")
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    return dict(bytes=path.stat().st_size, sha256=digest)


def preflight(source, target, allowlist):
    if source == target:
        raise ValueError("Source and target checkouts must differ.")
    if allowlist["version"] != "IFM.ES.FileStore.SourcePromotionAllowlist.v1":
        raise ValueError("Unknown source promotion allowlist version.")
    heads = dict(candidate=git(source, "rev-parse", "HEAD"), target=git(target, "rev-parse", "HEAD"))
    if heads["candidate"] != allowlist["candidateHead"] or heads["target"] != allowlist["targetHead"]:
        raise ValueError("Checkout HEAD changed; review the exact source set before refreshing this allowlist.")
    rows, conflicts = [], []
    if len(set(allowlist["files"])) != len(allowlist["files"]):
        raise ValueError("Duplicate allowlist paths.")
    for relative in allowlist["files"]:
        original, destination = selected_path(source, relative), selected_path(target, relative)
        source_facts, target_facts = facts(original), facts(destination)
        if source_facts is None:
            raise ValueError(f"Selected candidate source is absent: {relative}")
        candidate_base = git(source, "rev-parse", f"HEAD:{relative}", optional=True)
        target_base = git(target, "rev-parse", f"HEAD:{relative}", optional=True)
        disposition = "NewFile" if target_facts is None else "ReplaceUnchangedTrackedSource"
        if target_base is not None:
            current = git(target, "hash-object", relative)
            if candidate_base != target_base or current != target_base:
                if source_facts == target_facts:
                    disposition = "AlreadyMatchesCandidate"
                else:
                    conflicts.append(relative)
                    disposition = "ConflictRequiresReview"
        elif target_facts is not None:
            if source_facts == target_facts:
                disposition = "AlreadyMatchesCandidate"
            elif relative.startswith("Documents/system/ScyllaDB-File-"):
                disposition = "PreserveExistingDocumentationBeforeReplacement"
            else:
                conflicts.append(relative)
                disposition = "UntrackedTargetRequiresReview"
        rows.append(dict(relativePath=relative, source=source_facts, target=target_facts,
                         candidateBaselineBlob=candidate_base, targetBaselineBlob=target_base,
                         disposition=disposition))
    effective = {}
    for name in ("appsettings.json", "appsettings.Development.json"):
        value = json.loads((source / "TomasAI.IFM.Application.Api.Server" / name).read_text(encoding="utf-8-sig"))
        for key in ("Storage", "TradingWorkload"):
            effective.setdefault(key, {}).update(value.get(key, {}))
    storage = effective["Storage"]
    document = storage.get("FileArchive", {}).get("ConfigurationPath")
    return dict(version="IFM.ES.FileStore.SourcePromotionPreflight.v1", readOnly=True,
                candidateRoot=str(source), targetRoot=str(target), heads=heads,
                sourceSetCompatible=not conflicts, conflicts=conflicts, files=rows,
                deletes=0, serviceChanges=0, preserveAllTargetFilesBeforeCopy=True,
                selectedRawStore=storage.get("RawStore", "Scylla"), selectedArchiveDocument=document,
                filesDefaultConfigurationPresent=storage.get("RawStore") == "FileArchive"
                    and effective["TradingWorkload"].get("Profile") == "EsOnly.v1",
                coverageAndRestoreApprovalRequired=True, promotionExecuted=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=pathlib.Path, required=True)
    parser.add_argument("--target", type=pathlib.Path, required=True)
    parser.add_argument("--allowlist", type=pathlib.Path, required=True)
    parser.add_argument("--output", type=pathlib.Path, required=True)
    args = parser.parse_args()
    result = preflight(args.source.absolute(), args.target.absolute(),
                       json.loads(args.allowlist.read_text(encoding="utf-8-sig")))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("x", encoding="utf-8") as output:
        json.dump(result, output, indent=2)
        output.write("\n")
    print(json.dumps({key: result[key] for key in ("sourceSetCompatible", "conflicts",
        "filesDefaultConfigurationPresent", "promotionExecuted")}, indent=2))
    if result["conflicts"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
