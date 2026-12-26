"""Read-only acceptance of workflow end states, real Outlook notices and causal ES/VX chart originals."""
import argparse
from datetime import datetime
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path
import zipfile


def load(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


P = load("ui_common", "Verify-MorningBullProfitQualification.py")
H = load("ui_history", "Verify-MorningBullHistoryReuse.py")


def verify(archive):
    manifest = P.read(archive / "original-artifacts-proof.json")
    P.require(manifest["allcopiesbyteidentical"] and manifest["originaldriverresult"] == "Passed", "Joined successful originals required")
    workflow = H.read_original(archive, manifest, "workflow-ui-proof.json")
    display = H.read_original(archive, manifest, "ui-display-proof.json")
    P.require(workflow["passed"] and workflow["approved"] > 0 and workflow["unexpectedfailures"] == 0, "Unexpected workflow failures")
    P.require(len(workflow["workflows"]) == workflow["rows"], "Workflow row count mismatch")
    for row in workflow["workflows"]:
        P.require(row["endstate"] in ("Approved", "No Trade"), "Nonhappy terminal state")
        P.require(all(a["state"] in ("Continued", "No Trade") for a in row["actors"]), "Unexpected actor state")
        if row["endstate"] == "No Trade":
            P.require(row["actors"] and row["actors"][-1]["value"].strip(), "No Trade explanation missing")
    P.require(sum(x["endstate"] == "Approved" for x in workflow["workflows"]) == workflow["approved"] and
        sum(x["endstate"] == "No Trade" for x in workflow["workflows"]) == workflow["explainednotrade"], "Terminal outcome counts mismatch")
    P.require(display["passed"] and display["contract"] == "ES20261218", "UI identity invalid")
    outlook = display["outlook"]
    P.require(outlook["contractid"] == display["contract"] and outlook["valuedate"] == display["valuedate"], "Outlook identity mismatch")
    P.require(Decimal(outlook["vixfuturesprice"]) > 0 and Decimal(outlook["futureseoddata"]["closeprice"]) > 0, "Outlook prices missing")
    notices = display["consolenotices"]
    P.require(len(notices) > 1 and len({x["id"] for x in notices}) == len(notices), "Distinct appended console notices required")
    at = lambda value: datetime.fromisoformat(value.replace("Z", "+00:00"))
    cutoff = at(display["logicalutc"])
    P.require(at(outlook["marketdataasofutc"]) <= cutoff and at(outlook["updatedatutc"]) <= cutoff, "Future Outlook snapshot")
    P.require(all(at(x["statusconsolelog"]["statusdate"]) <= cutoff for x in notices), "Future console notice")
    fixture = archive / "immutable/vx-market-history.json"
    descriptor = display["vxevidence"]
    P.require(fixture.stat().st_size == descriptor["bytes"] and hashlib.sha256(fixture.read_bytes()).hexdigest() == descriptor["sha256"], "VX original changed")
    recording = P.read(fixture)
    P.require(recording["evidencekind"] == "SyntheticControlled" and recording["provenance"]["dateshifted"], "Explicit synthetic date-shift provenance required")
    expected = [(at(p["atutc"]), p["price"]) for p in recording["points"] if at(p["atutc"]) <= cutoff]
    chart = display["chartarchive"]
    entry = next(x for x in manifest["files"] if Path(x["copy"]).name == Path(chart["path"]).name)
    path = Path(entry["copy"])
    P.require(path.stat().st_size == chart["bytes"] and hashlib.sha256(path.read_bytes()).hexdigest() == entry["sha256"] == chart["sha256"], "Chart archive changed")
    points = []
    with zipfile.ZipFile(path) as zipped:
        for info in zipped.infolist():
            P.require(info.file_size <= 16 * 1024**2, "Chart page oversized")
            if info.filename.endswith("/snapshot.json"):
                snapshot = P.lower(json.loads(zipped.read(info), parse_float=Decimal))
                P.require(snapshot["outlook"] and "vx" not in snapshot["nocoverage"] and "marketOutlook".lower() not in snapshot["nocoverage"], "Terminal Outlook/VX coverage missing")
            elif info.filename.endswith(".json") and Path(info.filename).stem.isdigit():
                points.extend(P.lower(json.loads(zipped.read(info), parse_float=Decimal)))
    vx = [(at(p["sourceutc"]), p["value"]) for p in points if p["chart"] == "vx"]
    P.require(vx == expected and len(vx) > 1, "VX causal series differs from frozen original")
    es = [p for p in points if p["chart"] == "price"]
    P.require(es and all(at(p["sourceutc"]) <= cutoff for p in points), "ES chart missing or future data displayed")
    return dict(Version=1, Passed=True, RunId=manifest["runid"], WorkflowRows=workflow["rows"], Approved=workflow["approved"],
        ExplainedNoTrade=workflow["explainednotrade"], UnexpectedFailures=0, ConsoleNotices=len(notices), ESPoints=len(es), VXPoints=len(vx),
        MarketOutlookReady=True, FrozenVxSeriesVerified=True, VxEvidenceKind=recording["evidencekind"], DateShifted=True, ReadOnly=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--originals", type=Path, required=True)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    result = verify(args.originals)
    if args.output:
        with args.output.open("x", encoding="utf-8") as stream:
            json.dump(result, stream, indent=2)
            stream.write("\n")
    print(json.dumps(result))
