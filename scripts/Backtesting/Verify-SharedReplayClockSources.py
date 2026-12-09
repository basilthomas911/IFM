"""Read-only source regression guard for reviewed replay/shared boundaries.

This guards exact reviewed sites, not method-name-wide exemptions. A timer is
not forbidden merely because it exists; new/changed sites require a disposition.
Domain business code outside the declared prefixes is not certified by this scan.
"""
from __future__ import annotations
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import io
import tokenize

PREFIXES = ("TomasAI.IFM.Shared", "TomasAI.IFM.Framework", "TomasAI.IFM.Application.CommandPipeline",
    "TomasAI.IFM.Application.EventProjector", "TomasAI.IFM.Application.EventServices",
    "TomasAI.IFM.Application.EventSourcing", "TomasAI.IFM.Application.Serialization",
    "TomasAI.IFM.Application.Backtesting")
EXCLUDED = {"bin", "obj", ".git", "target", "vendor", "node_modules", "tests", "__pycache__"}
CS = re.compile(r"\b(?:DateTime(?:Offset)?\s*\.\s*(?:UtcNow|Now|Today)|TimeProvider\s*\.\s*System|Guid\s*\.\s*NewGuid\s*\(|Stopwatch\s*\.\s*(?:StartNew|GetTimestamp)\s*\(|new\s+(?:PeriodicTimer|Timer)\s*\(|Task\s*\.\s*Delay\s*\()")
PS = re.compile(r"(?i)(?:\bGet-Date\b|\bStart-Sleep\b|\[(?:System\.)?DateTime(?:Offset)?\]\s*::\s*(?:UtcNow|Now|Today)|\[(?:System\.)?Guid\]\s*::\s*NewGuid\s*\(|\[(?:System\.)?Diagnostics\.Stopwatch\]\s*::\s*StartNew\s*\()")
PY = re.compile(r"\b(?:datetime(?:\.datetime)?\.(?:now|utcnow)\s*\(|time\.(?:monotonic|perf_counter|sleep)\s*\(|uuid\.uuid4\s*\()")
ORIGIN = re.compile(r"\bMessageOrigin\s*\??\s+Origin\s*(?:=>\s*([^;]+);|\{\s*get\s*=>\s*([^;]+);|\{\s*get\s*\{([^}]+)\})", re.S)

def code_comments_removed(text: str, suffix: str) -> str:
    # Keep literal text visible too: an interpolated clock expression must never
    # disappear from the inventory. Pure example literals receive exact review.
    if suffix == ".cs":
        output = list(text)
        index = 0
        while index < len(text):
            if text.startswith("//", index):
                end = text.find("\n", index)
                end = len(text) if end < 0 else end
            elif text.startswith("/*", index):
                closing = text.find("*/", index + 2)
                end = len(text) if closing < 0 else closing + 2
            elif text[index] in ('"', "'"):
                quote = text[index]
                raw = len(text[index:]) - len(text[index:].lstrip('"')) if quote == '"' else 0
                if raw >= 3:
                    closing = text.find('"' * raw, index + raw)
                    index = len(text) if closing < 0 else closing + raw
                    continue
                verbatim = quote == '"' and index > 0 and text[index - 1] == '@'
                index += 1
                while index < len(text):
                    if not verbatim and text[index] == "\\":
                        index += 2
                    elif text[index] == quote:
                        if verbatim and text.startswith('""', index):
                            index += 2
                        else:
                            index += 1
                            break
                    else:
                        index += 1
                continue
            else:
                index += 1
                continue
            for at in range(index, end):
                if output[at] not in "\r\n":
                    output[at] = " "
            index = end
        return "".join(output)
    if suffix == ".py":
        output = text.splitlines(keepends=True)
        for token in tokenize.generate_tokens(io.StringIO(text).readline):
            if token.type == tokenize.COMMENT:
                line, column = token.start
                output[line - 1] = output[line - 1][:column] + " " * (token.end[1] - column) + output[line - 1][token.end[1]:]
        return "".join(output)
    return re.sub(r"(?m)^\s*#.*$", "", text)

