"""Freeze local VX observations for synthetic UI qualification; date shifts remain explicitly labelled."""
import argparse
import csv
from datetime import date, datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
from zoneinfo import ZoneInfo


def prepare(source: Path, original_date: date, target_date: date, contract: str) -> dict:
    zone = ZoneInfo("America/New_York")
    shift = target_date - original_date
    points = {}
    opening = None
    rows = 0
    previous = None
    with source.open(newline="", encoding="utf-8-sig") as stream:
        for row in csv.reader(stream):
            if len(row) != 6 or row[0] != contract or row[1] != original_date.isoformat():
                raise ValueError("VX source contract/date/columns mismatch")
            nanoseconds = int(row[2])
            if previous is not None and nanoseconds < previous:
                raise ValueError("VX source timestamp order mismatch")
            previous = nanoseconds
            price = float(row[4])
            if not 0 < price < 10000:
                raise ValueError("VX source price invalid")
            opening = price if opening is None else opening
            rows += 1
            seconds, remainder = divmod(nanoseconds, 1_000_000_000)
            utc = datetime.fromtimestamp(seconds, timezone.utc).replace(microsecond=remainder // 1000)
            shifted = (utc.astimezone(zone) + shift).astimezone(timezone.utc)
            if shifted.date() != target_date:
                continue
            points[shifted.replace(second=0, microsecond=0)] = {
                "AtUtc": shifted.isoformat().replace("+00:00", "Z"), "Price": price}
    if not points or len(points) > 2880:
        raise ValueError("VX companion point bound invalid")
    return {"Version": 1, "EvidenceKind": "SyntheticControlled" if shift else "Recorded",
        "Contract": contract, "ValueDate": target_date.isoformat(), "SessionOpenPrice": opening,
        "Points": [points[key] for key in sorted(points)],
        "Provenance": {"OriginalPath": str(source), "OriginalSha256": hashlib.sha256(source.read_bytes()).hexdigest(),
            "OriginalTradingDate": original_date.isoformat(), "DateShifted": bool(shift), "TimeZone": zone.key,
            "OriginalRows": rows, "Sampling": "Last original observation per minute; published only after its actual shifted timestamp."}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--source-date", type=date.fromisoformat, required=True)
    parser.add_argument("--target-date", type=date.fromisoformat, required=True)
    parser.add_argument("--contract", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = prepare(args.source, args.source_date, args.target_date, args.contract)
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2)
        stream.write("\n")
    print(json.dumps({"EvidenceKind": result["EvidenceKind"], "Points": len(result["Points"]), "DateShifted": result["Provenance"]["DateShifted"]}))
