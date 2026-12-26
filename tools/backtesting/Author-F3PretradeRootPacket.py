"""Author an explicitly pretrade-only review packet; does not launch or admit anything."""
from pathlib import Path
import json,hashlib,sys
R=Path(__file__).resolve().parents[2]
owner,child,static,out=map(lambda p:Path(p).resolve(),sys.argv[1:])
if out.exists():raise ValueError('fresh root review directory required')
out.mkdir(parents=True)
def pin(p):
 p=Path(p).resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def write(name,value):
 p=out/name;p.write_text(json.dumps(value,indent=2));return pin(p)
def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
base=read(R/'.artifacts/sp11c/prepared-normal-owned-v1/20261220T130256896182Z/preparation-owner-admission-reviewed-v1.json')
fixture=R/'.artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4';profile=R/'.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z/worker/profiles/ApplicationLifecycle/profile.json'
admission=write('owner-admission-DRAFT.json',dict(Version=1,Contract='FinancialPretradeOwnerAdmission.v1',OwnerPackage=pin(owner),ChildPackage=pin(child),Profile=pin(profile),Case=pin(fixture/'case.json'),EffectPolicy=pin(fixture/'effect-policy.json'),Clock=pin(fixture/'clock.json'),AdministrativeResources=base['AdministrativeResources'],StaticInputs=pin(static),Infrastructure=base['Infrastructure']))
files={}
def collect(value):
 if isinstance(value,dict):
  lower={k.lower():v for k,v in value.items()}
  if {'path','sha256'}.issubset(lower) and ('bytes' in lower or 'length' in lower):
   p=Path(lower['path'])
   if p.is_absolute():
    q=pin(p)
    if q['Bytes']!=lower.get('bytes',lower.get('length')) or q['Sha256']!=lower['sha256']:raise ValueError('changed declared pin '+str(p))
    files[str(p.resolve())]=q
  for child in value.values():collect(child)
 elif isinstance(value,list):
  for child in value:collect(child)
collect(read(admission["Path"]));collect(read(owner));collect(read(child));collect(read(static));collect(read(profile));collect(base["Infrastructure"]);collect(base["AdministrativeResources"]);collect(base["PostgresInitializer"])
# Include qualified private infrastructure executable/library assets in the retained launch closure.
pg=R/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin'
for p in pg.iterdir():
 if p.is_file() and p.suffix.lower() in ('.dll','.exe'):files[str(p.resolve())]=pin(p)
owner_image=Path(read(owner)['EntryAssembly']['Path']).with_suffix('.exe')
launch=dict(Version=1,Contract='FinancialPretradeRootLaunch.v1',RootAdmitted=False,DevelopmentAllowed=False,StrategyEvaluationAllowed=False,OrderSubmissionAllowed=False,LifecycleAllowed=False,OwnerAdmission=admission,OwnerExecutable=pin(owner_image),Wrapper=pin(R/'tools/backtesting/Invoke-F3FinancialPretradePrivate.ps1'),PostgresInitializer=base['PostgresInitializer'],ConsoleHelper=pin(R/'tools/backtesting/BoundedRootConsoleCapture.cs'),Resources=read(profile)['resources'],Pins=list(files.values()))
p=write('root-launch-DRAFT.json',launch);print(json.dumps(dict(Status='ReviewRequired',RootLaunch=p,OwnerAdmission=admission,Pins=len(files),InfrastructureStarted=False,LifecycleExecuted=False)))
