"""Create FALSE-only research invocation recipes; no infrastructure calls."""
import json,pathlib,shutil,hashlib
ROOT=pathlib.Path(__file__).resolve().parents[3]
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def write(p,v):p.write_text(json.dumps(v,indent=2)+'\n',encoding='utf-8')
def load(p):return json.loads(p.read_bytes())
out=ROOT/'.artifacts/sp15/nov3-research-control-DRAFT-v2';out.mkdir(exist_ok=False)
prior=ROOT/'.artifacts/sp15/nov3-research-control-DRAFT-v1';roles=ROOT/'.artifacts/sp11a/bootstrap-research-preservation-v1-20261220';source=ROOT/'.artifacts/sp15/nov3-shared-source-component-v2';bundle=source/'case-bundle'
transport=load(prior/'transport-DRAFT.json');transport.update(Schema='SP15.SourceOnlyNonfinancialResearchControlDraft.v2',SourcePreparationQualification=pin(source/'qualification.json'),ControllerPreservationQualification=pin(ROOT/'.artifacts/sp15/research-preservation-controller-component-v1/qualification.json'),BootstrapCompatibility=pin(roles/'compatibility-manifest.json'),Admitted=False)
write(out/'transport-DRAFT.json',transport)
gate=load(prior/'admission-DRAFT.json')
for name,path in dict(ControllerManifest=roles/'controller/runtime-bootstrap-SnapshotWorkflowResearchComparison.json',WorkerManifest=roles/'worker/runtime-bootstrap-SnapshotWorkflowResearchComparison.json',Profile=roles/'worker/profiles/SnapshotWorkflowResearchComparison/profile.json',EffectPolicy=roles/'worker/profiles/SnapshotWorkflowResearchComparison/effect-policy.json',AdministrativeResources=roles/'worker/profiles/SnapshotWorkflowResearchComparison/resources.json',ControlQualification=out/'transport-DRAFT.json').items():gate[name]=pin(path)
copy=out/'controller-evidence-policy.json';shutil.copyfile(gate['ControllerEvidencePolicy']['Path'],copy);gate['ControllerEvidencePolicy']=pin(copy);gate['BootstrapQualified']=False;gate['FinancialExecutionPermitted']=False;write(out/'admission-DRAFT.json',gate)
batch=load(prior/'batch-DRAFT.json');batch['ControllerExecutable']=pin(roles/'controller/SnapshotControllerProbe.exe');batch['Admitted']=False
item=batch['Cases'][0]
for name,path in dict(CaseFile=bundle/'case.json',ClockFile=bundle/'clock.json',SourceArtifactRoster=bundle/'source-artifacts.json',Admission=out/'admission-DRAFT.json').items():item[name]=pin(path)
write(out/'batch-DRAFT.json',batch)
pins=[]
def verify(v):
 if isinstance(v,dict):
  if {'Path','Bytes','Sha256'}<=v.keys():
   actual=pin(pathlib.Path(v['Path']));assert actual['Bytes']==v['Bytes'] and actual['Sha256']==v['Sha256'];pins.append(actual)
  else:
   for x in v.values():verify(x)
 elif isinstance(v,list):
  for x in v:verify(x)
for p in ('transport-DRAFT.json','admission-DRAFT.json','batch-DRAFT.json'):verify(load(out/p))
verify(load(bundle/'source-artifacts.json'))
write(out/'draft-pin-verification.json',dict(Schema='SP15.FalseRecipePins.v1',Admitted=False,VerifiedPins=pins,StrategyInvoked=False,DatabaseInvoked=False,FinancialLifecycleExecuted=False))
print(json.dumps(dict(Batch=pin(out/'batch-DRAFT.json'),Admission=pin(out/'admission-DRAFT.json'),VerifiedPinCount=len(pins)),indent=2))
