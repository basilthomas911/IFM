"""Select a verified offline engine without converting source timestamps.

JSON strings, including explicit UTC offsets, are preserved exactly. The original
manifest is never changed and an existing successor is never overwritten.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
from datetime import datetime, timedelta
from pathlib import Path


def select_engine(source: dict, engine: dict) -> dict:
    if source.get("Version") != 1 or not source.get("MarketArchives"):
        raise ValueError("An existing version-one session manifest is required.")
    for name in ("InitialHistoryStartUtc", "BusinessStartUtc", "BusinessExclusiveEndUtc",
                 "InitializationPublicationStartUtc"):
        value = source.get(name)
        if value is None and name == "InitializationPublicationStartUtc":
            continue
        if not isinstance(value, str):
            raise ValueError(f"{name} must remain an original UTC JSON string.")
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
        if parsed.tzinfo is None or parsed.utcoffset() != timedelta(0):
            raise ValueError(f"{name} requires an explicit zero UTC offset.")
    artifact = Path(engine["Path"])
    if not artifact.is_absolute() or not artifact.is_file() or artifact.stat().st_size != engine["Bytes"]:
        raise ValueError("The frozen engine path or length differs from its receipt.")
    with artifact.open("rb") as engine_input:
        digest = hashlib.file_digest(engine_input, "sha256").hexdigest()
    if digest != engine["Sha256"]:
        raise ValueError("The frozen engine checksum differs from its receipt.")
    result = copy.deepcopy(source)
    result["ReplayExecutable"] = {key: engine[key] for key in ("Path", "Bytes", "Sha256")}
    return result


def clone(source: Path, receipt: Path, output: Path) -> dict:
    if not source.is_absolute() or not receipt.is_absolute() or not output.is_absolute():
        raise ValueError("Absolute local source, receipt and output paths are required.")
    if source.resolve() == output.resolve():
        raise ValueError("An original session manifest cannot be replaced.")
    original = json.loads(source.read_text(encoding="utf-8-sig"))
    engine = json.loads(receipt.read_text(encoding="utf-8-sig"))
    result = select_engine(original, engine)
    payload = json.dumps(result, indent=2, ensure_ascii=False).encode("utf-8")
    with output.open("xb") as destination:
        destination.write(payload)
        destination.flush()
    return {"Path": str(output), "Bytes": len(payload), "Sha256": hashlib.sha256(payload).hexdigest()}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path)
    parser.add_argument("--engine-receipt", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    print(json.dumps(clone(args.source, args.engine_receipt, args.output)))
