"""Freeze a component's executed test closure and sources; never grants runtime admission."""
from pathlib import Path
import hashlib,json,shutil,sys,xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[2]
name,test,result,destination=sys.argv[1:]
out=(root/destination).resolve()
assert not out.exists(), 'fresh seal required'
trx=(root/result).resolve()
doc=ET.parse(trx)
c=doc.find('.//{*}Counters').attrib
assert int(c['failed'])==0 and int(c['notExecuted'])==0 and int(c['passed'])>0
for module,expected in {
 'SnapshotFinancialOwnedInvocation.dll':'ee9b3b6fe120a7fc5e4f62cc09ba1981624e4acc187ddb0ecc3b952053bb5026',
 'SnapshotFinancialNativeDriver.dll':'784023cd68b3ef7cc8ffc04aee7e8203517d473d344bd5a4f1823a38c44d948f'
}.items():
 path=root/'tools/backtesting'/test/'bin/Debug/net11.0'/module
 assert hashlib.sha256(path.read_bytes()).hexdigest()==expected,module+' actual test closure mismatch'
out.mkdir(parents=True)
shutil.copytree(root/'tools/backtesting'/test/'bin/Debug/net11.0',out/'execution')
shutil.copy2(trx,out/trx.name)
fixtures=[]
if name in ('SnapshotFinancialRuntimeAdapter','SnapshotFinancialCaseMaterializer'):
 source=root/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json'
 target=out/'inputs'/source.name;target.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(source,target)
 fixtures.append((source,target))
for project in (name,test):
 for source in (root/'tools/backtesting'/project).rglob('*'):
  if not source.is_file() or {'bin','obj'}.intersection(source.relative_to(root/'tools/backtesting'/project).parts):continue
  target=out/'source'/source.relative_to(root);target.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(source,target)
if name=='SnapshotFinancialCaseMaterializer':
 source=root/'tools/backtesting/SnapshotFinancialOwnedComposition/FinancialCaseMaterializer.cs'
 target=out/'source'/source.relative_to(root);target.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(source,target)
shutil.copy2(__file__,out/Path(__file__).name)
def pin(p):return dict(Path=str(p.resolve()),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
qual=dict(Schema='IFM.SP12.RootComponentQualification.v1',Component=name,Checks=int(c['passed']),Skipped=0,ComponentQualified=True,FinalGraphQualified=False,RootAdmitted=False,FinancialLifecycleExecuted=False,InfrastructureStarted=False,ConsumedFixtures=[dict(Original=pin(a),Copy=pin(b)) for a,b in fixtures],Files=[pin(p) for p in sorted(out.rglob('*')) if p.is_file()])
p=out/'qualification.json';p.write_text(json.dumps(qual,indent=2));print(json.dumps(pin(p)))
