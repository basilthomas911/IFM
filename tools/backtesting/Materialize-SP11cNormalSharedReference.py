from pathlib import Path
import json,hashlib,shutil,datetime,sys
r=Path.cwd();base=r/'.artifacts/sp11c/shared-clock-paper-requalification-v1';old=r/'.artifacts/sp11b/normal-owned-controller-v6/20261220T0213148568930Z';mode=sys.argv[1] if len(sys.argv)>1 else 'FullAudit';assert mode in ['FullAudit','FirstSourceFault.v1'];folder='normal-first-source-diagnostic-v1' if mode=='FirstSourceFault.v1' else 'normal-shared-reference-v1';dest=r/'.artifacts/sp11b'/folder/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');dest.mkdir(parents=True)
def pin(p):return {'Path':str(p.resolve()),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def save(p,x):p.write_text(json.dumps(x,indent=2)+'\n')
for role,name in [('owner','SnapshotNormalAuditOwner'),('child','SnapshotNormalAuditInvocation')]:
 src=base/name/'bin/Debug/net11.0';out=dest/role;out.mkdir();dep=json.loads((src/(name+'.deps.json')).read_text());names={name+'.exe',name+'.dll',name+'.pdb',name+'.deps.json',name+'.runtimeconfig.json'}
 for target in dep['targets'].values():
  for library in target.values():
   for kind in ['runtime','native','resources']:
    names.update(Path(p).name for p in library.get(kind,{}))
 for n in sorted(names):
  p=src/n
  if not p.exists():raise ValueError('Missing concrete selected asset '+str(p))
  shutil.copyfile(p,out/n)
 for n in ['backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json']:
  p=out/n;p.parent.mkdir(parents=True);shutil.copyfile(r/'tools'/n,p)
 m=json.loads((old/role/'runtime-component-normal.json').read_text());m['Files']=[pin(p)for p in sorted(out.rglob('*'))if p.is_file()];m['EntryAssembly']=pin(out/(name+'.dll'));m['AssemblySelection']={p.stem:str(p.resolve())for p in sorted(out.glob('*.dll'))};save(out/'runtime-component-normal.json',m)
shutil.copytree(old/'tools',dest/'tools');shutil.copytree(old/'inputs',dest/'inputs');profile=dest/'inputs/component-profile.json';x=json.loads(profile.read_text());x['NormalFactory']='SharedFactory.v1';x['DiagnosticMode']=mode;save(profile,x)
ad=json.loads((old/'normal-owner-admission-DRAFT.json').read_text());ad['RootAdmitted']=False
for key,path in [('OwnerPackage','owner/runtime-component-normal.json'),('ChildPackage','child/runtime-component-normal.json'),('ComponentProfile','inputs/component-profile.json')]:ad[key]=pin(dest/path)
ad['Infrastructure']['ConsoleSignal']=pin(dest/'tools/console-signal/CaseResource.ConsoleSignal.exe');ad['Infrastructure']['ConsoleDependencies']=[pin(dest/'tools/console-signal'/Path(p['Path']).name)for p in ad['Infrastructure']['ConsoleDependencies']];save(dest/'normal-owner-admission-DRAFT.json',ad)
save(dest/'materialization.json',{'Schema':'IFM.SP11c.NormalSharedReferenceMaterialization.v1','RootAdmitted':False,'FinalPretradeReadiness':False,'OriginalRoot':str(old),'Factory':'SharedFactory.v1','CompatibilityBridge':False,'DiagnosticMode':mode,'DiagnosticBusinessAcceptancePermitted':False,'Admission':pin(dest/'normal-owner-admission-DRAFT.json'),'InputsCopiedUnchangedExcept':['inputs/component-profile.json:/NormalFactory'],'SharedReferenceQualification':pin(r/'.artifacts/sp11c/shared-clock-paper-reference-v1/frozen-v1/qualification.json')})
(base/'normal-materialization-path.txt').write_text(str(dest));print(dest)
