"""Read-only reference verification; writes only new evidence reports in W13."""
import hashlib
import json
import pathlib
import sys

root=pathlib.Path(__file__).resolve().parents[2]
destination=pathlib.Path(sys.argv[1]).resolve()
if not destination.is_relative_to((root/".artifacts/w13/evidence").resolve()) or destination.exists():
    raise SystemExit("A new W13 evidence path is required")
destination.parent.mkdir(parents=True,exist_ok=True)
dr1=destination.with_name(destination.stem+"-dr1.json")
if dr1.exists():
    raise SystemExit("DR1 evidence already exists")
original=root/".artifacts/blocker-resolution/verify_preservation.py"
code=original.read_text(encoding="utf-8")
old=".artifacts/blocker-resolution/evidence/preservation.json"
if code.count(old)!=1:
    raise SystemExit("Unexpected preserved verifier source")
code=code.replace(old,dr1.as_posix())
try:
    exec(compile(code,str(original),"exec"),{})
except SystemExit as result:
    if result.code not in (None,0):
        raise

def digest(path):
    result=hashlib.sha256()
    with pathlib.Path(path).open("rb") as source:
        for block in iter(lambda:source.read(4*1024*1024),b""):
            result.update(block)
    return result.hexdigest()

inventory=json.loads((root/"Documents/system/backtesting-inventories/2026-12-17/w01-w02/source-inventory.json").read_text(encoding="utf-8-sig"))
mismatches=[]
for row in inventory["Files"]:
    path=root/row["Path"]
    if path.stat().st_size!=row["Bytes"] or digest(path)!=row["Sha256"]:
        mismatches.append(row["Path"])
features=json.loads((root/".artifacts/blocker-resolution/evidence/clockfix-daily-history-feature-binaries-before-v1.json").read_text(encoding="utf-8-sig"))
feature_mismatches=[row["Path"] for row in features["Files"] if digest(row["Path"])!=row["Sha256"]]
cache=pathlib.Path("E:/IFM/Backtesting/prepared-history/dr1-daily-futures-clockfix-20261217/a3829ce3aeddc7ac05ac100f87ee6810cc089338f3473128d108fee7a3379c1b.json")
expected="ca56311c456df713ef6cfdcbcc8f9b69fbdba23039de911ab0d73e0e0daeb0fd"
cache_sha=digest(cache)
report=dict(Version=1,Dr1Evidence=str(dr1),Dr1EvidenceSha256=digest(dr1),
    W01SourceFilesChecked=len(inventory["Files"]),W01SourceMismatches=mismatches,
    FrozenFeatureAssembliesChecked=len(features["Files"]),FrozenFeatureMismatches=feature_mismatches,
    PreparedHistoryCache=str(cache),PreparedHistoryCacheSha256=cache_sha,HistoryRecalculations=0,
    Preserved=not mismatches and not feature_mismatches and cache_sha==expected,
    VerifierSourceSha256=digest(__file__))
with destination.open("x",encoding="utf-8") as output:
    json.dump(report,output,indent=2)
    output.write("\n")
print(json.dumps(report))
raise SystemExit(0 if report["Preserved"] else 1)
