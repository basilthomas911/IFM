"""Review a fixed pretrade-only launch packet; starts no process or infrastructure."""
from pathlib import Path
import hashlib,json,sys
r=Path(sys.argv[1]).resolve();p=r/'root-launch-DRAFT.json';v=json.loads(p.read_text());seen={}
def pin(path):
 q=Path(path).resolve();b=q.read_bytes();return dict(Path=str(q),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
for f in v['Pins']+[v[x] for x in ['OwnerAdmission','OwnerExecutable','Wrapper','PostgresInitializer','ConsoleHelper','Resources']]:
 f={k.lower():y for k,y in f.items()};q=pin(f['path'])
 if q['Bytes']!=f['bytes'] or q['Sha256']!=f['sha256']:raise ValueError('changed pin '+f['path'])
 seen[f['path']]=q
if v['RootAdmitted'] is not False or any(v[k] for k in ['DevelopmentAllowed','StrategyEvaluationAllowed','OrderSubmissionAllowed','LifecycleAllowed']):raise ValueError('pretrade-only draft required')
a=json.loads(Path(v['OwnerAdmission']['Path']).read_text());m=[json.loads(Path(a[k]['Path']).read_text(encoding='utf-8-sig')) for k in ['OwnerPackage','ChildPackage']];d=[{Path(x['Path']).name:x for x in y['Files']} for y in m];shared=d[0].keys()&d[1].keys()
if any(d[0][n]['Sha256']!=d[1][n]['Sha256'] for n in shared if n.endswith('.dll')):raise ValueError('mixed shared runtime')
if d[0]['TomasAI.IFM.Application.Backtesting.CaseResources.dll']['Sha256']!='97287ff0a5d43911ca5f95050ef6ed5a95b02e3d90ea1076c8a0c726280f8fc6':raise ValueError('exact qualified helper-capable resource owner required')
owner=r/'owner-admission-reviewed.json';out=r/'root-launch-reviewed.json';review=r/'root-review.json'
if any(x.exists() for x in [owner,out,review]):raise ValueError('fresh review outputs required')
owner.write_bytes(Path(v['OwnerAdmission']['Path']).read_bytes());v['OwnerAdmission']=pin(owner);v['RootAdmitted']=True;out.write_text(json.dumps(v,indent=2));review.write_text(json.dumps(dict(Contract='F3.PretradeRootReview.v1',VerifiedPins=len(seen),SharedOwners=len([n for n in shared if n.endswith('.dll')]),OrdersAllowed=False,SourceDraft=pin(p),ReviewedLaunch=pin(out),ReviewSource=pin(__file__)),indent=2));print('Root reviewed',len(seen),'pins; no order or lifecycle permission')
