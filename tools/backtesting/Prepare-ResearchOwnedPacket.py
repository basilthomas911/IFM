"""Materialize isolated research-only roles and FALSE admission; starts nothing."""
import argparse,hashlib,json,shutil
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def pin(p):
 p=Path(p).resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def verify(p):
 a=pin(p.get('Path',p.get('path')));assert a['Bytes']==p.get('Bytes',p.get('bytes'))and a['Sha256']==p.get('Sha256',p.get('sha256'));return Path(a['Path'])
def save(p,v):
 with Path(p).open('x',encoding='utf-8')as f:json.dump(v,f,indent=2);f.write('\n')
def relocate(v,old,new):
 if isinstance(v,str):
  try:return str(new/Path(v).resolve().relative_to(old.resolve()))if Path(v).is_absolute()else v
  except ValueError:return v
 if isinstance(v,list):return [relocate(x,old,new)for x in v]
 if isinstance(v,dict):return {k:relocate(x,old,new)for k,x in v.items()}
 return v

def host_graph(dest,entry,baseline_deps,compiled_deps,controller_deps):
 """Use actual MSBuild runtime-library identities; every selected DLL resolves locally."""
 known={}
 for doc in [controller_deps,baseline_deps,compiled_deps]:
  for library,value in next(iter(doc['targets'].values())).items():
   for asset in value.get('runtime',{}):known[Path(asset).name]=(library,doc['libraries'][library])
 current=load(dest/(entry+'.deps.json'));target_name=current['runtimeTarget']['name'];old_target=current['targets'][target_name];root_key=next(k for k in old_target if k.split('/')[0]==entry)
 target={root_key:dict(runtime={entry+'.dll':{}},dependencies={})};libraries={root_key:current['libraries'][root_key]}
 for p in sorted(dest.glob('*.dll')):
  if p.stem==entry:continue
  assert p.name in known,'Managed dependency absent from actual compiler graphs: '+p.name
  key,metadata=known[p.name];target[key]=dict(runtime={p.name:{}});libraries[key]=metadata;name,version=key.rsplit('/',1);target[root_key]['dependencies'][name]=version
 current['targets']={target_name:target};current['libraries']=libraries;(dest/(entry+'.deps.json')).write_text(json.dumps(current,indent=2)+'\n')

