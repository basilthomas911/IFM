"""Seal a NEW normal-owner component receipt. Does not admit or execute infrastructure."""
import pathlib,hashlib,json,sys,shutil,xml.etree.ElementTree as ET
repo=pathlib.Path(__file__).resolve().parents[3];root=pathlib.Path(sys.argv[1]).resolve();out=root/'qualification';assert not out.exists();out.mkdir()
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
# Verify every pinned package file before asserting a source/tool closure.
roles={}
for name in ['owner','child']:
 manifest=root/name/'runtime-component-normal.json';m=load(manifest)
 for f in m['Files']:
  assert pin(pathlib.Path(f['Path']))==f, f['Path']
 roles[name]=pin(manifest)
source=[]
for directory in ['SnapshotNormalAuditOwner','SnapshotNormalQualificationHost','SnapshotNormalAuditInvocation','SnapshotNormalAuditOwner.UnitTests','SnapshotNormalQualificationHost.UnitTests']:
 for p in sorted((repo/'tools/backtesting'/directory).glob('*')):
  if p.is_file() and p.suffix in ['.cs','.csproj','.py','.ps1','.md']:
   rel=p.relative_to(repo);copy=out/'source'/rel;copy.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,copy);source.append(dict(Source=str(rel),Copy=pin(copy)))
p=repo/'tools/backtesting/Invoke-SP11bPrivateNormalAudit.ps1';copy=out/'source'/p.relative_to(repo);copy.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,copy);source.append(dict(Source=str(p.relative_to(repo)),Copy=pin(copy)))
trx=[]
for p in sorted((repo/'.artifacts/sp11b/normal-v13-qualification-v6').glob('*final.trx'))+[repo/'.artifacts/sp11b/administrative-monitor-v1/administrative-monitor.trx']:
 e=ET.parse(p);ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'};c=e.find('.//t:Counters',ns).attrib;assert c['failed']=='0';copy=out/p.name;shutil.copyfile(p,copy);trx.append(dict(Receipt=pin(copy),Counters=c))
assert trx
test_modules=[]
for project,role,names in [('SnapshotNormalQualificationHost.UnitTests','child',['SnapshotNormalQualificationHost.dll','TomasAI.IFM.Application.Api.Server.Core.dll','TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Backtesting.SnapshotRuntime.dll','TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll']),('SnapshotNormalAuditOwner.UnitTests','owner',['SnapshotNormalAuditOwner.dll','SnapshotNormalQualificationHost.dll','TomasAI.IFM.Application.Api.Server.Core.dll','TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Backtesting.SnapshotRuntime.dll','TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll'])]:
 for name in names:
  test=repo/'tools/backtesting'/project/'bin/Debug/net11.0'/name;actual=root/role/name
  t,a=pin(test),pin(actual);assert (t['Sha256'],t['Bytes'])==(a['Sha256'],a['Bytes']),(project,name)
  test_modules.append(dict(TestProject=project,TestBinary=t,RoleBinary=a))
prerequisites=[]
for rel in ['.artifacts/sp11b/normal-audit-revision-v1/source-receipt.json','.artifacts/sp11b/normal-audit-resources-v2/qualification.json','.artifacts/sp11b/normal-process-sampler-v1/qualification.json','.artifacts/sp10/v13-decision-sequence-qualification-v1.json']:
 prerequisites.append(pin(repo/rel))
wrapper_tests=[]
for category in ['wrapper-guards','wrapper-cleanup-guards','wrapper-dispose-guards']:
 p=sorted((repo/'.artifacts/sp11b'/category).glob('*/qualification.json'))[-1];row=load(p)
 assert row['Passed'] in [2,4] and not row.get('InfrastructureInvoked',False)
 wrapper_tests.append(pin(p))
clear_root=load(repo/'.artifacts/sp11b/normal-v13-qualification-v4/cleared-public-root.json')
assert clear_root['error'] is None and clear_root['phase']=='ResolvedWithoutEvaluation' and clear_root['profilePin']['FmpCredentialPresent']==False
graph_path=repo/'.artifacts/sp11b/normal-v13-qualification-v6/actual-graph-probe-v1.json'
graph=load(graph_path);assert graph['Passed'] and graph['Result']['SameProjectorSingleton'] and graph['Result']['SameDeliveryProjector'] and not graph['InfrastructureInvoked'] and not graph['FmpCredentialPresent']
graph_module=repo/'tools/backtesting/SnapshotNormalGraphProbe/bin/Debug/net11.0/SnapshotNormalQualificationHost.dll';assert pin(graph_module)['Sha256']==pin(root/'child/SnapshotNormalQualificationHost.dll')['Sha256']
pending=repo/'TomasAI.IFM.Application.Api.Server.Core/DependencyInjection/Trading/RegisterEsDailySnapshotAudit.cs';pending_copy=out/'source/pending-new-Core-reference/RegisterEsDailySnapshotAudit.cs';pending_copy.parent.mkdir(parents=True);shutil.copyfile(pending,pending_copy)
receipt=dict(Schema='IFM.SP11b.NormalOwnedComponentQualification.v6',RootAdmitted=False,InfrastructureInvoked=False,StrategyEvaluations=0,FinancialLifecycleExecuted=False,DevelopmentStarted=False,Roles=roles,DraftAdmission=pin(root/'normal-owner-admission-DRAFT.json'),TechnicalMaterialCheck=pin(root/'material-technical-check.json'),Source=source,Tests=trx,WrapperGuards=wrapper_tests,TestConsumedModules=test_modules,ClearedRootProbe=pin(repo/'.artifacts/sp11b/normal-v13-qualification-v4/cleared-public-root.json'),ClearedRootExecution=pin(repo/'.artifacts/sp11b/normal-v13-qualification-v4/cleared-public-root-execution.json'),ActualFullFacadeGraph=pin(graph_path),ActualGraphExecution=pin(repo/'.artifacts/sp11b/normal-v13-qualification-v6/actual-graph-execution-v1.json'),ActualGraphConsumedHost=pin(graph_module),PendingCandidateCoreFix=dict(Source=pin(pending_copy),Disposition='Not compiled or consumed by these roles. Requires new Core reference and SP11c qualification.'),ExplicitRoleBindingDifference='FrozenCore2420 MS audit factory bridges to exact existing SI singleton; Microsoft DI owns its async disposal and SI suppresses duplicate disposal for this registration only. Shared candidate Core fix pending separately.',Prerequisites=prerequisites,Scope='Component guards and exact frozen source/module/package linkage only. Actual normal PG/NATS delivery, source commit, projection, readback and retirement remain Root-admitted invocation gates.',Limits=['No claim of full normal application readiness','No strategy evaluation or financial capability','SQL statement counts NotInstrumented','Recovery/partial-start failures retain uncertain resources; actual infrastructure recovery not component-qualified'])
p=out/'qualification.json';p.write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(pin(p),indent=2))
