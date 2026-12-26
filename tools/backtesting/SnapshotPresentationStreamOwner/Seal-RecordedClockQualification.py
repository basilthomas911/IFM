"""Seal a new component packet after offline qualification; never admit or invoke infrastructure."""
import pathlib,hashlib,json,shutil,sys,xml.etree.ElementTree as ET
r=pathlib.Path(__file__).resolve().parents[3]
o=pathlib.Path(sys.argv[1]).resolve();q=o/'qualification';q.mkdir(exist_ok=False)
old=r/'.artifacts/sp17/owned-recorded-stream-component-v1-20261220T122335044977Z'
def raw(p):return pathlib.Path('\\\\?\\'+str(p.resolve())).read_bytes()
def pin(p):return {'Path':str(p.resolve()),'Bytes':len(raw(p)),'Sha256':hashlib.sha256(raw(p)).hexdigest()}
def read(p):return json.loads(raw(p).decode('utf-8-sig'))
def copy(p,target):
 target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(raw(p));assert raw(p)==raw(target)
 return {'Original':pin(p),'Copy':pin(target)}
admission=read(o/'root-admission-DRAFT.json');assert admission['RootAdmitted'] is False
roles={role:read(o/role/'runtime-presentation.json') for role in ['owner','child']}
for role,manifest in roles.items():
 for p in manifest['Files']:assert pin(pathlib.Path(p['Path']))==p
for name in ['SnapshotPresentationStreamNormalRoot.dll','SnapshotPresentationStreamOwner.dll']:
 assert pin(o/'owner'/name)['Sha256']==pin(o/'child'/name)['Sha256']
sources=[]
for project in ['SnapshotPresentationStreamOwner','SnapshotPresentationStreamInvocation','SnapshotPresentationStreamNormalRoot','SnapshotPresentationStreamNormalRoot.UnitTests','SnapshotPresentationStreamOwner.UnitTests']:
 for p in (r/'tools/backtesting'/project).iterdir():
  if p.is_file() and p.suffix in ['.cs','.csproj','.py','.ps1','.md']:sources.append(copy(p,q/'source'/project/p.name))
receipts=[]
for name,expected in [('recorded-frame-clock-and-startup-v3-final.trx',27),('recorded-owner-frame-clock-v3.trx',27)]:
 p=r/'.artifacts/sp17/recorded-frame-clock-v3/test-results'/name
 counts=ET.fromstring(raw(p)).find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters').attrib
 assert int(counts['passed'])==expected and counts['failed']=='0' and counts['total']==str(expected)
 receipts.append(copy(p,q/p.name))
receipts.append(copy(o/'validate-only.json',q/'validate-only.txt'))
prior=read(old/'qualification/manifest.json')
for receipt in prior['Receipts']:assert pin(pathlib.Path(receipt['Path']))==receipt
unchanged=[]
for role in ['owner','child']:
 for before in roles[role]['Files']:
  path=pathlib.Path(before['Path']);original=old/role/path.relative_to(o/role)
  if original.is_file() and pin(original)['Sha256']==before['Sha256']:unchanged.append({'Prior':pin(original),'Current':before})
failure=r/'.artifacts/w04/private/components/sp17-recorded-stream-2298da54afcc42e499686085d170043d/presentation-owner-execution.json'
scope={'Contract':'RecordedNormal30sStreamOwnedComponent.v3','RootAdmitted':False,
 'Scope':'ComponentOnly_NoInfrastructureOrNativeWindowInvocation',
 'Checks':{'MetadataImportNormalDIActualReplayTransportAndStartupDiagnostics':27,'OwnerAndActualNoEffectControllerStart':27},
 'ReusedChecks':{'ProjectionStageRestore':12,'NativeCarrier':1,'Wrapper':10,'NormalRecordedSelector':3},
 'TotalDistinctComponentChecks':80,'Failed':0,'Skipped':0,
 'ClockFix':'One actual run/generation ReplayTimeProvider shared by application/Host, both DI containers, calendar and NATS producer/consumer; same private connection/finite transport borrowed, physical watchdog separate. Genuine Rust/NATS clock guards retained.',
 'StartupDiagnostics':'Bounded128 records/256KiB plus one bounded first fault, actual child running/readiness observations, before/after actual shutdown; outer wait cancellation never overwrites original fault.',
 'MaximumRecordedClockTimers':32,'OriginalPhysicalPollSeconds':30,'ExplicitNativeWindowSeconds':38,
 'FalseAdmission':pin(o/'root-admission-DRAFT.json'),'OwnerManifest':pin(o/'owner/runtime-presentation.json'),
 'ChildManifest':pin(o/'child/runtime-presentation.json'),'Sources':sources,'Receipts':receipts,
 'ReusedQualification':pin(old/'qualification/manifest.json'),'UnchangedRoleFiles':unchanged,
 'PreservedActualFailure':pin(failure),'ActualValidationPins':553,
 'FinancialReady':False,'StrategyEvaluated':False,'DevelopmentStarted':False,'InfrastructureStarted':False,
 'RemainingActualGates':['Root review and true admission','Actual readonly import and four normal actors','Actual native 30-second stream/Partial-to-Complete refresh','Independent original-source/no-finance/retirement/OS-stop readback'],
 'HarnessCaseEditor':'FutureTodo','FinancialReceiptUi':'PendingSP13'}
(q/'manifest.json').write_text(json.dumps(scope,indent=2),encoding='utf-8')
print(json.dumps({'Manifest':pin(q/'manifest.json'),'FalseAdmission':scope['FalseAdmission'],'Checks':80,'UnchangedRoleFiles':len(unchanged)}))
