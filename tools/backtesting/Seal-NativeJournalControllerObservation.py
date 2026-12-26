from pathlib import Path
import json,hashlib,shutil,datetime,xml.etree.ElementTree as ET
b=Path.cwd();seal=b/'.artifacts/sp16/controller-source-observer-v1'/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));seal.mkdir(parents=True)
def pin(p):return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def cp(p,d):d.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,d);return pin(d)
module=cp(b/'tools/backtesting/SnapshotNativeJournalControllerObservation/bin/Debug/net11.0/SnapshotNativeJournalControllerObservation.dll',seal/'module/SnapshotNativeJournalControllerObservation.dll');sources=[]
for directory in ['SnapshotNativeJournalControllerObservation','SnapshotNativeJournalControllerObservation.UnitTests']:
 for p in (b/'tools/backtesting'/directory).glob('*'):
  if p.suffix in ['.cs','.csproj','.md']:sources.append(cp(p,seal/'source'/directory/p.name))
closure=[cp(p,seal/'test-closure'/p.name) for p in (b/'tools/backtesting/SnapshotNativeJournalControllerObservation.UnitTests/bin/Debug/net11.0').glob('*') if p.is_file()]
trx=b/'.artifacts/sp16/controller-source-observer-v1/test-results/controller-readonly-observer23.trx';counts=ET.parse(trx).find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters').attrib
if counts['passed']!='23' or counts['failed']!='0':raise Exception(counts)
q={'Schema':'IFM.SP16.ControllerSourceObservationComponent.v1','ComponentOnly':True,'RootAdmitted':False,'Passed':23,'ActualDatabaseConnections':0,'ActualSqlAuthentication':False,'ActualNativeRuns':0,'StrategyEvaluations':0,'FinancialExecutionPermitted':False,'Module':module,'Sources':sources,'TestClosure':closure,'TestResult':cp(trx,seal/'test-results'/trx.name),'OriginalSourceQualification':pin(b/'.artifacts/sp16/native-source-journal-component-v3/sealed-20261220T064605801072Z/qualification.json'),'ReferenceRelocation':pin(b/'.artifacts/sp16/jspolicyref-v1/relocation.json'),'Scope':'Controller-only opaque exact-owned-database administrator readonly observer and V3 source-operation shim. Actual factory cannot return without genuine identity/marker/readonly SQL. Focused tests cover pre-IO binding rejections, actual-observation guard tuples, original budget identity, no credential/DI escape, and exact bounded scan preservation. No real SQL run by agent.'}
p=seal/'qualification.json';p.write_text(json.dumps(q,indent=2));print(json.dumps({'Qualification':pin(p),'Module':module,'ClosureFiles':len(closure)}))
