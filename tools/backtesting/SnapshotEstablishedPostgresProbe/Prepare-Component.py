"""Prepare immutable FALSE admission; never starts infrastructure."""
import pathlib,json,hashlib,shutil,subprocess
R=pathlib.Path(__file__).resolve().parents[3]
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Length=len(b),Sha256=hashlib.sha256(b).hexdigest())
def write(p,v):p.write_text(json.dumps(v,indent=2)+'\n',encoding='utf-8')
def verify(p):
 a=pin(pathlib.Path(p['Path']));assert a['Length']==p.get('Length',p.get('Bytes')) and a['Sha256']==p['Sha256'];return a
o=R/'.artifacts/sp12/established-db-owner-component-v3-20261220';o.mkdir(exist_ok=False)
shutil.copytree(R/'tools/backtesting/SnapshotEstablishedPostgresProbe/bin/Debug/net11.0',o/'controller')
for folder in ('SnapshotEstablishedPostgresProbe','SnapshotEstablishedPostgresProbe.GuardTests'):
 for p in (R/'tools/backtesting'/folder).rglob('*'):
  if p.is_file() and not any(x in p.parts for x in ('bin','obj','.artifacts')):
   dest=o/'source'/p.relative_to(R);dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,dest)
for n in ('Invoke-SP12EstablishedPostgresPrivate.ps1','Test-SP12EstablishedWrapperCleanup.ps1','BoundedRootConsoleCapture.cs'):
 dest=o/'source/tools/backtesting'/n;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(R/'tools/backtesting'/n,dest)
for n in ('established-db-owner-final-guards-v9.trx','established-wrapper-cleanup-v1.json'):shutil.copyfile(R/'.artifacts/sp12/established-db-owner-tests'/n,o/n)
policy=o/'probe-supervision.json';subprocess.run([str(o/'controller/SnapshotEstablishedPostgresProbe.exe'),'--write-profile',str(policy)],check=True,cwd=R)
expected={'SnapshotFinancialPostgres.dll':'211ef10aae548912373e20a88cd0f5bc6b4a73601cba05958add48a13963d6b4','TomasAI.IFM.Application.Backtesting.CaseControl.dll':'62de9474a0384591d02dc99b955b180f9c350f8021a1aec027553b4e2494f876','TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll':'87e6eade9c1cc85c740665c09710a8b7f73f7ce6eda0f628050384e56e86a9a0'}
for n,h in expected.items():assert pin(o/'controller'/n)['Sha256']==h
sq=R/'.artifacts/sp12/established-postgres-component-v1/sealed-v2/qualification.json';source=json.loads(sq.read_bytes());base=json.loads((R/'.artifacts/sp12/bounded-owner-probe-component-v2-20261220T033412631406Z/root-admission-DRAFT.json').read_bytes());native=R/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql';np=[verify(p) for p in base['Pins'] if p['Path'].lower().startswith(str(native).lower())];assert len(np)>=1500
files=[pin(p) for p in sorted(o.rglob('*')) if p.is_file()]
q=dict(Schema='IFM.SP12.EstablishedDatabaseOwner.Component.v3',Scope='ComponentOnly_RealKernelAndClock_NoDatabaseInvoked',Admitted=False,GuardKernelAndConsoleChecksPassed=19,ShellCleanupChecksPassed=7,Failed=0,Skipped=0,ActualPostgresInvoked=False,FinancialReadiness=False,FinancialLifecycleRun=False,NormalApplicationStarted=False,KernelMode='Real WorkerV2Kernel.ProtocolQualificationOnly, same controller process',Retirement='NoBusinessAdmission=false; actual joined tasks, nonfinancial proof, four recognized roles',SelectedDatabaseSource=pin(o/'controller/SnapshotFinancialPostgres.dll'),DatabaseSourceQualification=pin(sq),ProbeSupervision=pin(policy),ControllerEntry=pin(o/'controller/SnapshotEstablishedPostgresProbe.dll'),Files=files,OriginalNativeDistributionFilePins=len(np));write(o/'qualification.json',q)
roster={}
for p in files+np+[verify(p) for p in source['Files']]+[pin(sq),pin(o/'qualification.json')]:
 key=p['Path'].lower();prior=roster.get(key);assert prior is None or prior['Sha256']==p['Sha256'];roster[key]=p
for p in (R/'tools/backtesting/Invoke-SP12EstablishedPostgresPrivate.ps1',R/'tools/backtesting/Invoke-W04PrivatePostgres.ps1',R/'tools/backtesting/BoundedRootConsoleCapture.cs'):roster[str(p).lower()]=pin(p)
pins=list(roster.values());assert sum(p['Length'] for p in pins)<=1073741824
a=dict(Schema='IFM.SP12.EstablishedDatabaseRootAdmission.v1',Admitted=False,ProbeAssembly=pin(o/'controller/SnapshotEstablishedPostgresProbe.dll'),SourceQualification=pin(sq),Pins=pins,MaximumPrivateBytes=4294967296,MaximumProbeMilliseconds=40000,MaximumControllerMilliseconds=120000,MaximumInfrastructureMilliseconds=180000,ControllerExecutable=pin(o/'controller/SnapshotEstablishedPostgresProbe.exe'),Wrapper=pin(R/'tools/backtesting/Invoke-SP12EstablishedPostgresPrivate.ps1'),PrivatePostgresHelper=pin(R/'tools/backtesting/Invoke-W04PrivatePostgres.ps1'),PostgresExecutable=base['PostgresExecutable'],PostgresControlExecutable=base['PostgresControlExecutable'],FinancialProfileEnabled=False,DevelopmentStarted=False,StrategyEvaluationAllowed=False,ResourceRecipe=dict(ProfileId='SnapshotDecision.Runtime.v1',FreshPrivateClusterOnly=True,Host='127.0.0.1',Port=15432,RuntimeRoleConnectionLimit=4,OwnedAdministratorReadonlyObserverConnections=1,AdministratorObserverPooling=False,RequiresNats=False,ActualBackendMarkerHbaPidSystemIdentifierAuthentication=True,NormalApplicationCreated=False,ProtocolQualificationKernelOnly=True,NoBusinessAdmission=False,ActualJoinedNonfinancialEffectProofRequired=True,MandatoryOriginalRoles=['StrategyAuditSource','StrategyReadModels','EffectAudit','WorkerFinalization'],ArchiveBeforeRetirementRequired=True,ParentOwnedPhysicalStopFinallyRequired=True),ProbeSupervision=pin(policy),ConsoleHelper=pin(R/'tools/backtesting/BoundedRootConsoleCapture.cs'),MaximumConsoleBytes=1048576,ConsoleJoinMilliseconds=10000,CleanupReserveMilliseconds=50000);write(o/'root-admission-DRAFT.json',a)
print(json.dumps(dict(Component=pin(o/'qualification.json'),FalseAdmission=pin(o/'root-admission-DRAFT.json'),Pins=len(pins),PinnedBytes=sum(p['Length'] for p in pins)),indent=2))
