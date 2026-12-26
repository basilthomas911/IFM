import hashlib, json, pathlib, shutil

root=pathlib.Path(__file__).resolve().parents[2]
base=root/'.artifacts/sp12/financial-materialized-common-v1/sealed'
out=root/'.artifacts/sp12/financial-lifecycle-reservation-v1'
seal=out/'sealed'
seal.mkdir(exist_ok=False)
def pin(path):
    data=path.read_bytes()
    return {'Path':str(path),'Bytes':len(data),'Sha256':hashlib.sha256(data).hexdigest()}
def copy(path,target):
    target.parent.mkdir(parents=True,exist_ok=True)
    shutil.copyfile(path,target)
    value={'Original':pin(path),'Copy':pin(target)}
    assert value['Original']['Sha256']==value['Copy']['Sha256']
    return value

base_q=json.loads((base/'qualification.json').read_text(encoding='utf-8-sig'))
assert pin(pathlib.Path(base_q['Module']['Path']))['Sha256']==base_q['Module']['Sha256']
baseline_sources=[]
for source in base_q['Sources']:
    assert pin(pathlib.Path(source['Copy']['Path']))['Sha256']==source['Copy']['Sha256']
    baseline_sources.append(source['Copy'])
paths=[
 'tools/backtesting/SnapshotFinancialOwnedInvocation/FinancialOwnedExecutionSession.cs',
 'tools/backtesting/SnapshotFinancialOwnedInvocation.UnitTests/FinancialLifecycleReservationTests.cs',
 'tools/backtesting/SnapshotFinancialLifecycleReservation/SnapshotFinancialLifecycleReservation.csproj',
 'tools/backtesting/SnapshotFinancialLifecycleReservation.UnitTests/SnapshotFinancialLifecycleReservation.UnitTests.csproj',
 'tools/backtesting/Seal-SP12LifecycleReservation.py']
sources=[copy(root/p,seal/'source'/p) for p in paths]
module=out/'component/SnapshotFinancialOwnedInvocation.dll'
test_bin=root/'tools/backtesting/SnapshotFinancialLifecycleReservation.UnitTests/bin/Debug/net11.0'
assert pin(module)['Sha256']==pin(test_bin/module.name)['Sha256']
copied_module=copy(module,seal/'module'/module.name)
receipts=[copy(p,seal/'test-results'/p.name) for p in (out/'test-results').glob('*.trx')]
assert len(receipts)==1
import xml.etree.ElementTree as ET
tree=ET.parse(receipts[0]['Copy']['Path'])
counts=tree.find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters').attrib
assert counts['passed']=='4' and counts['failed']=='0' and counts['total']=='4'
consumed=[pin(p) for p in sorted(test_bin.glob('*.dll'))]
evidence={'Schema':'FinancialLifecycleReservation.Component.v1','ComponentQualified':True,
 'Scope':'Lifecycle reservation only over original EE9B source. Not a merged Common or financial readiness qualification.',
 'RootAdmitted':False,'FinancialReady':False,'InfrastructureExecuted':False,
 'TestsPassed':4,'TestsFailed':0,'TestsSkipped':0,
 'OriginalCommonQualification':pin(base/'qualification.json'),'OriginalCommonModule':base_q['Module'],
 'VerifiedOriginalSourcePins':baseline_sources,'ChangedProductionFiles':1,
 'Sources':sources,'Module':copied_module,'Receipts':receipts,'ActualTestConsumedModules':consumed,
 'Assertions':['Capacity rejection enters zero adapter delegates; unopened deferred task is canceled.',
 'Admission wait cancellation does not cancel or detach the original physical lifecycle.',
 'Synchronous adapter failure belongs to the already tracked task.',
 'Canceled admission never enters the adapter.'],
 'Pending':['Merged current Common origin-contract build and full Common regression qualification.']}
(seal/'qualification.json').write_text(json.dumps(evidence,indent=2),encoding='utf-8')
print(json.dumps({'Qualification':pin(seal/'qualification.json'),'Module':copied_module['Copy'],'TestsPassed':4}))