def main():
 parser=argparse.ArgumentParser();parser.add_argument('--destination',required=True);parser.add_argument('--case-bundle',required=True);args=parser.parse_args()
 base=ROOT/'.artifacts/sp11a/bootstrap-research-preservation-v1-20261220';frozen=ROOT/'.artifacts/research-parity/corpus-runner-readiness-v31d';worker_build=ROOT/'.artifacts/sp15-owned/current-research-worker-v1'
 target=Path(args.destination).resolve();allowed=(ROOT/'.artifacts/sp11a').resolve();assert target.is_relative_to(allowed)and not target.exists();target.mkdir()
 proof=load(ROOT/'.artifacts/research-parity/full499-final-results-v2/verified-corpus-synthesis.json');semantic=proof['SemanticClosure']['modules'];roles={};source_manifests=[]
 for role in ['controller','worker']:
  source=base/role;dest=target/role;shutil.copytree(source,dest)
  old=load(source/'runtime-bootstrap-SnapshotWorkflowResearchComparison.json')
  for item in old['Files']:verify(item)
  for p in frozen.iterdir():
   if p.is_file()and p.suffix in ['.dll','.pdb']and not p.name.startswith('SnapshotWorker'):shutil.copy2(p,dest/p.name)
  if role=='worker':
   for p in worker_build.iterdir():
    if p.is_file():shutil.copy2(p,dest/p.name)
   for suffix in ['.dll','.pdb']:
    p=base/'controller'/('TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge'+suffix)
    if p.exists():shutil.copy2(p,dest/p.name)
  # Retain the qualified controller's additive control/measurement ABI in both roles.
  # These are infrastructure owners, not any of the nine frozen economic modules.
  for p in (base/'controller').glob('TomasAI.IFM.Application.Backtesting.CaseControl*'):
   if p.suffix in ['.dll','.pdb']:shutil.copy2(p,dest/p.name)
  entry='SnapshotControllerProbe'if role=='controller'else'SnapshotWorker'
  host_graph(dest,entry,load(source/(entry+'.deps.json')),load(worker_build/'SnapshotWorker.deps.json'),load(base/'controller/SnapshotControllerProbe.deps.json'))
  for p in (dest/'profiles').rglob('*.json'):
   value=relocate(load(p),source,dest)
   if p.name=='resources.json'and p.parent.name=='SnapshotWorkflowResearchComparison':value['limits']['responseBytes']=33554432
   p.write_text(json.dumps(value,indent=2)+'\n',encoding='utf-8')
  resources=dest/'profiles/SnapshotWorkflowResearchComparison/resources.json'
  if resources.exists():
   profile=dest/'profiles/SnapshotWorkflowResearchComparison/profile.json';value=load(profile);value['resources']={k[0].lower()+k[1:]:v for k,v in pin(resources).items()};profile.write_text(json.dumps(value,indent=2)+'\n')
  for module in semantic:assert pin(dest/Path(module['path']).name)['Sha256']==module['sha256']
  manifest=relocate(old,source,dest);manifest['Qualification']='ComponentOnly';manifest['Files']=[pin(p)for p in sorted(dest.rglob('*'))if p.is_file()and not p.name.startswith('runtime-bootstrap-')and not p.name.startswith('runtime-component-')]
  manifest['EntryAssembly']=pin(dest/Path(old['EntryAssembly']['Path']).name);manifest['AssemblySelection']={p.stem:str(p.resolve())for p in sorted(dest.glob('*.dll'))}
  path=dest/'runtime-component-SnapshotWorkflowResearchComparison.json';save(path,manifest);roles[role]=dict(Root=str(dest),Manifest=pin(path),Entry=manifest['EntryAssembly']);source_manifests.append(pin(source/'runtime-bootstrap-SnapshotWorkflowResearchComparison.json'))
 # The shared controller/worker owners are byte-identical; entry roles remain separate.
 cm=load(roles['controller']['Manifest']['Path']);wm=load(roles['worker']['Manifest']['Path']);shared=[]
 for name,path in cm['AssemblySelection'].items():
  if name in wm['AssemblySelection']:
   left,right=pin(path),pin(wm['AssemblySelection'][name]);assert left['Sha256']==right['Sha256'],name;shared.append(dict(Assembly=name,Controller=left,Worker=right))
 bundle=target/'case-bundle';shutil.copytree(Path(args.case_bundle).resolve(),bundle)
 authored=load(bundle/'authoring-receipt.json');sources=[]
 for item in authored['sourceArtifacts']:
  p=bundle/Path(item['path']).name;assert pin(p)['Sha256']==item['sha256'];sources.append(pin(p))
 # The source bundle can already contain its own roster; this new bundle needs
 # the same pinned bytes with paths relocated to its freshly materialized root.
 (bundle/'source-artifacts.json').write_text(json.dumps(sources,indent=2)+'\n',encoding='utf-8')
 response=load(target/'worker/profiles/SnapshotWorkflowResearchComparison/resources.json');resources=pin(target/'worker/profiles/SnapshotWorkflowResearchComparison/resources.json')
 evidence=load(ROOT/'.artifacts/sp15/nov3-research-control-DRAFT-v2/controller-evidence-policy.json');evidence['AdministrativeResourcesSha256']=resources['Sha256'];save(target/'controller-evidence-policy.json',evidence)
 receipt=dict(Schema='SP15.CurrentOwnedResearchPacket.v1',Admitted=False,Roles=roles,OriginalRoles=source_manifests,SharedManagedOwners=shared,CurrentSemanticModules=semantic,AllNineSemanticOwnersExact=True,SourceCase=pin(bundle/'case.json'),SourceTape=pin(bundle/'source-prices.ndjson'),SourceArtifacts=pin(bundle/'source-artifacts.json'),ResponseBytes=response['limits']['responseBytes'],ResponseChangeReason='20 genuine per-operator snapshots are173-231KB;4MB total response gives99KB SQL field limit,32MB gives~798KB while1MB individual event cap stays unchanged',Scope='One declared authentic MorningBull research source group; no financial lifecycle',FinancialExecutionPermitted=False,DevelopmentStarted=False,PrivateInfrastructureStarted=False,PrepareSource=pin(__file__))
 save(target/'packet-preparation.json',receipt)
 print(json.dumps(dict(Packet=str(target),Preparation=pin(target/'packet-preparation.json'),Worker=roles['worker']['Manifest'],Controller=roles['controller']['Manifest'])))

if __name__=='__main__':main()
