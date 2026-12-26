from pathlib import Path
import json,hashlib,shutil
R=Path(__file__).resolve().parents[2];P=R/'.artifacts/sp12/financial-materialized-common-v1/sealed';P.mkdir()
def pin(p):
 p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def cp(p,q):q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q);return pin(q)
sources=[]
for name in ['SnapshotFinancialOwnedInvocation','SnapshotFinancialMaterializedCommon','SnapshotFinancialMaterializedCommon.UnitTests','SnapshotFinancialOwnedInvocation.UnitTests']:
 for f in (R/'tools/backtesting'/name).rglob('*'):
  if f.is_file() and f.suffix in ['.cs','.csproj'] and not {'bin','obj'}.intersection(f.relative_to(R/'tools/backtesting'/name).parts):sources.append(dict(Original=pin(f),Copy=cp(f,P/'source'/f.relative_to(R))))
for f in [R/'tools/backtesting/SnapshotNormalAuditOwner/NormalAuditOwnedProcessSampler.cs',Path(__file__).resolve()]:sources.append(dict(Original=pin(f),Copy=cp(f,P/'source'/f.relative_to(R))))
shutil.copytree(R/'tools/backtesting/SnapshotFinancialMaterializedCommon.UnitTests/bin/Debug/net11.0',P/'test-closure')
shutil.copytree(R/'.artifacts/sp12/financial-materialized-common-v1/test-results',P/'test-results')
module=cp(R/'.artifacts/sp12/financial-materialized-common-v1/component/SnapshotFinancialOwnedInvocation.dll',P/'module/SnapshotFinancialOwnedInvocation.dll');assert module['Sha256']==pin(P/'test-closure/SnapshotFinancialOwnedInvocation.dll')['Sha256']
d=dict(Schema='FinancialMaterializedInputs.Component.v1',ComponentQualified=True,Admitted=False,FinancialReady=False,ActualPreparationQualified=False,TestsPassed=91,NewMaterializationTests=12,OriginalCommonTests=79,Skipped=0,Module=module,Sources=sources,TemplateDataOnly=pin(R/'.artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z/opening/case.json'),DescriptorContract='FinancialMaterializedCaseDescriptor.v1',SnapshotContract='FinancialMaterializedSnapshotInputs.v1',ActionsContract='FinancialSnapshotActionTape.v1',DiffContract='FinancialMaterializedWhitelistDiff.v1',ActionSnapshotCase='OriginalTemplateCase',RemainingActualGates=['Production factory materializes from actual preparation/export/native prefix','Actual financial setup and bootstrap','Actual profile adapter admission','Actual native-clock-source-financial lifecycle qualification'],Rules=['All changed leaf/object/array/type fields reject except closed runtime identity and publication reference string whitelist','Decision bool-enum-tags-values remain immutable','Same original template/tape subject and WithinMutable pins','Canonical snapshot hashes and four-target evaluation bijection','Action IDs/order/raw/time/sequence/trigger unchanged; only mapped GroupId changes','Diff paths recomputed exactly; duplicate or omitted changes reject','No oracle/assertions consumed; Worker.Case remains original template'])
d['Files']=[pin(f) for f in sorted(P.rglob('*')) if f.is_file()];q=P/'qualification.json';q.write_text(json.dumps(d,indent=2));print(json.dumps(pin(q)));print(json.dumps(module))
