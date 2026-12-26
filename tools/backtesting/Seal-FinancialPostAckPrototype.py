"""Retain the tested origin-only prototype; never grants financial readiness."""
from pathlib import Path
import hashlib,json,shutil
root=Path(__file__).resolve().parents[2]
base=root/'.artifacts/sp12/financial-post-ack-common-v1'
dest=base/'sealed-origin-only'
if dest.exists(): raise SystemExit('immutable destination already exists')
dest.mkdir()
def pin(p):
 b=p.read_bytes(); return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
sources=[]
for folder in ['SnapshotFinancialOwnedInvocation','SnapshotFinancialOwnedInvocation.UnitTests','SnapshotFinancialMaterializedCommon','SnapshotFinancialMaterializedCommon.UnitTests']:
 for p in sorted((root/'tools/backtesting'/folder).glob('*')):
  if p.is_file() and p.suffix in ('.cs','.csproj'):
   q=dest/'source'/p.relative_to(root);q.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,q)
   sources.append(dict(Original=pin(p),Copy=pin(q)))
p=root/'tools/backtesting/SnapshotNormalAuditOwner/NormalAuditOwnedProcessSampler.cs'
q=dest/'source'/p.relative_to(root);q.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,q);sources.append(dict(Original=pin(p),Copy=pin(q)))
shutil.copytree(base/'component',dest/'execution')
shutil.copytree(base/'test-results',dest/'test-results')
extra=root/'.artifacts/sp12/financial-lifecycle-reservation-v1/merged-test-results/lifecycle-reservation-merged-origin-v1.trx'
shutil.copyfile(extra,dest/'test-results'/extra.name)
module=dest/'execution/SnapshotFinancialOwnedInvocation.dll'
assert pin(module)['Sha256']=='053d13d2bdf7befb29d32eee48fcf3455d85af00df56a69b6d46db27c49bacb0'
receipt=dict(Schema='FinancialPostAcknowledgedOriginPrototype.Component.v1',ComponentQualified=True,Admitted=False,FinancialReady=False,Scope='Origin-only prototype; genuine per-signal financial observation export and integration remain required',TestsPassed=112,Skipped=0,ReservationMergedRecheck=4,Module=pin(module),Sources=sources,Files=[pin(p) for p in sorted(dest.rglob('*')) if p.is_file()])
(dest/'qualification.json').write_text(json.dumps(receipt,indent=2)+'\n',encoding='utf-8')
print(json.dumps(pin(dest/'qualification.json')))
