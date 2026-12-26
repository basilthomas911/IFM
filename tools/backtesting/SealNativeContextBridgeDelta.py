"""Append-only SP16 managed context/scheduler evidence. No processes or databases started."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[2]
O=R/'.artifacts/sp16'/('normal-context-bridge-delta-v1-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def raw(p):return Path('\\\\?\\'+os.path.abspath(p)).read_bytes()
def pin(p):
 b=raw(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def copy(p,to):
 a=pin(p);q=O/to;Path('\\\\?\\'+str(q.parent)).mkdir(parents=True,exist_ok=True);Path('\\\\?\\'+str(q)).write_bytes(raw(p));b=pin(q)
 assert(a['Bytes'],a['Sha256'])==(b['Bytes'],b['Sha256']);return {'Source':a,'Frozen':b}
O.mkdir(parents=True,exist_ok=False)
sources=[Path(__file__),R/'tools/backtesting/SnapshotNativeCoreSources/NativeFeedActorContextBindings.cs',R/'tools/backtesting/SnapshotNativeCoreSources/NativeFeedActorContextBridge.cs',R/'tools/backtesting/SnapshotNativeCoreSources/NativeFeedSourceActorRuntime.cs',R/'tools/backtesting/SnapshotNativeCoreSources/README.md',R/'tools/backtesting/SnapshotNativeCoreSources/NativeFeedSourceActorRegistry.cs',R/'tools/backtesting/SnapshotNativeCoreSources/NativeFeedCoreSourceBindings.cs',R/'tools/backtesting/SnapshotNativeCoreSources.UnitTests/NativeCoreBindingTests.cs']
t=R/'.artifacts/sp16/core-source-bindings-v3/test-results/native-cross-container-and-prestart21.trx'
c=ET.fromstring(raw(t)).find('.//{*}Counters');assert int(c.attrib['total'])==int(c.attrib['passed'])==21 and int(c.attrib['failed'])==0
d=R/'tools/backtesting/SnapshotNativeCoreSources.UnitTests/bin/Debug/net11.0'
j={'Schema':'IFM.SP16.NormalContextBridgeAndSourceFamilyDelta.v1','AcceptedComponentOnly':True,'RootAdmitted':False,'FullFeedIntegrationQualified':False,
 'NativeProcessesStarted':0,'DatabaseOperations':0,'StrategyWorkflowInvocations':0,'FinancialLifecycleExecuted':False,
 'Sources':[copy(p,Path('sources')/p.relative_to(R))for p in sources],
 'PriorComponentSeal':pin(R/'.artifacts/sp16/normal-core-and-scheduler-v1-20261220T021157556973Z/manifest.json'),
 'Tests':{'Passed':21,'Receipt':copy(t,Path('evidence')/t.name)},
 'ConsumedClosure':[copy(p,Path('closure')/p.relative_to(d))for p in sorted(d.rglob('*'))if p.is_file()],
 'ActualComponentCoverage':['Actual MicrosoftDI/SimpleInjector context alias identity with real typed contexts, no actor starts','Source runtime compiled; only substituted-supervisor pre-start rejection tested, actual startup NOT qualified','Fixed genuine normal18-actor source registry, immutable returned arrays and exact original-registry identity; no actor startup claimed','Real normal ITI realtime/event context types with exact registered fact-only owner, replay clock, completion ingress and shared workflow','Default clock, absent fact owner and foreign completion resolver rejected before actor start','Genuine normal preparation and exact-EMA cold cycles called through actual awaited ReplayBusinessScheduler in controlled logical frame','Declared normal 15-second/250-ms cycle periods; one-shot registration, phase check, disposal and partial-conflict rollback'],
 'ExplicitLimits':['Controlled in-memory supervisor/container dependencies are not actual actor startup or NATS delivery','BusinessStart phase check is not a native primer receipt; closed owner must retain and authenticate genuine initialization separately','Missing genuine preparation remains unavailable; no Ready values fabricated'],
 'RemainingActualGates':['Closed source-family normal-root registration and actual supervisor lifecycle','Run-owned qualified SP04 seed/configuration/calendar/Guard-H2/indicator histories','Root-admitted W04 private PG/NATS/native controller/worker recipe','Actual Rust handshake/archive Apply-ACK-to-source-to-capture trace, durable audit and independent no-financial mutation proof']}
p=O/'manifest.json';p.write_text(json.dumps(j,indent=2),encoding='utf-8');print(json.dumps(pin(p)))
