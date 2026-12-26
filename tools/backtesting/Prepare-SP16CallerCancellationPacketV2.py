from pathlib import Path
import json,hashlib,shutil
r=Path.cwd();root=r/'.artifacts/sp16/caller-cancellation-controller-v2';seal=Path((root/'latest-seal-path.txt').read_text());base=r/'.artifacts/sp16/full-source-owned-recipe-dump-batch-v2';packet=r/'.artifacts/sp16/source-caller-cancellation-owned-recipe-v2'
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def save(p,v):p.write_text(json.dumps(v,indent=2)+'\n')
packet.mkdir(exist_ok=True)
for n in ['controller','inputs','tools']:
 if (base/n).exists():shutil.copytree(base/n,packet/n,dirs_exist_ok=True)
for n in ['SnapshotNativeJournalController.exe','SnapshotNativeJournalController.dll','SnapshotNativeJournalController.pdb','SnapshotNativeJournalController.deps.json','SnapshotNativeJournalController.runtimeconfig.json','SnapshotNativeJournalCallerCancellation.dll']:shutil.copy2(seal/'controller'/n,packet/'controller'/n)
s=packet/'source-composition-qualification.json';save(s,dict(Schema='IFM.SP16.CallerCancellationComposite.v2',RootAdmitted=False,SourceComponent=pin(seal/'qualification.json'),BaseFullSourceComposition=pin(base/'source-composition-qualification.json'),ActualInvocations=0,DiagnosticOnly=True,FullSourceAccepted=False,CallerAcknowledgmentProgressThreshold=20,OriginalPhysicalProfileUnchanged=True,FinancialExecutionPermitted=False))
a=json.loads((base/'root-admission-DRAFT.json').read_text())
def rebase(v):
 if isinstance(v,dict):
  if {'Path','Length','Sha256'}<=v.keys() and Path(v['Path']).is_relative_to(base):return pin(packet/Path(v['Path']).relative_to(base))
  return {k:rebase(x) for k,x in v.items()}
 if isinstance(v,list):return [rebase(x) for x in v]
 return v
a=rebase(a);a['Admitted']=False;a['SourceQualification']=pin(s);a['Pins'].append(pin(packet/'controller/SnapshotNativeJournalCallerCancellation.dll'));a['CallerCancellationDiagnosticOnly']=True;a['FullSourceAccepted']=False;save(packet/'root-admission-DRAFT.json',a)
count=0
def verify(v):
 global count
 if isinstance(v,dict):
  if {'Path','Length','Sha256'}<=v.keys():assert pin(v['Path'])==v;count+=1
  else:
   for x in v.values():verify(x)
 elif isinstance(v,list):
  for x in v:verify(x)
verify(a);roster={x['Path'].casefold():x for x in a['Pins']}
for n in ['SnapshotNativeJournalController.exe','SnapshotNativeJournalController.dll']:
 p=pin(packet/'controller'/n);assert roster[p['Path'].casefold()]==p
assert a['ControllerExecutable']==pin(packet/'controller/SnapshotNativeJournalController.exe');assert len(roster)==len(a['Pins'])
save(packet/'qualification-DRAFT.json',dict(Schema='IFM.SP16.CallerCancellationOwnedDraft.v2',RootAdmitted=False,Admission=pin(packet/'root-admission-DRAFT.json'),Component=pin(seal/'qualification.json'),VerifiedPinReferences=count,DistinctPins=len(roster),CallerCancellationDiagnosticOnly=True,FullSourceAccepted=False,ActualInvocations=0));print(json.dumps(pin(packet/'root-admission-DRAFT.json')));print(json.dumps(pin(packet/'qualification-DRAFT.json')))
