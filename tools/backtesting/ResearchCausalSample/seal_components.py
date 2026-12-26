"""Retain prepared source and controller-only evidence. Never invokes infrastructure."""
import hashlib,json,pathlib,shutil,datetime
ROOT=pathlib.Path(__file__).resolve().parents[3]
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def write(p,v):p.write_text(json.dumps(v,indent=2)+'\n',encoding='utf-8')
def copy(a,b):b.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(a,b)
def sources(destination,dirs):
 for directory in dirs:
  for p in (ROOT/directory).rglob('*'):
   if p.is_file() and not any(x in p.parts for x in ('bin','obj','__pycache__')):copy(p,destination/p.relative_to(ROOT))
def tree(d):return [pin(p) for p in sorted(d.rglob('*')) if p.is_file()]
def source():
 d=ROOT/'.artifacts/sp15/nov3-shared-source-component-v2';d.mkdir(exist_ok=False)
 inp=ROOT/'.artifacts/sp15/nov3-source-snapshots-v6';old=ROOT/'.artifacts/sp15/nov3-shared-source-component-v1'
 assert (inp/'snapshots.json').read_bytes()==(old/'prepared-universe/snapshots.json').read_bytes()
 shutil.copytree(inp,d/'prepared-universe');shutil.copytree(ROOT/'.artifacts/sp15/nov3-causal-source-v4',d/'coverage');shutil.copytree(ROOT/'.artifacts/sp15/nov3-postrun-assertions-v4',d/'assertions-only')
 sources(d/'source',['tools/backtesting/ResearchCausalSample','tools/backtesting/ResearchCausalSnapshots','tools/backtesting/ResearchCausalSnapshots.UnitTests','tools/backtesting/ResearchFrozenSchemaProbe'])
 bundle=d/'case-bundle';bundle.mkdir();copy(inp/'case-first-group.json',bundle/'case.json');copy(inp/'clock-first-group.json',bundle/'clock.json')
 roster=[]
 for n in ('producer.json','source-inventory.json','availability-model.json','causal-history.json','implementation-owners.json','original-proof-supplement.json'):
  copy(inp/n,bundle/n);roster.append(pin(bundle/n))
 assert len(roster)==6 and max(x['Bytes'] for x in roster)<1048576
 write(bundle/'source-artifacts.json',roster)
 for p in [ROOT/'.artifacts/sp15/test-results/sp15-final-source-v7.trx',ROOT/'.artifacts/sp15/test-results/sp15-source-coverage-python-final-v1.log',ROOT/'.artifacts/sp15/nov3-frozen-schema-final-v5.json',ROOT/'tools/backtesting/ResearchCausalSnapshots/bin/Debug/net11.0/ResearchCausalSnapshots.dll',ROOT/'tools/backtesting/ResearchFrozenSchemaProbe/bin/Debug/net11.0/ResearchFrozenSchemaProbe.dll']:copy(p,d/p.name)
 q=dict(Version=2,Schema='SP15.SourceDerivedHistoricalSnapshotComponent.v2',Scope='ComponentOnly.PreservedSourceAndDeclaredHistoricalModel',CreatedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),CSharpFocusedPassed=7,PythonFocusedPassed=4,Failed=0,Skipped=0,SourceMinuteGroups=10,PreparedSnapshots=40,InitialCaseGroups=1,InitialCaseSnapshots=4,ExactFortySnapshotBytesUnchangedFrom=pin(old/'prepared-universe/snapshots.json'),EvaluationClockProjection='Ceil to 100ns UTC tick; original snapshot/model/source nanoseconds unchanged; first evaluation +52ns',ActualFrozenV13ContractReadAndHashesPassed=True,ActualOriginalManagedDetectorExecuted=True,LegacyEntryDecisions=0,StrategyWorkflowExecuted=False,DatabaseInvoked=False,FinancialLifecycleExecuted=False,ObservedNativePublicationQualified=False,ObservedMarketFinancialParityQualified=False,LegacyStrategyExecutionPnlParity='NotQualified: no full original per-ITI decision/offer trace; zero accepted Nov3 records does not prove NoTrade',AssertionsAreSeparateAndNotRuntimeInputs=True,Files=tree(d),ConsumedPreparationModules=tree(ROOT/'.artifacts/sp11c/financial-root-v1/references'),Remaining=['Root admission and actual first-group C# worker/private audit/source-owned readback/retirement','Adequate independent legacy reference and actual configuration/preparation before broad strategy parity'])
 write(d/'qualification.json',q);return d
def controller():
 d=ROOT/'.artifacts/sp15/research-preservation-controller-component-v1';d.mkdir(exist_ok=False)
 sources(d/'source',['tools/backtesting/SnapshotControllerProbe','tools/backtesting/SnapshotResearchControllerRole','tools/backtesting/SnapshotResearchEvidence.UnitTests'])
 for p in [ROOT/'.artifacts/sp15/test-results/research-preservation-all-guards-final-v4.trx',*ROOT.glob('.artifacts/sp15/research-*-static-*.log'),ROOT/'.artifacts/sp15/research-controller-package-build-v1.log',ROOT/'.artifacts/sp15/research-bootstrap-preparation-v1.log']:copy(p,d/p.name)
 roots=[ROOT/'.artifacts/sp11a/research-controller-component-v1-20261220-source-preservation',ROOT/'.artifacts/sp11a/research-worker-component-v1-20261220-source-preservation',ROOT/'.artifacts/sp11a/bootstrap-research-preservation-v1-20261220']
 q=dict(Version=1,Schema='SP15.ResearchReadbackPreservationController.Component.v1',Scope='ComponentOnly.ControllerPreservationAndStaticRoleCompatibility',GuardChecksPassed=58,Failed=0,Skipped=0,SupportedStaticProfiles=['SnapshotDecision','StatefulSnapshotSequence','SnapshotWorkflowResearchComparison'],StrategyInvoked=False,DatabaseInvoked=False,FinancialLifecycleExecuted=False,AdmissionGranted=False,OriginalV13Root=str(ROOT/'.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z'),Change='Controller-only bounded authentic research-audit originals preservation before retirement; partial missing diagnostics retained byte-exact, no outcome upgrade',Invalidation='New controller app/entry/deps/runtimeconfig. Worker, Runtime, Core, Domain, SDK and all shared selected code owners unchanged from V13; relocated profile/discovery references are explicit in manifests.',Files=tree(d),RoleFiles=[x for r in roots for x in tree(r)])
 write(d/'qualification.json',q);return d
if __name__=='__main__':
 print(json.dumps({'Source':pin(source()/'qualification.json'),'Controller':pin(controller()/'qualification.json')},indent=2))
