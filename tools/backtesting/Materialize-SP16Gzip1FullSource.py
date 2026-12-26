from pathlib import Path
import json,hashlib,shutil
r=Path.cwd();base=r/'.artifacts/sp16/full-source-owned-recipe-dump-batch-v2';dest=r/'.artifacts/sp16/full-source-owned-recipe-gzip1-v1';dest.mkdir();leaf=Path((r/'.artifacts/sp16/dump-gzip1-component-v1/latest-seal-path.txt').read_text())
def pin(p):p=Path(p).resolve();return {'Path':str(p),'Length':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def save(p,v):p.write_text(json.dumps(v,indent=2)+'\n')
for n in ['controller','inputs','tools']:
 if(base/n).exists():shutil.copytree(base/n,dest/n)
shutil.copy2(leaf/'module/TomasAI.IFM.Application.Backtesting.CaseResources.dll',dest/'controller/TomasAI.IFM.Application.Backtesting.CaseResources.dll')
s=dest/'source-composition-qualification.json';save(s,{'Schema':'IFM.SP16.FullSourceGzip1Composite.v1','RootAdmitted':False,'ActualInvocations':0,'FinancialExecutionPermitted':False,'FullSourceQualificationAccepted':False,'BaselineComposition':pin(base/'source-composition-qualification.json'),'ExplicitGzip1Qualification':pin(leaf/'qualification.json'),'SelectedChangedModule':pin(dest/'controller/TomasAI.IFM.Application.Backtesting.CaseResources.dll'),'OriginalModule':pin(base/'controller/TomasAI.IFM.Application.Backtesting.CaseResources.dll'),'ExplicitCompressionArgument':'--compress=gzip:1','BackendPhysicalTimeoutSeconds':30,'ProfileBudgetsUnchanged':True})
a=json.loads((base/'root-admission-DRAFT.json').read_text());a['Admitted']=False
def rebase(v):
 if isinstance(v,dict):
  if {'Path','Length','Sha256'}<=v.keys() and Path(v['Path']).is_relative_to(base):return pin(dest/Path(v['Path']).relative_to(base))
  return {k:rebase(x)for k,x in v.items()}
 if isinstance(v,list):return[rebase(x)for x in v]
 return v
a=rebase(a);a['SourceQualification']=pin(s);save(dest/'root-admission-DRAFT.json',a)
print(dest);print(pin(dest/'root-admission-DRAFT.json'))
