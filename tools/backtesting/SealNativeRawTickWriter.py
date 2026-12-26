"""Preserve candidate infrastructure source/consumed binaries. No database/native/strategy invocation."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[2];O=R/'.artifacts/sp16'/('raw-tick-port-pg-component-v1-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def raw(p):return Path('\\\\?\\'+os.path.abspath(p)).read_bytes()
def pin(p):
 b=raw(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def copy(p,to):
 a=pin(p);q=O/to;Path('\\\\?\\'+str(q.parent)).mkdir(parents=True,exist_ok=True);Path('\\\\?\\'+str(q)).write_bytes(raw(p));b=pin(q);assert(a['Bytes'],a['Sha256'])==(b['Bytes'],b['Sha256']);return {'Source':a,'Frozen':b}
def save(name,value):
 p=O/name;p.write_text(json.dumps(value,indent=2));return pin(p)
O.mkdir(parents=True,exist_ok=False);sources=[Path(__file__)]
folders=['TomasAI.IFM.Domain.MarketData.Feed','tools/backtesting/SnapshotNativeFeedDomainComponent','tools/backtesting/SnapshotNativeRawTickStore','tools/backtesting/SnapshotNativeTickWriter.UnitTests','tools/backtesting/SnapshotNativeCoreSources','tools/backtesting/SnapshotNativeCoreSources.UnitTests','tools/backtesting/SnapshotNativeFeedOwner','tools/backtesting/SnapshotNativeFeedOwner.UnitTests']
for name in folders:sources.extend(p for p in(R/name).rglob('*')if p.is_file()and p.suffix in{'.cs','.csproj','.md','.json'}and not{'bin','obj'}&set(p.parts))
sources+=[R/'TomasAI.IFM.Domain.MarketData.Feed.UnitTests/TickAggregation/TickAggregationRealtimeArchitectureTests.cs',R/'tools/backtesting/SnapshotNormalQualificationHost/NormalSourcePrivateResources.cs']
j={'Schema':'IFM.SP16.RawTickPortPostgresComponent.v1','AcceptedManagedComponentOnly':True,'PostgresAdapterCompiled':True,'PostgresAdapterActuallyInvoked':False,'FullFeedIntegrationQualified':False,'RootAdmitted':False,'NativeProcessesStarted':0,'DatabaseOperations':0,'StrategyWorkflowInvocations':0,'FinancialLifecycleExecuted':False,'Sources':[copy(p,Path('source')/p.relative_to(R))for p in sorted(set(sources))],'Suites':[],'ClosureManifests':[]}
for name,count in [('raw-writer-default-and-column-components20-final.trx',20),('source-root-latest-domain-reference22.trx',22),('source-family-awaited-owner28.trx',28)]:
 p=R/'.artifacts/sp16/raw-tick-writer-component-v1/test-results'/name;c=ET.fromstring(raw(p)).find('.//{*}Counters');assert int(c.attrib['total'])==int(c.attrib['passed'])==count and int(c.attrib['failed'])==0;j['Suites'].append({'Passed':count,'Receipt':copy(p,Path('evidence')/name)})
for role,folder in [('writer','SnapshotNativeTickWriter.UnitTests'),('core','SnapshotNativeCoreSources.UnitTests'),('owner','SnapshotNativeFeedOwner.UnitTests')]:
 d=R/'tools/backtesting'/folder/'bin/Debug/net11.0';files=[copy(p,Path('closure')/role/p.relative_to(d))for p in sorted(d.rglob('*'))if p.is_file()];j['ClosureManifests'].append(save('closure-'+role+'.json',{'Role':role,'Files':files}))
j['NewFeedAndPgAdapter']=[pin(R/'tools/backtesting'/f/'bin/Debug/net11.0'/n)for f,n in [('SnapshotNativeFeedDomainComponent','TomasAI.IFM.Domain.MarketData.Feed.dll'),('SnapshotNativeRawTickStore','SnapshotNativeRawTickStore.dll')]]
j['PriorPreservedSeal']=pin(R/'.artifacts/sp16/readonly-seed-composition-v1-20261220T023651379900Z/manifest.json')
j['CompatibilityDelta']=['Only mechanical two-method normalized source persistence port in the real TickAggregationRealtimeProjector; default constructors/Scylla writes remain and preserved9 existing architecture checks pass','Real owned-PG adapter persists all39 event columns and17 quote-cell columns, original encoded bytes and separately retained ignored transport headers; actual commit/readback is UNINVOKED pending Root qualification','Pure exact-nanosecond/uint/nullable-price/pooled-copy and complete-column reconstruction negatives pass; no fake database used','Source actor registry corrected to normal IActor<T> service keys, fixed18 source implementations plus5 actual readonly preparation query owners','Original source lifecycle is awaited after genuine primer and retains cleanup failure while stopping remaining normal owners']
j['RequiredRootSqlQualification']='Invoke NativeTickStoreSqlQualifier.RunAsync using an actually verified fresh private SnapshotBoundPostgres and independently inspect financial absence; controlled source DTOs qualify SQL component only, not native delivery.'
j['RemainingActualGates']=['Actual owned PostgreSQL adapter/schema/UNNEST/readback and negative qualification','Closed normal source-root facade/private resource bindings and authentic SP04 input materialization','Supervised actual source/audit actor startup, native handshake/archive/Apply-ACK-to-capture trace','Independent source/financial observations, owned preservation and authenticated retirement']
print(json.dumps(save('manifest.json',j)))
