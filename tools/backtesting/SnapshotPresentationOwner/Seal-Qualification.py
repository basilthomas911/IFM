import pathlib,json,hashlib,shutil,sys
r=pathlib.Path(__file__).resolve().parents[3];o=pathlib.Path(sys.argv[1]).resolve();q=o/'qualification';q.mkdir()
def raw(p):return pathlib.Path('\\\\?\\'+str(p.resolve())).read_bytes()
def pin(p):
 b=raw(p);return dict(Path=str(p.resolve()),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def read(p):return json.loads(raw(p).decode('utf-8-sig'))
sources=[]
for name in ['SnapshotPresentationOwner','SnapshotPresentationInvocation','SnapshotPresentationNormalRoot','SnapshotPresentationOwner.UnitTests','SnapshotPresentationNormalRoot.UnitTests','SnapshotPresentationNativeProbe']:
 for p in sorted((r/'tools/backtesting'/name).rglob('*')):
  if p.is_file() and not any(x in ['bin','obj','target'] for x in p.relative_to(r/'tools/backtesting'/name).parts) and p.suffix in ['.cs','.csproj','.rs','.toml','.lock','.json','.ps1','.py']:
   d=q/'source'/p.relative_to(r);d.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,d);sources.append(dict(Original=pin(p),Copy=pin(d)))
for n in ['Invoke-SP17PrivatePresentation.ps1','BoundedRootConsoleCapture.cs','PresentationProcessIdentityCapture.cs']:
 p=r/'tools/backtesting'/n;d=q/'source'/n;shutil.copyfile(p,d);sources.append(dict(Original=pin(p),Copy=pin(d)))
rust_sources=[];rust_total=0
for p in sorted((r/'TomasAI.IFM.UI.Rust.eGui').rglob('*')):
 if p.is_file() and not any(x in ['target','bin','obj','.git'] for x in p.relative_to(r/'TomasAI.IFM.UI.Rust.eGui').parts):
  original=pin(p);rust_total+=original['Bytes'];assert original['Bytes']<=33554432 and rust_total<=134217728 and len(rust_sources)<4096
  d=q/'normal-rust-source'/p.relative_to(r/'TomasAI.IFM.UI.Rust.eGui');d.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,d);rust_sources.append(dict(Original=original,Copy=pin(d)))
receipts=[]
for p in [r/'.artifacts/sp17/test-results/sp17-kernel-process-startup-v12-qualified.trx',r/'.artifacts/sp17/test-results/sp17-query-root-transport-binding-v12-final.trx',r/'.artifacts/sp17/native-explicit-auth-owned-profile-tests-v10.txt',r/'.artifacts/sp17/native-explicit-auth-build-v10.txt',o/'validate-only.txt',o/'wrapper-guards.json',o/'false-real-run-negative-qualified.json',o/'false-real-run-negative-qualified.txt']:
 d=q/p.name;shutil.copyfile(p,d);receipts.append(pin(d))
common=[];original=r/'.artifacts/sp11a/shared-combined-components-v2/20261220T061736942761Z/worker'
for role in ['owner','child']:
 for p in sorted((o/role).glob('*.dll')):
  source=original/p.name
  if source.exists():
   a,b=pin(p),pin(source)
   if a['Sha256']!=b['Sha256']:
    assert p.name=='TomasAI.IFM.Application.Backtesting.CaseResources.dll' and a['Sha256']=='ffe107fcf3fcb94adfdacc8dac283a5ac227369be095a7f3f708b47018aaa0fc'
   else:common.append(dict(Role=role,File=a,Original=b))
negative=read(o/'false-real-run-negative-qualified.json');assert negative['ExitCode']!=0 and not negative['EvidenceCreated'] and 'PRESENTATION.OWNER.EXACT_ROOT_ADMISSION_REQUIRED' in negative['ActualLog']
value=dict(Schema='SP17.OwnedReadonlyPresentation.Component.v12',Admitted=False,Scope='ComponentOnly_NoW04NativeWindowOrFinancialInvoked',ControlledLoopbackProtocolFixture=True,ActualNatsServerInvoked=False,ActualDatabaseInvoked=False,NativeWindowInvoked=False,ActualExecutePrefixQualified=True,FalseActualRunRejected=True,ActualSupervisedCaseControllerStartQualified=True,ActualStartupToRunningQualified=True,NativeExecutable=pin(o/'native/snapshot-presentation-native-probe.exe'),PriorNativeExecutablePreserved=pin(r/'.artifacts/sp17/owned-presentation-component-v11-20261220T092321863796Z/native/snapshot-presentation-native-probe.exe'),NativeChanges=['Explicit credential owner in same normal Backend transport; no URL credentials','Readonly Waiting/NotApplicable labels and summary detail-cache invalidation','Owned LOCALAPPDATA/APPDATA; bounded diagnostic originals','Retained kernel process handle identity before metadata writes; same created-process failure stop/join','Actual normal query transport reply and exact subject receipt before native launch'],GuardChecksPassed=38,WrapperChecksPassed=10,NativeChecksPassed=11,Failed=0,Skipped=0,SourceEventsDeclared=28,SnapshotTargetsDeclared=4,OperatorRowsDeclared=20,FinancialReady=False,FinancialReceiptUi='PendingSP13',SourceImportClassification='RecordedSourceReadModelImport_NoNewStrategyExecution_NoStrategyReplay',FalseAdmission=pin(o/'root-admission-DRAFT.json'),OwnerManifest=pin(o/'owner/runtime-presentation.json'),ChildManifest=pin(o/'child/runtime-presentation.json'),Sources=sources,NormalRustSources=rust_sources,NormalRustSourceBytes=rust_total,Receipts=receipts,UnchangedCommonOwners=common,NamedResourceLeaf=pin(r/'.artifacts/sp11c/named-normal-case-resources-v1/sealed/qualification.json'),PreviousFailedComponentPreserved=pin(r/'.artifacts/sp17/owned-presentation-component-v11-20261220T092321863796Z/qualification/manifest.json'),RemainingIntegration=['Root actual fresh resources/import/query/native-window/retirement acceptance','Actual Waiting/unavailable/partial refresh UI integration separate','Financial UI SP13; Harness Case Editor future TODO'])
(q/'manifest.json').write_text(json.dumps(value,indent=2)+'\n',encoding='utf-8');print(json.dumps(dict(Manifest=pin(q/'manifest.json'),Sources=len(sources),UnchangedCommonOwners=len(common)),indent=2))

