from pathlib import Path
import json,hashlib,shutil,datetime
b=Path.cwd();seal=b/'.artifacts/sp16/source-projector-access-v1'/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));seal.mkdir(parents=True)
def pin(p):return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def cp(p,d):d.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,d);return pin(d)
module=cp(b/'tools/backtesting/SnapshotNativeJournalProjectionAccess/bin/Debug/net11.0/SnapshotNativeJournalProjectionAccess.dll',seal/'module/SnapshotNativeJournalProjectionAccess.dll');sources=[]
for directory in ['SnapshotNativeJournalProjectionAccess','SnapshotNativeJournalProjectionAccess.UnitTests']:
 for p in (b/'tools/backtesting'/directory).glob('*'):
  if p.suffix in ['.cs','.csproj']:sources.append(cp(p,seal/'source'/directory/p.name))
for name in ['NatsWireResourceAccess.cs','NatsAuditedSocketFactory.cs','NatsJSDurableQueueTransport.cs','NatsAccessRoute.cs']:
 p=b/'TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/MessagingInfraV3'/name;sources.append(cp(p,seal/'selected-operation-source'/name))
p=b/'TomasAI.IFM.Framework.Messaging.Nats/NatsJSDurableReplayQueue.cs';sources.append(cp(p,seal/'selected-operation-source'/p.name))
closure=[cp(p,seal/'test-closure'/p.name) for p in (b/'tools/backtesting/SnapshotNativeJournalProjectionAccess.UnitTests/bin/Debug/net11.0').glob('*') if p.is_file()]
trx=b/'.artifacts/sp16/source-projector-access-v1/test-results/source-projector-exact-access-corrected-order.trx';test=cp(trx,seal/'test-results'/trx.name)
q={'Schema':'IFM.SP16.NativeSourceProjectorAccessComponent.v1','ComponentOnly':True,'RootAdmitted':False,'Passed':21,'ActualNativeRuns':0,'ActualDatabaseOperations':0,'ActualNatsConnections':0,'StrategyEvaluationPermitted':False,'StrategyReplayPermitted':False,'FinancialExecutionPermitted':False,'Module':module,'Sources':sources,'TestClosure':closure,'TestResult':test,'PreservedInitialTestOrderFailure':pin(b/'.artifacts/sp16/source-projector-access-v1/test-results/source-projector-exact-access.trx'),'OriginalSourceQualification':pin(b/'.artifacts/sp16/native-source-journal-component-v3/sealed-20261220T064605801072Z/qualification.json'),'ReferenceRelocation':pin(b/'.artifacts/sp16/jspolicyref-v1/relocation.json'),'Scope':'Adds20 exact normal source-projector queue resource rules on one owned account. Actual selected SDK guard methods exercised before controlled delegates; no network/evaluator. Actual owned native source recipe still needs qualification.'}
p=seal/'qualification.json';p.write_text(json.dumps(q,indent=2));print(json.dumps({'Qualification':pin(p),'Module':module,'TestFiles':len(closure)}))
