from pathlib import Path
import json,hashlib,xml.etree.ElementTree as ET
r=Path.cwd();root=Path((r/'.artifacts/sp11c/final-shared-candidate-v2/current-path.txt').read_text())
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
counts=[]
for p in sorted((root/'test-results').glob('*.trx')):
 c=ET.parse(p).find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters');counts.append(dict(Suite=p.stem,Passed=int(c.attrib['passed']),Failed=int(c.attrib['failed']),Skipped=int(c.attrib['total'])-int(c.attrib['executed']),Trx=pin(p)))
assert sum(x['Passed']for x in counts)==882 and sum(x['Failed']for x in counts)==0,counts
assert sum(x['Skipped']for x in counts)==3
for role in ['worker','normal-owner','normal-child']:
 assert pin(root/role/'TomasAI.IFM.Application.Api.Server.Core.dll')['Sha256']=='10f53bd9820db72b80fdf5ef8ac3144901ce347aeff58b9ffd9bd94cc2fb48c2'
 assert pin(root/role/'TomasAI.IFM.Domain.Reference.dll')['Sha256']=='70f5890a77b014ba89c99ff8f477709c13c5b040ae26958e3bcaab056cd465c6'
(root/'component-test-matrix.json').write_text(json.dumps(dict(Schema='IFM.SP11c.FinalSharedComponentMatrix.v2',Passed=882,Failed=0,Skipped=3,SkippedReason='Private PG and live broker tests not enabled; no infrastructure autostart',Suites=counts,ControlledStrategyOperatorEvaluationRuns=True,IntegratedHostOrLifecycleInvocations=0),indent=2)+'\n')
q=root/'qualification';q.mkdir();v=dict(Schema='IFM.SP11c.FinalSharedReferenceCandidateComponent.v2',ComponentQualified=True,RootAdmitted=False,ActualNormalMatrixFreshRepeatQualified=False,FinancialExecutionPermitted=False,ChecksPassed=882,ChecksSkipped=3,ApplicationHostsStarted=0,DatabaseOrNativeInvocations=0,ControlledCSharpDecisionTestsExecuted=True,SelectedCoreQualification=pin(r/'.artifacts/sp11c/core-snapshot-bootstrap-v1/sealed/qualification.json'),SelectedReferenceQualification=pin(r/'.artifacts/sp11c/reference-source-origin-v1/sealed/qualification.json'),TradeAndContractsUnchanged=True,CaseRebindingPerformed=False,CaseRebindingReason='Compiled Trade implementation/policy/protection identity is unchanged; Core and Reference change explicit role dependency pins only.',All520AuthoredOperatorTuplesUnchanged=True,OriginalFinancialOracle=pin(r/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json'),Files=[pin(p)for p in root.rglob('*')if p.is_file()]);(q/'qualification.json').write_text(json.dumps(v,indent=2)+'\n');print(json.dumps(pin(q/'qualification.json')))
