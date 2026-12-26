from pathlib import Path
import json,hashlib,shutil,datetime
r=Path.cwd();root=r/'.artifacts/sp16/dump-gzip1-component-v1';d=root/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));d.mkdir()
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
for src,name in [(r/'tools/backtesting/SnapshotCaseResourcesGzip1Delta/bin/Debug/net11.0','module'),(r/'tools/backtesting/SnapshotCaseResourcesGzip1Delta.UnitTests/bin/Debug/net11.0','test-closure'),(root/'baseline-test-closure','baseline-test-closure'),(root/'test-results','test-results'),(root/'evidence','evidence')]:shutil.copytree(src,d/name)
for folder in ['SnapshotCaseResourcesGzip1Delta','SnapshotCaseResourcesGzip1Delta.UnitTests']:
 t=d/'source'/folder;t.mkdir(parents=True)
 for p in (r/'tools/backtesting'/folder).iterdir():
  if p.suffix in ['.cs','.csproj']:shutil.copy2(p,t/p.name)
changed=[]
for p in (r/'tools/backtesting/SnapshotCaseResourcesDumpBatchDelta').glob('*.cs'):
 if p.read_bytes()!=(r/'tools/backtesting/SnapshotCaseResourcesGzip1Delta'/p.name).read_bytes():changed.append(p.name)
assert changed==['CaseOwnedResourceBackend.Preservation.cs'],changed
q=dict(Schema='IFM.SP16.ExplicitGzip1CompleteArchiveComponent.v1',ComponentQualified=True,TestsPassed=110,ActualLowerCompressionDatabaseInvocations=0,FullSourceQualified=False,FinancialExecutionAllowed=False,OriginalBackendDeadlineSeconds=30,OriginalProfileAndBoundsUnchanged=True,FullCustomBodyAndOriginalCompleteRestoreDecodeCanaryHashRequirementsPreserved=True,DefaultNormalResourceOwnerUnchanged=True,ExplicitArgument='--compress=gzip:1',PriorActualDefaultCompressionDiagnostic=pin(r/'.artifacts/sp16/source-v2-dump-readonly-inspection-v1/diagnostic-bc6c8b085ce442768c0ad4057d0cd625/diagnostic-summary.json'),Baseline441Qualification=pin(r/'.artifacts/sp16/dump-logical-batching-v1/sealed-115832348280/qualification.json'),SelectedPgDump=pin(r/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin/pg_dump.exe'),Module=pin(d/'module/TomasAI.IFM.Application.Backtesting.CaseResources.dll'),Files=[pin(p)for p in d.rglob('*')if p.is_file()]);(d/'qualification.json').write_text(json.dumps(q,indent=2)+'\n');(root/'latest-seal-path.txt').write_text(str(d));print(json.dumps(pin(d/'qualification.json')));print(json.dumps(q['Module']))
