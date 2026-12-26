"""Fresh offline copy/data authoring only; no infrastructure or business invocation."""
import pathlib,shutil,json,hashlib,datetime,os
r=pathlib.Path(__file__).resolve().parents[3]
o=r/'.artifacts/sp17'/('owned-presentation-component-v12-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));o.mkdir()
def raw(p):return pathlib.Path('\\\\?\\'+str(p.resolve())).read_bytes() if os.name=='nt' else p.read_bytes()
def pin(p):
 p=p.resolve();b=raw(p);return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def read(p):return json.loads(raw(p).decode('utf-8-sig'))
def save(p,x):p.write_text(json.dumps(x,indent=2)+'\n',encoding='utf-8');return pin(p)
base=r/'.artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z';a=read(base/'normal-owner-admission-DRAFT.json')
for role,project in [('owner','SnapshotPresentationOwner'),('child','SnapshotPresentationInvocation')]:shutil.copytree(r/'tools/backtesting'/project/'bin/Debug/net11.0',o/role)
for name in ['SnapshotPresentationOwner.dll','SnapshotPresentationNormalRoot.dll']:shutil.copyfile(o/'owner'/name,o/'child'/name)
(o/'native').mkdir();shutil.copyfile(r/'.artifacts/sp17/native-integration-target/debug/snapshot-presentation-native-probe.exe',o/'native/snapshot-presentation-native-probe.exe')
(o/'inputs').mkdir();shutil.copyfile(r/'tools/backtesting/SnapshotPresentationNativeProbe/visual-fixture.json',o/'inputs/visual-fixture.json')
source=read(pathlib.Path(a['SourceArtifact']['Path']));case=read(pathlib.Path(source['ExpectedCase']['Path']));s=case['snapshots'][0]
ni=save(o/'inputs/native-input.json',dict(schema='SnapshotPresentationNativeProbe.v1',nats_endpoint='nats://127.0.0.1:14222',namespace=s['identity']['namespace'],evaluation_scope_id=s['identity']['evaluationScopeId'],contract=s['instrumentSession']['value']['contract']['value'],value_date=s['instrumentSession']['value']['valueDate']['value'],financial_permission=False,maximum_output_bytes=8388608,window_seconds=5,visual_fixture_path=str((o/'inputs/visual-fixture.json').resolve()),visual_fixture_sha256=pin(o/'inputs/visual-fixture.json')['Sha256']))
effects=save(o/'inputs/effects.json',dict(Version=1,Contract='NormalPresentationEffects.v1',OwnedReadModelImport=True,ReadOnlyNormalQuery=True,OwnedNats=True,NativeReadOnlyUi=True,StrategyEvaluation=False,FinancialCommit=False,NativeMarketData=False,DevelopmentResources=False))
vr=r/'.artifacts/sp11b/actual-normal-restored-shared-offline-verification-v2.json';v=read(vr);archive=next(x for x in v['Inputs'] if x['Path'].endswith('complete-postgres-original.dump'));assert pin(pathlib.Path(archive['Path']))==archive
profile=save(o/'inputs/profile.json',dict(Version=1,Contract='NormalPresentationComponent.v1',SourceShapeProfile=a['ComponentProfile'],Effects=effects,OriginalAcceptedArchive=archive,OriginalAcceptedArchiveVerification=pin(vr),NativeExecutable=pin(o/'native/snapshot-presentation-native-probe.exe'),NativeInput=ni))
for role in ['owner','child']:
 target=o/role/'TomasAI.IFM.Application.Backtesting.CaseResources.dll';shutil.copyfile(r/'.artifacts/sp11c/named-normal-case-resources-v1/sealed/module/TomasAI.IFM.Application.Backtesting.CaseResources.dll',target);assert pin(target)['Sha256']=='ffe107fcf3fcb94adfdacc8dac283a5ac227369be095a7f3f708b47018aaa0fc'
a.update(Contract='NormalPresentationOwnerAdmission.v1',RootAdmitted=False,ComponentProfile=profile,NormalEnvironment='Backtesting')
save(o/'materialization-DRAFT.json',dict(Schema='SP17.OwnedPresentation.Materialization.v12',Admitted=False,Root=str(o),Author=pin(pathlib.Path(__file__)),BaseAdmission=pin(base/'normal-owner-admission-DRAFT.json'),Profile=profile,AdmissionTemplate=a,Scope='Recorded-source readonly SQL/NATS/native UI; no strategy/financial execution',ExternalRecordedInputBytes=sum(x['Bytes'] for x in [archive,pin(vr),a['SourceArtifact']])))
print(str(o))
