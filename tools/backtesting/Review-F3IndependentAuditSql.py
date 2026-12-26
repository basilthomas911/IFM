"""Read-only review of the original independent audit SQL component evidence."""
from pathlib import Path
import json,hashlib,sys
root=Path(sys.argv[1]).resolve(); output=Path(sys.argv[2]).resolve()
if output.exists():raise ValueError('fresh review output required')
pins={}
def read(path):
 p=Path(path).resolve(); b=p.read_bytes();pins[str(p)]={'Path':str(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()};return json.loads(b)
def require(value,why):
 if not value:raise ValueError(why)
def pin(p):
 b=Path(p['Path']).read_bytes();require(len(b)==p.get('Bytes',p.get('Length')) and hashlib.sha256(b).hexdigest()==p['Sha256'],'changed original pin '+p['Path']);pins[p['Path']]={'Path':p['Path'],'Bytes':len(b),'Sha256':p['Sha256']}
w=read(root/'root-invocation.json'); e=read(root/'independent-audit-sql-evidence.json'); a=read(w['AdmissionPath'])
require(pins[str(Path(w['AdmissionPath']).resolve())]['Sha256']==w['AdmissionSha256'] and a['Admitted'],'exact reviewed admission')
for p in a['Pins']:pin(p)
require(w['ControllerExitCode']==0 and w['ControllerJoined'] and w['ConsoleJoined'] and not w['PrimaryFailure'] and not w['CleanupFailures'] and not w['UncertainResourcesRetained'],'actual controller/console joined cleanly')
require(e['Status']=='Passed' and e['ProbeJoined'] and not e['FinancialLifecycleExecuted'] and not e['StrategyEvaluated'] and not e['OriginalClusterStarted'],'actual audit component only')
actuals=list(root.rglob('actual-independent-audit-sql.json'));require(len(actuals)==1,'one original SQL audit observation required');x=read(actuals[0])
require(x['Counts']==[1,0,0] and x['OriginalSourceEvents']==1 and x['ObservedSnapshotHash']==x['SnapshotHash'],'actual original source and initial snapshot projection')
s=x['Status'];require(s['Committed']==1 and s['Dropped']==0 and s['AppendUnconfirmed']==0 and s['DeliveryUnconfirmed']==0 and s['ActiveAppends']==0 and s['UnjoinedAppends']==0,'actual writer committed and joined without dropped/unconfirmed append')
require(x['FinancialFrameAlreadyReleased'] and not x['StrategyEvaluated'] and not x['FinancialOrdersSubmitted'],'independent audit after financial frame release')
ret=e['Retirement'];require(ret['Step']=='retired' and ret['Facts']['databaseRemoved'] and ret['Facts']['principalRemoved'],'owned DB/principal retirement')
manifest=root/'runtime/preserved'/ret['RunId'].replace('-','')/'preservation-manifest.json';m=read(manifest)
require(pins[str(manifest.resolve())]['Sha256']==ret['Facts']['preservationManifestSha256'] and m['WorkerJoined'] and m['AdmissionClosed'] and not m['PendingObligations'],'original preservation and join')
for p in m['Originals']:pin(p)
stops=list(root.glob('postgres-stop-*.json'));require(len(stops)==1,'actual PostgreSQL stop observation');stop=read(stops[0]);require(stop['PostmasterPidAbsent'] and stop['SelectedPortAbsent'] and stop['Stop']['ExitCode']==0,'actual private PG stopped')
output.parent.mkdir(parents=True,exist_ok=True);output.write_text(json.dumps({'Contract':'F3.IndependentAuditSqlOfflineReview.v1','Accepted':True,'Root':str(root),'SnapshotHash':x['SnapshotHash'],'SourceEvents':1,'ReadModelRows':[1,0,0],'FinancialFrameReleasedBeforeAuditAppend':True,'DevelopmentStarted':False,'LifecycleExecuted':False,'FinancialReadinessGranted':False,'Pins':list(pins.values())},indent=2))
print(json.dumps({'Accepted':True,'Pins':len(pins),'Output':str(output)}))
