from pathlib import Path
import json,hashlib,shutil,sys
r=Path.cwd();root=Path(sys.argv[1])if len(sys.argv)>1 else Path((r/'.artifacts/sp11c/final-shared-candidate-v2/current-path.txt').read_text());old=r/'.artifacts/sp11c/shared-combined-reference-v3/root-admitted-v2';normal=r/'.artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z';out=root/'false-packets';out.mkdir(exist_ok=True)
def read(p):return json.loads(Path(p).read_text())
def pin(p):p=Path(p).resolve();return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def save(p,x):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(x,indent=2)+'\n')
# Existing source/test receipts remain historical. This is a false final-candidate bootstrap review only.
save(out/'control-qualification-FALSE.json',{'Schema':'IFM.SP11c.FinalCandidateControlReview.v2','RootAccepted':False,'ActualInvocations':0,'Status':'Component suites only; selected Core10f53+Reference70f589 qualified; actual normal/matrix/fresh-repeat still pending','RoleInventory':pin(root/'delta-inventory.json')})
save(out/'shared-source-qualification-FALSE.json',{'Schema':'IFM.SP11c.FinalCandidateSharedSourceReview.v2','RootAccepted':False,'FinancialProfileEnabled':False,'ActualInvocations':0,'CandidateStatus':pin(root/'candidate-status.json'),'ComponentRuns':pin(root/'test-execution-results.json')})
for p in ['SnapshotDecision','StatefulSnapshotSequence']:
 a=read(old/f'root-admission-{p}.json');a['BootstrapQualified']=False;a['FinancialExecutionPermitted']=False
 a['ControllerManifest']=pin(root/'controller'/f'runtime-component-{p}.json');a['WorkerManifest']=pin(root/'worker'/f'runtime-component-{p}.json')
 for k,f in [('Profile','profile.json'),('EffectPolicy','effect-policy.json'),('AdministrativeResources','resources.json')]:a[k]=pin(root/'worker/profiles'/p/f)
 a['ControlQualification']=pin(out/'control-qualification-FALSE.json');a['SharedSourceQualification']=pin(out/'shared-source-qualification-FALSE.json');save(out/f'admission-{p}-FALSE.json',a)
for original,target in [('root-matrix16-reviewed-v2.json','matrix16-FALSE.json'),('root-fresh-repeat-reviewed-v2.json','fresh-repeat-FALSE.json')]:
 path=old/original
 if not path.exists():
  candidates=[p for p in old.glob('*.json')if ('repeat'in p.name)==('repeat'in original) and 'matrix'in p.name if 'Cases'in read(p)]
  if not candidates and 'repeat'in original:candidates=list((r/'.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z').glob('root-fresh-opening-repeat-batch-v13.json'))
  if not candidates:raise Exception('Missing original batch '+original)
  path=candidates[0]
 x=read(path);x['ControllerExecutable']=pin(root/'controller/SnapshotControllerProbe.exe')
 for c in x['Cases']:
  profile='StatefulSnapshotSequence'if 'StatefulSnapshotSequence'in c['Admission']['Path']else'SnapshotDecision';c['Admission']=pin(out/f'admission-{profile}-FALSE.json')
 save(out/target,x)
# Reuse exactly accepted normal input/profile/source and infrastructure pins; only role packages change.
a=read(normal/'normal-owner-admission-DRAFT.json');a['RootAdmitted']=False;a['OwnerPackage']=pin(root/'normal-owner/runtime-component-normal.json');a['ChildPackage']=pin(root/'normal-child/runtime-component-normal.json');save(out/'normal-admission-FALSE.json',a)
corpus=[]
for f in sorted((r/'.artifacts/sp11c/root-final-shared-matrix-v1').glob('*/verification-inputs.json')):
 x=read(f);corpus.append({'CaseId':f.parent.name,'Case':x['Case'],'Expected':x.get('Expected',x.get('IndependentOracle')),'BoundaryOracle':x.get('BoundaryOracle')})
save(out/'unchanged-case-oracle-index.json',{'Schema':'IFM.SP11c.UnchangedAcceptedCaseOracleIndex.v1','RebindingPerformed':False,'Reason':'Tradeaa8 and contracts remain exact; actual compiled Trade policy/protection refs unchanged, so no technical/data rebind required. Core/Reference additive owners are explicit role dependencies.','Cases':corpus,'LegacyMorningBullFinancialOracle':pin(r/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json')})
print(out)
