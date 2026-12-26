"""Compiled-provenance-only versioning. No evaluator, expected-output authoring or databases."""
from pathlib import Path
from datetime import datetime,timezone
import copy,json,hashlib,sys,shutil
ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/'tools/backtesting/SnapshotMatrixAuthor'))
from canonical_data import digest,sha
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def save(p,x):p.write_text(json.dumps(x,indent=2,ensure_ascii=False),encoding='utf-8')
# Explicit new reference; old cases and independently reviewed oracle revisions are inputs only.
OLD_ROOT=Path(r"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\sp10\provenance-rebound-v11\20261219T225815870546Z")
OLD_SHA="94c7eeff495591c6779e51e874a9c4324280d314efc4a5326c3527d03ce1fefc";OLD_MVID="ea907b56-bf01-4c66-a78a-57348bc3e7de"
NEW_SHA="aa8c476dPLACEHOLDER";NEW_MVID="664230d0-a623-4fa6-bc0b-2bfd50044e18"
new_owner=ROOT/'.artifacts/sp11c/shared-clock-paper-reference-v1/frozen-v1/clock-closure/TomasAI.IFM.Domain.Trade.dll'
NEW_SHA=sha(new_owner)
MARKET='ES.Daily.ResolvedMarketCalculationPolicy.v1';PROTECTION='ES.Daily.ResolvedProtectionConstruction.v1'
OUT=ROOT/'.artifacts/sp10/provenance-rebound-sp11c-v1'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');OUT.mkdir(parents=True,exist_ok=False)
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
opening=OLD_ROOT/'opening'
openingrow=rebind(opening,OUT/'opening','MorningBull.FreshRepeat','opening')
for family,old in [('matrix12',OLD_ROOT/'matrix12'),('afbear3',OLD_ROOT/'afbear3')]:
 newroot=OUT/family;source=load(old/'input-index.json');expected=load(old/'expected-index.json')
 for row in source['cases']:
  previous=Path(row['directory']);assert sha(previous/'case.json')==row['caseSha256'];fresh=rebind(previous,newroot/previous.name,row['caseAlias'],family);row.update(fresh)
  oracle=next(x for x in expected['expected']if x['caseAlias']==row['caseAlias']);original_expected=Path(oracle['expectedPath']);assert sha(original_expected)==oracle['expectedSha256'];effective_index=load(ROOT/'.artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z'/family/'expected-index.json');effective=next(v for v in effective_index['expected']if v['caseAlias']==row['caseAlias']);
  if row['caseAlias']=='AfternoonBullFade.OutsideWindow':effective=load(ROOT/'.artifacts/sp10/regime-boundary-oracle-supplement-v1/20261220T004359461814Z/expected-index.json')['expected'][0]
  oldexpected=Path(effective['expectedPath']);assert sha(oldexpected)==effective['expectedSha256'];e=load(oldexpected);before=copy.deepcopy(e);e['caseSha256']=fresh['caseSha256'];assert [x['path']for x in diff(before,e)]==['/caseSha256'];target=Path(fresh['directory'])/'expected.json';save(target,e);oracle.update(caseSha256=fresh['caseSha256'],expectedPath=str(target),expectedSha256=sha(target))
 save(newroot/'input-index.json',source);save(newroot/'expected-index.json',expected)
 if family=='afbear3':shutil.copyfile(old/'boundary-expected-fields.json',newroot/'boundary-expected-fields.json')
save(OUT/'all-input-index.json',{'schema':'IFM.SP10.MatrixInputIndex.v1','status':'ProvenanceReboundNotEvaluated','cases':combined})
save(OUT/'exact-field-diff.json',{'schema':'IFM.SP10.CompiledProvenanceRebinding.v1','oldDomainSha256':OLD_SHA,'newDomainSha256':NEW_SHA,'oldMvid':OLD_MVID,'newMvid':NEW_MVID,'cases':changes,'strategyEvaluations':0,'databaseOperations':0})
print(OUT)
