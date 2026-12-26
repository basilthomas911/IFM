from pathlib import Path
import json,hashlib,shutil,datetime
r=Path.cwd();d=r/'.artifacts/sp16/dump-stage-diagnostic-v1'/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));d.mkdir()
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
for src,name in [(r/'tools/backtesting/SnapshotDumpStageProbe/bin/Debug/net11.0','tool'),(r/'tools/backtesting/SnapshotDumpStageProbe.UnitTests/bin/Debug/net11.0','test-closure'),(r/'.artifacts/sp16/dump-stage-diagnostic-v1/test-results','test-results')]:shutil.copytree(src,d/name)
for folder in ['SnapshotDumpStageProbe','SnapshotDumpStageProbe.UnitTests']:
 target=d/'source'/folder;target.mkdir(parents=True)
 for p in (r/'tools/backtesting'/folder).iterdir():
  if p.suffix in ['.cs','.csproj']:shutil.copy2(p,target/p.name)
q=dict(Schema='IFM.SP16.ReadOnlyCloneDumpStageComponent.v1',ComponentOnly=True,TestsPassed=10,OriginalFailedTestRetained=True,ActualDatabaseOrDumpInvocations=0,FinancialExecutionAllowed=False,SourceQualificationAccepted=False,PerModeDeadlineSeconds=30,MaximumOutputBytes=536870912,Modes=['Discard','FileWriteThrough'],CompressionArgumentAdded=False,ActualFences='AuthenticatedClonePostmasterIdentity_NotOriginalCaseControl',Files=[pin(p) for p in d.rglob('*') if p.is_file()]);(d/'qualification.json').write_text(json.dumps(q,indent=2)+'\n');(r/'.artifacts/sp16/dump-stage-diagnostic-v1/latest-seal-path.txt').write_text(str(d));print(json.dumps(pin(d/'qualification.json')))
