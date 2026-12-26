"""Freeze a new file-only preparation tool; never modify the accepted DR1 package."""
import hashlib
import json
import pathlib
import shutil
import sys

root=pathlib.Path(__file__).resolve().parents[2]
target=(root/sys.argv[1]).resolve()
if not target.is_relative_to(root/'.artifacts/w04/reference-candidates') or target.exists():
    raise SystemExit('New W04 reference candidate directory required')
source=root/'tools/backtesting/HistoryQualification/bin/Debug/net11.0'
def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()
def pin(path):
    return dict(Path=str(path.resolve()),Bytes=path.stat().st_size,Sha256=sha(path))
for path in (source,target,*target.parents):
    if path.is_symlink() or path.is_junction():raise ValueError('Linked candidate paths forbidden')
target.mkdir(parents=True)
rows=[]
for path in sorted(source.rglob('*')):
    if not path.is_file() or path.suffix=='.pdb':continue
    if path.is_symlink() or path.is_junction():raise ValueError('Linked preparation inputs forbidden')
    before=pin(path);destination=target/'history'/path.relative_to(source)
    destination.parent.mkdir(parents=True,exist_ok=True)
    with path.open('rb') as incoming,destination.open('xb') as outgoing:
        shutil.copyfileobj(incoming,outgoing,4*1024*1024)
        outgoing.flush()
    copied=pin(destination)
    if copied['Sha256']!=before['Sha256'] or pin(path)!=before:raise ValueError('Preparation dependency changed while copying')
    rows.append(dict(Source=before,Candidate=copied))
core=target/'history/TomasAI.IFM.Application.Api.Server.Core.dll'
manifest=root/'.artifacts/w02-contracts/content/b6062fe13d1a8df630c7e549b1a10bc62915c1f6383e5ab0198485e7919befc4'
old=pathlib.Path('E:/IFM/Backtesting/prepared-history/dr1-daily-futures-clockfix-20261217/a3829ce3aeddc7ac05ac100f87ee6810cc089338f3473128d108fee7a3379c1b.json')
configuration=dict(Version=1,OriginalManifest=pin(manifest),Dr1Cache=pin(old),CandidateCore=pin(core),
    ValueDate='2026-11-04',OutputDirectory='E:/IFM/Backtesting/prepared-history/access-hooks-20261218-v1',ExpectedSessions=133,ExpectedOriginalRows=58426824)
for name,value in [('history-qualification-config.json',configuration),('reference-candidate-manifest.json',dict(Version=1,
    Scope='ApprovedInfrastructureAccessReferenceCandidate_FileOnlyHistoryPreparation',Files=rows,
    NormalApplicationStarted=False,FullLifecycleStarted=False,BootstrapPackageReady=False,ReferenceQualified=False,Dr1Modified=False))]:
    with (target/name).open('x',encoding='utf-8') as output:json.dump(value,output,indent=2);output.write('\n')
print(json.dumps(dict(Candidate=str(target),Files=len(rows),CandidateCore=pin(core),OriginalManifest=pin(manifest),NormalApplicationStarted=False)))
