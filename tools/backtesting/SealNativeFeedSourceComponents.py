"""Append-only source/component evidence; never launches a worker, native child or database."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'.artifacts/sp16'/('native-source-health-components-v1-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def native(p):return '\\\\?\\'+os.path.abspath(p)
def raw(p):return Path(native(p)).read_bytes()
def pin(p):
 b=raw(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def copy(p,to):
 before=pin(p);q=OUT/to;Path(native(q.parent)).mkdir(parents=True,exist_ok=True);Path(native(q)).write_bytes(raw(p))
 after=pin(q)
 if before['Bytes']!=after['Bytes'] or before['Sha256']!=after['Sha256']:raise ValueError('copy mismatch')
 return {'Source':before,'Frozen':after}
def suite(relative,count):
 p=ROOT/relative;root=ET.fromstring(raw(p));counter=root.find('.//{*}Counters')
 if counter is None or int(counter.attrib['passed'])!=count or int(counter.attrib['total'])!=count or int(counter.attrib['failed'])!=0:raise ValueError('suite count')
 return {'Passed':count,'Skipped':0,'Evidence':copy(p,Path('evidence')/p.name)}
sources=[ROOT/'TomasAI.IFM.Application.MarketData/Contracts/IFuturesMarketSourceObserver.cs',ROOT/'TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailySnapshotMarketMemory.cs',ROOT/'TomasAI.IFM.Application.Backtesting.SnapshotIngress.UnitTests/MissingHealthPublicationTests.cs',Path(__file__)]
for name in ['SnapshotNativeFeedDriver','SnapshotNativeFeedDriver.UnitTests']:
 sources.extend(p for p in (ROOT/'tools/backtesting'/name).rglob('*')if p.is_file()and not{'bin','obj'}&set(p.parts))
OUT.mkdir(parents=True,exist_ok=False)
result={'Schema':'IFM.SP16.NativeSourceHealthComponentClosure.v1','AcceptedComponentOnly':True,
 'FullFeedIntegrationAccepted':False,'RuntimeProfileEnabled':False,'NativeProcessInvoked':False,'DatabaseOpened':False,
 'StrategyWorkflowInvokedByDriverTests':False,'FinancialLifecycleExecuted':False,
 'Scope':'Controlled managed native epochs with actual existing C# dispatcher/coordinator/primer/normal router; explicit health absence and genuine receipt cut semantics. Not physical Rust/ApplyACK/normal feed readiness or durable journal proof.',
 'Sources':[copy(p,Path('sources')/p.relative_to(ROOT))for p in sorted(set(sources))],
 'Suites':[suite('.artifacts/sp16/explicit-missing-health-v1/test-results/explicit-missing-health-provenance.trx',14),suite('.artifacts/sp16/native-causal-source-components-v1/test-results/native-causal-normal-preparation-19.trx',20)],'Closures':[]}
for name,relative in [('health','TomasAI.IFM.Application.Backtesting.SnapshotIngress.UnitTests/bin/Debug/net11.0'),('native-driver','tools/backtesting/SnapshotNativeFeedDriver.UnitTests/bin/Debug/net11.0')]:
 directory=ROOT/relative
 result['Closures'].append({'Name':name,'Files':[copy(p,Path('closure')/name/p.relative_to(directory))for p in sorted(directory.rglob('*'))if p.is_file()]})
result['References']=[pin(ROOT/p)for p in ['.artifacts/sp16/publication-bridge-reference-v1/TomasAI.IFM.Application.Backtesting.dll','.artifacts/sp16/native-feed-reference-v1/TomasAI.IFM.Application.MarketData.Rust.dll','.artifacts/sp16/explicit-missing-health-v1/reference/TomasAI.IFM.Application.MarketData.dll','.artifacts/sp18/fence-final/frozen-legacy-sb1-reference.json']]
result['PendingGates']=['Authenticated owned native process/module/ABI/archive/IPC ApplyACK and join under original budget','Actual prefix/checkpoint and indicator/cohort/preparation owners plus genuine completion and four-target capture','Independent observed-health owner binding','Normal workflow audit/projector/collector and scoped PostgreSQL/NATS/SDK access/no-financial proof','Committed original native cursor to durable exit journal association','Explicit worker source scenario/profile supervision and independent actual acceptance']
manifest=OUT/'manifest.json';manifest.write_text(json.dumps(result,indent=2),encoding='utf-8');print(json.dumps(pin(manifest)))
