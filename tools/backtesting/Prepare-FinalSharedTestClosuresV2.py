from pathlib import Path
import shutil,json,hashlib
r=Path.cwd();root=Path((r/'.artifacts/sp11c/final-shared-candidate-v2/current-path.txt').read_text());old=r/'.artifacts/sp11c/final-infra-candidate-v1/20261220T111812363423Z';index=json.loads((old/'test-run-index.json').read_text())
for row in index:
 src=Path(row['CopiedTestAssembly']).parent;d=root/'test-runs'/row['Suite'];shutil.copytree(src,d)
 for n in ['TomasAI.IFM.Application.Api.Server.Core.dll','TomasAI.IFM.Domain.Reference.dll']:
  p=root/row['ReferenceRole']/n
  if p.exists():shutil.copy2(p,d/n)
 row['CopiedTestAssembly']=str(d/Path(row['CopiedTestAssembly']).name);row['ExpectedScope']='Controlled actual C# operator/ingress evaluation executes; no integrated host, DB, native, broker or lifecycle invocation';assert hashlib.sha256(Path(row['CopiedTestAssembly']).read_bytes()).hexdigest()==row['TestAssemblySha256']
(root/'test-run-index.json').write_text(json.dumps(index,indent=2)+'\n')
s=Path('tools/backtesting/Run-FinalInfrastructureComponentSuites.py').read_text().replace('final-infra-candidate-v1','final-shared-candidate-v2');Path('tools/backtesting/Run-FinalSharedComponentSuitesV2.py').write_text(s)
