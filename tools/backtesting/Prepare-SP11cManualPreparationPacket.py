from pathlib import Path
import json,hashlib,shutil,datetime
R=Path(__file__).resolve().parents[2]
old=R/'.artifacts/sp11c/prepared-normal-owned-v1/20261220T115950042280Z'
P=old.parent/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');P.mkdir()
def pin(p):
 p=Path(p).resolve();return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def write(p,v):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(v,indent=2));return pin(p)
def remap(v):
 if isinstance(v,str):return v.replace(str(old),str(P))
 if isinstance(v,list):return [remap(x) for x in v]
 if isinstance(v,dict):return {k:remap(x) for k,x in v.items()}
 return v
changes=[];ad=json.loads((old/'preparation-owner-admission-DRAFT.json').read_text())
for role,field in [('owner','OwnerPackage'),('child','ChildPackage')]:
 shutil.copytree(old/role,P/role)
 for ext in ['dll','pdb']:
  name='SnapshotPreparedHistoryNormalRoot.'+ext;shutil.copy2(R/'.artifacts/sp11c/prepared-normal-root-v1/root-component-v20'/name,P/role/name)
 for ext in ['dll','pdb']:
  name='SnapshotPreparationController.'+ext;shutil.copy2(R/'.artifacts/sp11c/preparation-controller-v7/component'/name,P/role/name)
 for f in (P/role).glob('*.dll'):
  before=pin(old/role/f.name);after=pin(f)
  if before['Sha256']!=after['Sha256']:
   assert f.name in ['SnapshotPreparedHistoryNormalRoot.dll','SnapshotPreparationController.dll'];changes.append({'Role':role,'Before':before,'After':after})
 m=remap(json.loads((old/role/'runtime-component-preparation.json').read_text()))
 for f in m['Files']:
  q=Path(f['Path']);f.update(pin(q))
 m['EntryAssembly']=pin(P/role/Path(m['EntryAssembly']['Path']).name)
 ad[field]=write(P/role/'runtime-component-preparation.json',m)
write(P/'preparation-owner-admission-DRAFT.json',ad)
source=[]
for d in ['SnapshotPreparedHistoryNormalRoot','SnapshotPreparationMetadataPolicy.UnitTests','SnapshotPreparationController','SnapshotPreparationController.GuardTests','SnapshotPreparationOwned.UnitTests']:
 for f in (R/'tools/backtesting'/d).rglob('*'):
  if f.is_file() and not {'bin','obj'}.intersection(f.relative_to(R/'tools/backtesting'/d).parts):
   q=P/'source'/f.relative_to(R);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q);source.append({'Original':pin(f),'Copy':pin(q)})
shutil.copytree(R/'tools/backtesting/SnapshotPreparationMetadataPolicy.UnitTests/bin/Debug/net11.0',P/'qualification/policy-tests')
shutil.copytree(R/'.artifacts/sp11c/preparation-manual-owner-v1/test-results',P/'qualification/test-results')
write(P/'qualification/dependency-delta.json',{'Changes':changes,'Previous':pin(old/'qualification/qualification.json'),'OnlyChange':'Exact genuine manual preparation owner, full facade dependency preflight, owning assigned parameter metadata wire identities','LimitsAndProfileAndDataUnchanged':True,'FinancialReady':False})
write(P/'qualification/source-index.json',{'Files':source})
write(P/'qualification/draft.json',{'Schema':'IFM.SP11c.OwnedMetadataPolicyComponent.v1','ComponentQualified':False,'ActualNormalPreparationQualified':False,'FinancialReady':False,'FocusedChecks':4,'OriginalFailure':'sp11c-preparation-423fc8e8029f4ceeb438b065b5b39bd9','FalseAdmission':pin(P/'preparation-owner-admission-DRAFT.json'),'BaseQualification':pin(old/'qualification/qualification.json')})
print(P)
