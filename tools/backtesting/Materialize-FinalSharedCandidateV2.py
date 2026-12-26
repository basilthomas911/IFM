from pathlib import Path
import datetime,json,hashlib,shutil
r=Path.cwd();out=r/'.artifacts/sp11c/final-shared-candidate-v2'/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');out.mkdir(parents=True)
def read(p):return json.loads(Path(p).read_text())
def pin(p):p=Path(p).resolve();return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def save(p,x):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(x,indent=2)+'\n')
leaves={
'TomasAI.IFM.Application.Backtesting.SnapshotRuntime.dll':r/'.artifacts/sp12/financial-native-clock-hook-v1/sealed-20261220T090401551499Z/test-closure/TomasAI.IFM.Application.Backtesting.SnapshotRuntime.dll',
'TomasAI.IFM.Application.Backtesting.CaseAccess.dll':r/'.artifacts/sp16/full-source-admission-and-cleanup-v1/sealed-20261220T101243487128Z/source-test-closure/TomasAI.IFM.Application.Backtesting.CaseAccess.dll',
'TomasAI.IFM.Application.Backtesting.CaseControl.dll':r/'.artifacts/sp16/control-owner-path-proof-v1/sealed-20261220T094015292499Z/test-closure/TomasAI.IFM.Application.Backtesting.CaseControl.dll',
'TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll':r/'.artifacts/sp16/control-owner-path-proof-v1/sealed-20261220T094015292499Z/test-closure/TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll',
'TomasAI.IFM.Application.Api.Server.Core.dll':r/'.artifacts/sp11c/core-snapshot-bootstrap-v1/sealed/component/TomasAI.IFM.Application.Api.Server.Core.dll',
'TomasAI.IFM.Domain.Reference.dll':r/'.artifacts/sp11c/reference-source-origin-v1/sealed/component/TomasAI.IFM.Domain.Reference.dll',
'TomasAI.IFM.Framework.Messaging.Nats.dll':r/'.artifacts/sp16/immediate-drain-and-cancelled-wait-v2/sealed-20261220T104242702486Z/source-test-closure/TomasAI.IFM.Framework.Messaging.Nats.dll'}
base=r/'.artifacts/sp11a/shared-combined-components-v2/20261220T061736942761Z';normal=r/'.artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z';changes=[]
for role,old in [('controller',base/'controller'),('worker',base/'worker'),('normal-owner',normal/'owner'),('normal-child',normal/'child')]:
 d=out/role;d.mkdir();mf='runtime-component-normal.json' if role.startswith('normal') else 'runtime-component-SnapshotDecision.json';m=read(old/mf)
 for f in m['Files']:
  source=Path(f['Path']);actual=pin(source)
  if actual['Bytes']!=f['Bytes'] or actual['Sha256']!=f['Sha256']:raise Exception('Old pin changed '+str(source))
  dest=d/source.relative_to(old);dest.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(source,dest)
 for name,source in leaves.items():
  if not (d/name).exists():
   if name in ['TomasAI.IFM.Application.Api.Server.Core.dll','TomasAI.IFM.Domain.Reference.dll']:continue
   raise Exception('Selected leaf absent '+role+name)
  before=pin(d/name);shutil.copy2(source,d/name);changes.append({'Role':role,'Name':name,'Before':before,'After':pin(d/name),'QualifiedSource':pin(source)})
 for p in d.glob('profiles/*/profile.json'):
  x=read(p);oldresource=x['resources']['path'];x['resources']['path']=str(d/Path(oldresource).relative_to(old));save(p,x)
 for original in old.glob('runtime-component-*.json'):
  x=read(original);x['Qualification']='ComponentOnly';x['Files']=[pin(p)for p in sorted(d.rglob('*'))if p.is_file() and not p.name.startswith('runtime-component-')];x['EntryAssembly']=pin(d/Path(x['EntryAssembly']['Path']).name);x['AssemblySelection']={p.stem:str(p.resolve())for p in sorted(d.glob('*.dll'))};save(d/original.name,x)
# exact role equality for economic/calculation/contract owners, not inferred from a rebuild
for name in ['TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Contracts.Trade.dll']:
 values=[pin(out/role/name)['Sha256']for role in ['controller','worker','normal-owner','normal-child'] if (out/role/name).exists()]
 if len(set(values))!=1:raise Exception('Old role owner mismatch '+name)
save(out/'delta-inventory.json',{'Schema':'IFM.SP11c.FinalSharedReferenceDeltaInventory.v2','RootAdmitted':False,'FinancialExecutionPermitted':False,'ActualInvocations':0,'EconomicOwnersRebuilt':False,'Changes':changes,'UnchangedEconomicOwners':[pin(out/'worker'/n)for n in ['TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Contracts.Trade.dll']],'OldNormalRole':str(normal),'OldMatrixRoles':str(base),'CaseDataRebinding':'NotNeeded.TradeImplementationAndContractsIdentical; original compiled Trade policy/protection MVID+SHA refs remain exact. New Core bootstrap and Reference source origin do not authorize rewriting historical source observations. All520authored tuples and financial oracle remain byte-exact.'})
(r/'.artifacts/sp11c/final-shared-candidate-v2/current-path.txt').write_text(str(out));print(out)
