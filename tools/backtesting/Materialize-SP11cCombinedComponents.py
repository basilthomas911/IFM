from pathlib import Path
import json,shutil,hashlib,datetime
r=Path.cwd();old=r/'.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z';refs=r/'.artifacts/sp11c/shared-combined-reference-v3/references';build=r/'.artifacts/sp11c/shared-clock-paper-requalification-v1/snapshot-worker/bin/Debug/net11.0';dest=r/'.artifacts/sp11a/shared-combined-components-v2'/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');dest.mkdir(parents=True)
def h(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def pin(p):return {'Path':str(p.resolve()),'Bytes':p.stat().st_size,'Sha256':h(p)}
def save(p,x):p.write_text(json.dumps(x,indent=2)+'\n')
def relocate(v,a,b):
 if isinstance(v,str):return str(b)+v[len(str(a)):]if v.lower().startswith((str(a)+'\\').lower())else v
 if isinstance(v,dict):return {k:relocate(x,a,b)for k,x in v.items()}
 if isinstance(v,list):return [relocate(x,a,b)for x in v]
 return v
extra_names=[v['Name'] for v in json.loads((r/'.artifacts/sp11c/shared-combined-reference-v2/required-extra-assets.json').read_text())['RequiredAssets']];extra_names+=['TomasAI.IFM.Application.Backtesting'];roles=[];changes=[]
for role in ['worker','controller']:
 src=old/role;out=dest/role;out.mkdir()
 for p in src.rglob('*'):
  if not p.is_file()or p.name.startswith('runtime-bootstrap-'):continue
  q=out/p.relative_to(src);q.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,q)
 for p in refs.glob('*.dll'):
  q=out/p.name
  if q.exists()and h(q)!=h(p):changes.append({'Role':role,'Before':pin(q),'AfterSource':pin(p)});shutil.copyfile(p,q)
  elif not q.exists()and p.stem in extra_names:changes.append({'Role':role,'Before':None,'AfterSource':pin(p),'Reason':'Actual TIM03 ReplayInputMerge.ClockInstant helper dependency'});shutil.copyfile(p,q)

 if role=='worker':
  for name in ['SnapshotWorker.exe','SnapshotWorker.dll']:
   p=build/name;q=out/name;changes.append({'Role':role,'Before':pin(q),'AfterSource':pin(p)});shutil.copyfile(p,q)
 if role in ['controller','worker']:
  entry_name='SnapshotControllerProbe' if role=='controller' else 'SnapshotWorker';dep=out/(entry_name+'.deps.json');data=json.loads(dep.read_text(encoding='utf-8-sig'));worker_deps=json.loads((build/'SnapshotWorker.deps.json').read_text());
  for name in extra_names:
   key=next(k for k in worker_deps['libraries']if k.startswith(name+'/'));source_target=next(t for t in worker_deps['targets'].values()if key in t);data['libraries'][key]=worker_deps['libraries'][key]
   for target in data['targets'].values():
    target[key]=source_target[key];entry=next(k for k in target if k.startswith(entry_name+'/'));target[entry].setdefault('dependencies',{})[name]=key.split('/',1)[1]
  changes.append({'Role':role,'Before':pin(dep),'DerivedChange':'Add exact actual compiled TIM03 helper dependency metadata from SnapshotWorker.deps.json only','DependencySource':pin(build/'SnapshotWorker.deps.json')});save(dep,data)
 for p in (out/'profiles').glob('*/profile.json'):
  x=json.loads(p.read_text(encoding='utf-8-sig'));save(p,relocate(x,src,out))
 template=json.loads((src/'runtime-bootstrap-SnapshotDecision.json').read_text());template=relocate(template,src,out);template['Qualification']='ComponentOnly';template['Files']=[pin(p)for p in sorted(out.rglob('*'))if p.is_file()];template['EntryAssembly']=pin(out/Path(template['EntryAssembly']['Path']).name);template['AssemblySelection'].update({name:str((out/(name+'.dll')).resolve())for name in extra_names})
 for name,path in template['AssemblySelection'].items():
  q=Path(path)
  if not q.exists():raise ValueError('Missing selected owner '+path)
 save(out/'runtime-component-shared.json',template);roles.append({'Role':role,'Root':str(out),'Manifest':pin(out/'runtime-component-shared.json')})
receipt={'Schema':'IFM.SP11c.CombinedSharedComponentMaterialization.v1','RootAdmitted':False,'BootstrapQualified':False,'FinancialExecutionPermitted':False,'OriginalV13Root':str(old),'Roles':roles,'ExactOwnerDeltas':changes,'CaseSource':str(r/'.artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z'),'RequiredRemainingGates':['Independent source/data review','Actual static cross-role checks','New distinct Root admissions','Actual16-case decision matrix+freshrepeat','Actual normal shared factory readback/retirement','Protected native prefix under its own initialization/clock/journal recipe']};save(dest/'materialization-DRAFT.json',receipt);(r/'.artifacts/sp11c/shared-combined-reference-v2/component-path.txt').write_text(str(dest));print(dest)