def source_files(root: Path):
    roots = [item for item in root.iterdir() if item.is_dir() and item.name.startswith(PREFIXES)
        and not any(part in item.name for part in ("Tests", "Benchmarks", "TestApp"))]
    roots += [root / "scripts" / "Backtesting", root / "tools" / "BacktestingControlPipeProbe"]
    for folder in roots:
        if not folder.exists():
            continue
        for current, directories, files in os.walk(folder):
            directories[:] = sorted(name for name in directories if name not in EXCLUDED)
            for name in sorted(files):
                path = Path(current) / name
                if path.suffix in (".cs", ".ps1", ".py"):
                    yield path

def collect(root: Path) -> list[dict]:
    result = []
    for path in source_files(root):
        text = code_comments_removed(path.read_text(encoding="utf-8-sig", errors="replace"), path.suffix)
        pattern = {".cs": CS, ".ps1": PS, ".py": PY}[path.suffix]
        for match in pattern.finditer(text):
            start = text.rfind("\n", 0, match.start()) + 1
            end = text.find("\n", match.end())
            statement = " ".join(text[start:len(text) if end < 0 else end].split())
            expression = " ".join(match.group().split())
            kind = "ClockOrPhysicalOperation"
            result.append(site(root, path, statement, expression, kind, text.count("\n", 0, match.start()) + 1))
        if path.suffix == ".cs":
            for match in ORIGIN.finditer(text):
                body = " ".join(next(group for group in match.groups() if group is not None).split())
                if body in ("null", "MessageOrigins.Get(this)"):
                    continue  # Immutable stored provenance or explicit legacy unknown.
                result.append(site(root, path, " ".join(match.group().split()), body, "OriginGetter", text.count("\n", 0, match.start()) + 1))
    return result

def site(root: Path, path: Path, statement: str, expression: str, kind: str, line: int) -> dict:
    relative = path.relative_to(root).as_posix()
    key = hashlib.sha256((relative + "\n" + kind + "\n" + statement + "\n" + expression).encode()).hexdigest()
    return {"Key": key, "File": relative, "Line": line, "Kind": kind, "Expression": expression, "Statement": statement}

def verify(sites: list[dict], register: dict) -> dict:
    actual = Counter(site["Key"] for site in sites)
    entries = register["Entries"]
    if len({entry["Key"] for entry in entries}) != len(entries):
        raise ValueError("Duplicate source review key")
    allowed = {entry["Key"]: entry for entry in entries}
    for entry in entries:
        if not entry.get("Role") or not entry.get("Reason") or entry.get("Count", 0) < 1:
            raise ValueError("Every exact source exception needs a role, reason and count")
        if entry["Kind"] == "OriginGetter" and entry["Role"] != "StoredOriginForwarding":
            raise ValueError("Origin getters may only forward reviewed immutable stored provenance")
    for value in sites:
        if value["Kind"] == "OriginGetter" and re.search(r"\b(?:Capture|UtcNow|Now|GetUtcNow|NewGuid)\b", value["Expression"]):
            raise ValueError("A computed Origin getter cannot sample a new clock or identity: " + value["File"])
    unknown = [site for site in sites if site["Key"] not in allowed]
    drift = [key for key in actual if key in allowed and actual[key] != allowed[key]["Count"]]
    removed = [entry for entry in entries if entry["Key"] not in actual]
    if unknown or drift or removed:
        findings = [{"File": item["File"], "Line": item["Line"], "Kind": item["Kind"], "Expression": item["Expression"]} for item in unknown]
        raise ValueError(json.dumps({"Unreviewed": findings, "CountDrift": drift, "RemovedReviews": [item["File"] for item in removed]}))
    return {"ReviewedSites": len(sites), "ExactReviews": len(entries), "Unreviewed": 0,
        "Scope": register["Scope"], "WholeDomainCertification": False}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--register", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    register = args.register or args.root / "Documents/system/backtesting-inventories/2026-12-07/shared-replay-clock-allowlist.json"
    result = verify(collect(args.root), json.loads(register.read_text(encoding="utf-8")))
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result))

if __name__ == "__main__":
    main()
