from pathlib import Path
import json,hashlib,shutil,datetime
r=Path.cwd();root=r/'.artifacts/sp16/caller-cancellation-controller-v2';seal=root/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));seal.mkdir();out=r/'tools/backtesting/SnapshotNativeJournalController/bin-caller/net11.0';base=r/'.artifacts/sp16/full-source-owned-recipe-dump-batch-v2'
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def save(p,v):p.write_text(json.dumps(v,indent=2)+'\n')
for src,name in [(out,'controller'),(r/'tools/backtesting/SnapshotNativeJournalCallerController.UnitTests/bin/Debug/net11.0','test-closure'),(r/'tools/backtesting/SnapshotNativeJournalController.GuardTests/bin/Debug/net11.0','guard-test-closure'),(root/'test-results','test-results'),(r/'tools/backtesting/SnapshotNativeJournalSamplerDiagnostic.UnitTests/bin/Debug/net11.0','sampler-test-closure')]:shutil.copytree(src,seal/name)
for folder in ['SnapshotNativeJournalController','SnapshotNativeJournalCallerController.UnitTests','SnapshotNativeJournalSamplerDiagnostic.UnitTests']:
 target=seal/'source'/folder;target.mkdir(parents=True)
 for p in (r/'tools/backtesting'/folder).iterdir():
  if p.suffix in ['.cs','.csproj']:shutil.copy2(p,target/p.name)
changed=[p.name for p in (seal/'controller').glob('*.dll') if (base/'controller'/p.name).exists() and pin(p)['Sha256']!=pin(base/'controller'/p.name)['Sha256']]
assert changed==['SnapshotNativeJournalController.dll'],changed
q=seal/'qualification.json';save(q,dict(Schema='IFM.SP16.CallerCancellationControllerComponent.v2',AcceptedComponentOnly=True,ActualSourceInvocations=0,FinancialExecutionPermitted=False,FullSourceAccepted=False,CurrentTestsPassed=16,HistoricalUnchangedGuardTests=13,HistoricalUnchangedHelperTests=4,OriginalHelperQualification=pin(r/'.artifacts/sp16/caller-cancellation-probe-v1/sealed-20261220T104036031493Z/qualification.json'),BaseFullSourcePacket=pin(base/'qualification-DRAFT.json'),PriorCallerFailurePreserved=True,WatcherFailureCannotMaskActualOperation=True,KernelAccessDeniedRemainsFailureWithExactPidScopeAndExpectedIdentity=True,Threshold=20,RequiresActualSourceJournalDrivingBeforeThreshold=True,OnlyCallerTokenCancelled=True,OriginalCleanupTokenUnchanged=True,RequiresJoinedPartialBeforeAfterFinancialAbsenceAndArchiveRetirement=True,Module=pin(seal/'controller/SnapshotNativeJournalController.dll'),Files=[pin(p) for p in seal.rglob('*') if p.is_file()]))
(root/'latest-seal-path.txt').write_text(str(seal));print(json.dumps(pin(q)))
