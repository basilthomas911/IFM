"""Append-only component seal. Never invokes a native/strategy/database/host."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[2];O=R/'.artifacts/sp16'/('normal-core-and-scheduler-v1-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def raw(p):return Path('\\\\?\\'+os.path.abspath(p)).read_bytes()
def pin(p):
 b=raw(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def copy(p,to):
 a=pin(p);q=O/to;Path('\\\\?\\'+str(q.parent)).mkdir(parents=True,exist_ok=True);Path('\\\\?\\'+str(q)).write_bytes(raw(p));b=pin(q)
 assert(a['Bytes'],a['Sha256'])==(b['Bytes'],b['Sha256']);return {'Source':a,'Frozen':b}
def save(name,value):
 p=O/name;p.write_text(json.dumps(value,indent=2),encoding='utf-8');return pin(p)
O.mkdir(parents=True,exist_ok=False);sources=[Path(__file__)]
for name in ['SnapshotNativeCoreSources','SnapshotNativeCoreSources.UnitTests','SnapshotNativeFeedOwner','SnapshotNativeFeedOwner.UnitTests','SnapshotNativeFeedDriver','SnapshotNativeFeedDriver.UnitTests']:
 sources.extend(p for p in (R/'tools/backtesting'/name).rglob('*')if p.is_file()and not{'bin','obj'}&set(p.parts))
j={'Schema':'IFM.SP16.NormalCoreAndAwaitedSchedulerComponentClosure.v1','AcceptedComponentOnly':True,'RootAdmitted':False,'FullFeedIntegrationQualified':False,'RuntimeFeedProfileEnabled':False,'NativeProcessStarted':False,'DatabaseOpened':False,'StrategyWorkflowInvocations':0,'FinancialLifecycleExecuted':False,'Sources':[copy(p,Path('sources')/p.relative_to(R))for p in sorted(set(sources))],'Suites':[],'ClosureManifests':[]}
for name,count in [('native-actual-async-scheduler.trx',22),('native-normal-owner-schedules25.trx',25),('native-normal-core-source-unavailable10.trx',10)]:
 p=R/'.artifacts/sp16/core-source-bindings-v1/test-results'/name;c=ET.fromstring(raw(p)).find('.//{*}Counters');assert int(c.attrib['total'])==int(c.attrib['passed'])==count and int(c.attrib['failed'])==0
 j['Suites'].append({'Passed':count,'Receipt':copy(p,Path('evidence')/name)})
for role,folder in [('core-bindings','SnapshotNativeCoreSources.UnitTests'),('owner','SnapshotNativeFeedOwner.UnitTests'),('driver','SnapshotNativeFeedDriver.UnitTests')]:
 d=R/'tools/backtesting'/folder/'bin/Debug/net11.0';files=[copy(p,Path('closure')/role/p.relative_to(d))for p in sorted(d.rglob('*'))if p.is_file()]
 j['ClosureManifests'].append(save('closure-'+role+'.json',{'Role':role,'Files':files}))
j['PriorPreservedNativeBuildAndOriginalInputs']=pin(R/'.artifacts/sp16/owned-native-composition-v1-20261220T013610470824Z/manifest.json')
j['CurrentCoreReferenceModules']=[pin(p)for p in sorted((R/'.artifacts/sp12/typed-protection-and-clock-v4-20261220T0106363622998Z/modules').glob('*.dll'))]
j['CompatibilityDelta']=['Existing awaited ReplayBusinessScheduler is actually dispatched; unfinished timer work remains joinable','Explicit per-frame callback cap rejects before another callback effect','One normal fact/capture/shared-workflow source leaf; no financial source owner or background physical polling','Normal preparation RefreshScheduledAsync preserves unavailable data without capture gating; cold reads outside signal capture']
j['RemainingActualGates']=['Normal ES tick/EMA/ATR/ITI actor startup and MS-DI/SimpleInjector context bridge','Reuse qualified SP04 local seed/published-policy/reference/calendar/Guard-H2 owning sources','Controller/worker FeedIntegration envelope with scoped W04 PG/NATS/SDK/native supervision','Genuine native handshake/archive/ApplyACK source-to-capture/audit trace and independent no-financial proof']
j['Scope']='22 driver +25 owner +10 Core component tests only. No native process, real actor/NATS host, database, strategy or financial lifecycle invocation. SP12 snapshot-supplied lifecycle remains independent of full indicator startup.'
print(json.dumps(save('manifest.json',j)))
