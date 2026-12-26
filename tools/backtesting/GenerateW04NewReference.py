"""Build a NEW nonfinal reference and externally reviewable owner proof from frozen bytes and original evidence."""
import argparse,hashlib,json,os,pathlib,xml.etree.ElementTree as ET
from decimal import Decimal
ROOT=pathlib.Path(__file__).resolve().parents[2]
def read(p):return json.loads(pathlib.Path(p).read_text(encoding='utf-8-sig'))
def digest(p):
 with pathlib.Path(p).open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def require(test,message):
 if not test:raise ValueError(message)
def pin(p):p=pathlib.Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=digest(p))
def verify(p):
 path=pathlib.Path(p['Path']);require(path.is_absolute() and path.is_file(),'Exact existing source pin required')
 require(not any(x.is_symlink() or x.is_junction() for x in [path,*path.parents]),'Linked source forbidden')
 require(path.stat().st_size==p['Bytes'] and digest(path)==p['Sha256'],'Source pin changed');return path
def canonical(value):return json.dumps(value,sort_keys=True,separators=(',',':'),ensure_ascii=False).encode()
def build(config):
 out=pathlib.Path(config['OutputDirectory']).resolve();require(out.is_relative_to(ROOT/'.artifacts/w04') and not out.exists(),'New owned reference output required')
 package=pathlib.Path(config['RuntimePackageRoot']).resolve();require(package.is_relative_to(ROOT/'.artifacts/w04/packages') and package.is_dir(),'Exact frozen W04 package required')
 worker=package/'worker';require(worker.is_dir(),'Actual normal worker package required')
 old=read(ROOT/'.artifacts/w02-contracts/morning-bull-profit-v3/reference.json')
 admission=read(ROOT/'.artifacts/blocker-resolution/evidence/daily-startup-qualified-v17/runtime-capability-admission.json')
 out.mkdir(parents=True);store=ROOT/'.artifacts/w02-contracts/content'
 def descriptor(path,role,codec):
  p=pin(path);target=store/p['Sha256']
  if target.exists():require(digest(target)==p['Sha256'],'CAS collision')
  else:
   with pathlib.Path(path).open('rb') as src,target.open('xb') as dst:
    import shutil;shutil.copyfileobj(src,dst,4*1024*1024);dst.flush();os.fsync(dst.fileno())
  return dict(role=role,schemaId=codec,schemaVersion=1,bytes=p['Bytes'],sha256=p['Sha256'],contentId='sha256:'+p['Sha256'])
 def emit(name,value):
  p=out/name
  with p.open('x',encoding='utf-8') as f:json.dump(value,f,indent=2);f.write('\n');f.flush();os.fsync(f.fileno())
  return p
 sources=[]
 # Conservative owner-source superset includes original Compile Include inputs,
 # while the frozen Core producer remains independently identified by its hash.
 linked_owners={'TomasAI.IFM.Application.Api.Server.Core','TomasAI.IFM.Framework.Storage','TomasAI.IFM.Framework.Messaging.Nats','TomasAI.IFM.Framework.Messaging','TomasAI.IFM.Application.Storage','TomasAI.IFM.Application.MarketData.Rust','TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator','TomasAI.IFM.Application.Backtesting'}
 for directory in ROOT.iterdir():
  if not directory.is_dir() or not(directory.name.startswith('TomasAI.IFM.Application.Backtesting.') or directory.name in linked_owners or directory.name=='tools'):continue
  if directory.name=='tools':selected=[directory/'backtesting']
  else:selected=[directory]
  for selected_root in selected:
   for parent,dirs,files in os.walk(selected_root):
    dirs[:]=[d for d in dirs if d not in ('bin','obj','__pycache__','.git')]
    for name in files:
     if pathlib.Path(name).suffix in ('.cs','.csproj','.py','.json','.props','.targets') and not name.endswith('.log'):sources.append(pin(pathlib.Path(parent)/name))
 for build_name in ('Directory.Build.props','Directory.Build.targets','Directory.Packages.props','global.json','NuGet.Config'):
  if (ROOT/build_name).is_file():sources.append(pin(ROOT/build_name))
 inventory=emit('reference-source-inventory.json',dict(Schema='IFM.ReferenceIdentityInventory.v1',Version=1,Scope='SourceAndComponentQualified',UserApprovedCandidateInfrastructureHooks=True,Dr1Preservation=pin(verify(config['Dr1Preservation'])),Sources=sources,NormalApplicationStarted=False,FullLifecycleExecuted=False))
 binary_paths={};replacements=[]
 for artifact in old['artifacts']:
  name=artifact['role'].removeprefix('reference-');extension='.exe' if artifact['schemaId']=='Binary.Exe.v1' else '.dll'
  if name=='TomasAI.IFM.Application.Backtesting.RunHost':actual='TomasAI.IFM.Application.Backtesting.RunHostV2.dll'
  else:actual=name+extension
  candidates=[p for p in [worker/actual,package/'native'/actual] if p.is_file()]
  require(len(candidates)==1,'One selected runtime artifact required: '+actual);p=candidates[0];binary_paths[p.stem]=p
  if digest(p)!=artifact['sha256']:replacements.append(dict(OldSha256=artifact['sha256'],New=pin(p)))
 for name in config['AdditionalAssemblyNames']:
  backend_owners={'TomasAI.IFM.Application.Backtesting.CaseBindings','TomasAI.IFM.Application.Backtesting.CasePreparation','TomasAI.IFM.Application.Backtesting.CaseResources'}
  selected_root=package/'controller' if name in backend_owners else worker
  p=selected_root/(name+'.dll');require(p.is_file(),'Required role-selected runtime assembly missing: '+name);binary_paths[name]=p
 core=worker/'TomasAI.IFM.Application.Api.Server.Core.dll';history=read(verify(config['HistoryQualification']))
 require(history['Status']=='Passed' and history['CandidateCore']['Sha256']==digest(core),'Frozen reference Core must equal actual normal history producer')
 artifacts=[descriptor(p,'reference-'+name,'Binary.Exe.v1' if p.suffix=='.exe' else 'Binary.Dll.v1') for name,p in sorted(binary_paths.items())]
 binary_set=hashlib.sha256(canonical([{k:a[k] for k in ('role','schemaId','bytes','sha256')} for a in sorted(artifacts,key=lambda a:a['role'])])).hexdigest()
 composites=[];original_descriptors=[]
 for row in config['Evidence']:
  originals=[]
  for item in row['Originals']:
   path=verify(item['Pin']);fmt=item['Format']
   if fmt=='Trx':
    c=ET.parse(path).find('.//{*}Counters');require(c is not None and int(c.get('total','0'))>0 and c.get('total')==c.get('passed') and int(c.get('failed','0'))==int(c.get('notExecuted','0'))==0,'Incomplete or failed original TRX')
   elif fmt=='Pricing':
    d=read(path);require(Decimal(str(d['MidpointToNaturalFraction']))==Decimal('0.50') and d['MaximumAdverseMoveTicks']==0 and d['ParameterImportOverridesComposition'] is False and d['ApplicationStarted'] is False,'Normal pricing original not qualified')
    require(all(x['Sha256'] in {a['sha256'] for a in artifacts} for x in d['FrozenAssemblies'] if x['Path'].endswith(('TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Contracts.Trade.dll'))),'Pricing domains differ')
   elif fmt=='Json':require(read(path).get('Status')=='Passed','Original component JSON is not Passed')
   elif fmt=='Provenance':read(path)
   else:raise ValueError('Explicit original evidence format required')
   original_codec='Json.NormalPricingReferenceProof.v1' if fmt=='Pricing' else 'Bytes.ComponentQualificationOriginal.v1'
   original_artifact=descriptor(path,'original-'+row['Kind']+'-'+str(len(originals)),original_codec);original_descriptors.append(original_artifact)
   originals.append(dict(Format=fmt,Pin=pin(path),Artifact=original_artifact))
  require(originals and any(x['Format']!='Provenance' for x in originals),'Substantive original component receipts required')
  p=emit('component-'+row['Kind']+'.json',dict(Schema='IFM.SourceComponentEvidence.v1',Version=1,Scope='SourceAndComponentQualified',Status='Passed',Kind=row['Kind'],Originals=originals,NormalApplicationStarted=False,FullLifecycleExecuted=False))
  composites.append(dict(Kind=row['Kind'],Artifact=descriptor(p,'component-'+row['Kind'],'Json.ComponentQualificationEvidence.v1')))
 owners=[]
 old_by_sha={a['sha256']:a['role'].removeprefix('reference-') for a in old['artifacts']}
 for owner in admission['ActualAdapters']:
  name=old_by_sha[owner['Sha256']];name='TomasAI.IFM.Application.Backtesting.RunHostV2' if name=='TomasAI.IFM.Application.Backtesting.RunHost' else name
  owners.append(dict(Id=owner['Id'],Type=owner['Type'],BinarySha256=digest(binary_paths[name]),ObservationScope='AcceptedPETypeMetadataAndInheritedContracts_NotNewStartup'))
 proof=emit('source-component-owner-proof.json',dict(Version=1,Scope='SourceAndComponentQualified',Workload='DailyFutures.v1',OptionsExcluded=True,NormalApplicationStarted=False,FullLifecycleExecuted=False,SourceIdentityInventorySha256=digest(inventory),ReferenceBinarySetSha256=binary_set,InheritedProfileSha256='90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c',HistoricalW01RuntimeProofSha256='bcb29e979e0ee53e32d31399152c714778586a0c773bdc98d97ea2c4e38e54ec',Components=owners,Evidence=composites))
 reference=old.copy();reference.update(referenceId=config['ReferenceId'],sourceIdentity=dict(revision=old['sourceIdentity']['revision'],modifications=descriptor(inventory,'source-modifications','Json.ReferenceIdentityInventory.v1'),acceptanceScope='SourceAndComponentQualified'),artifacts=artifacts+original_descriptors+[x['Artifact'] for x in composites]+[descriptor(proof,'source-component-owner-proof','Json.SourceComponentOwnerQualification.v1')])
 ref_path=emit('reference.json',reference)
 report=dict(Version=1,Reference=pin(ref_path),OwnerProof=pin(proof),OwnerProofTrustAutomaticallyGranted=False,SourceInventory=pin(inventory),ReferenceBinarySetSha256=binary_set,BinaryReplacements=replacements,NormalApplicationStarted=False,FullLifecycleExecuted=False,CoverageValidated=False)
 emit('reference-authoring-receipt.json',report);return report
if __name__=='__main__':
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('configuration',type=pathlib.Path);a=p.parse_args();print(json.dumps(build(read(a.configuration))))
