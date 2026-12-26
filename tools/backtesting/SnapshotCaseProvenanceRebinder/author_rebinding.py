"""Compiled-provenance-only versioning. No evaluator, expected-output authoring or databases."""
from pathlib import Path
from datetime import datetime,timezone
import copy,json,hashlib,sys,shutil
ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/'tools/backtesting/SnapshotMatrixAuthor'))
from canonical_data import digest,sha
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def save(p,x):p.write_text(json.dumps(x,indent=2,ensure_ascii=False),encoding='utf-8')
# The complete exact old pin is taken from inspected immutable owners, not a guessed prefix.
il=load(ROOT/'.artifacts/sp11b/shared-source-qualification-v1/normalized-il-scope-v2.json')['Reports'][0]
OLD_SHA=il['Before']['Sha256'];NEW_SHA=il['After']['Sha256'];OLD_MVID=il['Before']['Mvid'];NEW_MVID=il['After']['Mvid']
assert sha(il['Before']['Path'])==OLD_SHA and sha(il['After']['Path'])==NEW_SHA
MARKET='ES.Daily.ResolvedMarketCalculationPolicy.v1';PROTECTION='ES.Daily.ResolvedProtectionConstruction.v1'
OUT=ROOT/'.artifacts/sp10/provenance-rebound-v11'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');OUT.mkdir(parents=True,exist_ok=False)
changes=[];combined=[]
def diff(a,b,p=''):
 if a==b:return []
 if isinstance(a,dict) and isinstance(b,dict):
  assert a.keys()==b.keys(),p;return [r for k in a for r in diff(a[k],b[k],p+'/'+k)]
 if isinstance(a,list) and isinstance(b,list):
  assert len(a)==len(b),p;return [r for i in range(len(a))for r in diff(a[i],b[i],p+'/'+str(i))]
 return [{'path':p,'before':a,'after':b}]
def rebind(old,directory,alias,family):
 original=load(old/'case.json');case=copy.deepcopy(original);allowed={'/contentHash'}
 check=copy.deepcopy(original);check['contentHash']='';assert digest(check,True)==original['contentHash']
 for i,s in enumerate(case['snapshots']):
  assert digest(s,True)==s['snapshotHash'];m=s['extensions'][MARKET]['value'];r=s['extensions'][PROTECTION]['value']
  for node in [m,r]:
   assert node['implementationSha256']['value']==OLD_SHA and node['implementationMvid']['value']==OLD_MVID
   node['implementationSha256']['value']=NEW_SHA;node['implementationMvid']['value']=NEW_MVID
  r.pop('contentHash');r['contentHash']={'type':'String','value':digest({'type':'Map','value':r})}
  s['snapshotHash']=digest(s,True)
  for key in ['implementationMvid','implementationSha256']:allowed.add(f'/snapshots/{i}/extensions/{MARKET}/value/{key}/value')
  for key in ['implementationMvid','implementationSha256','contentHash']:allowed.add(f'/snapshots/{i}/extensions/{PROTECTION}/value/{key}/value')
  allowed.add(f'/snapshots/{i}/snapshotHash')
 case['contentHash']='';case['contentHash']=digest(case,True);actual=diff(original,case)
 assert len(actual)==len(case['snapshots'])*6+1 and all(x['path']in allowed for x in actual)
 directory.mkdir(parents=True);save(directory/'case.json',case)
 for name in ['clock.json','effect-policy.json','coverage.json']:
  if (old/name).exists():shutil.copyfile(old/name,directory/name)
 changes.append({'family':family,'caseAlias':alias,'oldCasePath':str(old/'case.json'),'oldCaseSha256':sha(old/'case.json'),'newCasePath':str(directory/'case.json'),'newCaseSha256':sha(directory/'case.json'),'oldLogicalHash':original['contentHash'],'newLogicalHash':case['contentHash'],'allowedPaths':sorted(allowed),'changes':actual})
 row={'caseAlias':alias,'directory':str(directory),'caseSha256':sha(directory/'case.json'),'caseContentHash':case['contentHash'],'profile':case['profile'],'uniqueGroups':len(set(s['identity']['groupId']for s in case['snapshots']))};combined.append(row);return row
opening=ROOT/'.artifacts/sp10/cases/morning-bull-profit-opening-v3-20261219T201651579930Z'
openingrow=rebind(opening,OUT/'opening','MorningBull.FreshRepeat','opening')
for family,old in [('matrix12',ROOT/'.artifacts/sp10/matrix-cases-v1/20261219T203818428836Z'),('afbear3',ROOT/'.artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z')]:
 newroot=OUT/family;source=load(old/'input-index.json');expected=load(old/'expected-index.json')
 for row in source['cases']:
  previous=Path(row['directory']);assert sha(previous/'case.json')==row['caseSha256'];fresh=rebind(previous,newroot/previous.name,row['caseAlias'],family);row.update(fresh)
  oracle=next(x for x in expected['expected']if x['caseAlias']==row['caseAlias']);oldexpected=Path(oracle['expectedPath']);assert sha(oldexpected)==oracle['expectedSha256'];e=load(oldexpected);before=copy.deepcopy(e);e['caseSha256']=fresh['caseSha256'];assert [x['path']for x in diff(before,e)]==['/caseSha256'];target=Path(fresh['directory'])/'expected.json';save(target,e);oracle.update(caseSha256=fresh['caseSha256'],expectedPath=str(target),expectedSha256=sha(target))
 save(newroot/'input-index.json',source);save(newroot/'expected-index.json',expected)
 if family=='afbear3':shutil.copyfile(old/'boundary-expected-fields.json',newroot/'boundary-expected-fields.json')
save(OUT/'all-input-index.json',{'schema':'IFM.SP10.MatrixInputIndex.v1','status':'ProvenanceReboundNotEvaluated','cases':combined})
save(OUT/'exact-field-diff.json',{'schema':'IFM.SP10.CompiledProvenanceRebinding.v1','oldDomainSha256':OLD_SHA,'newDomainSha256':NEW_SHA,'oldMvid':OLD_MVID,'newMvid':NEW_MVID,'cases':changes,'strategyEvaluations':0,'databaseOperations':0})
print(OUT)
