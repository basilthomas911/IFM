"""Read-only independent post-run review of frozen research reproduction."""
import hashlib,json,sys
from pathlib import Path
root=Path(sys.argv[1]).resolve();output=Path(sys.argv[2]).resolve()
if output.exists():raise ValueError('Fresh review output required')
repo=Path(__file__).resolve().parents[2];archive=repo/'.artifacts/sp14'
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def digest(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for b in iter(lambda:f.read(4<<20),b''):h.update(b)
 return h.hexdigest()
inv=read(root/'invocation.json');result=read(root/'comparison.json');manifest=read(archive/'archive-manifest.json')
if digest(archive/'archive-manifest.json')!=inv['ArchiveManifestSha256']:raise ValueError('Original archive manifest changed')
blobs={r['Sha256']:r for r in manifest['ArchiveFiles']};verified={}
for row in inv['Materialized']:
 original=blobs[row['Sha256']];p=archive/original['ArchiveBlob']
 if row['Sha256'] in verified:continue
 if p.stat().st_size!=original['Bytes'] or digest(p)!=row['Sha256']:raise ValueError('Original archive mutated: '+str(p))
 verified[row['Sha256']]=original['Bytes']
if not result['Passed'] or not result['ExpectedUnchanged'] or result['FinancialLifecycle'] or result['DevelopmentStarted']:raise ValueError('Wrong result scope')
if len(result['Commands'])!=4 or any(c['ExitCode']!=0 for c in result['Commands']):raise ValueError('Original execution/verifier commands did not pass')
for c in result['Comparisons']:
 if not c['ExactObjectMatch'] or c['ReferenceSha256']!=c['ActualSha256']:raise ValueError('Reference differs')
 actual=root/'tree/.test-results'/c['Study']/c['Artifact'];expected=root/'expected'/c['Study']/c['Artifact']
 if digest(actual)!=c['ActualSha256'] or digest(expected)!=c['ReferenceSha256'] or read(actual)!=read(expected):raise ValueError('Actual output/reference verification failed')
for path,sha in inv['ExpectedBefore'].items():
 if digest(Path(path))!=sha:raise ValueError('Saved expected output changed')
output.parent.mkdir(parents=True,exist_ok=True)
output.write_text(json.dumps(dict(Contract='LegacyResearchCompatibility.IndependentPostRunReview.v1',Accepted=True,Scope=result['Scope'],ArchiveManifestSha256=inv['ArchiveManifestSha256'],OriginalUniqueBlobsVerified=len(verified),OriginalBytesVerified=sum(verified.values()),Comparison=result['Comparisons'],CommandsPassed=4,HistoricalInterpreterBinaryIdentityUnavailable=inv['HistoricalInterpreterBinaryIdentityUnavailable'],SameCSharpWorkflowParity=False,DevelopmentStarted=False,FinancialLifecycle=False),indent=2))
print(json.dumps(dict(Accepted=True,VerifiedOriginalBlobs=len(verified),VerifiedBytes=sum(verified.values()),SameCSharpWorkflowParity=False)))
