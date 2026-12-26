from pathlib import Path
import json,hashlib,shutil,datetime,struct
REPO=Path(__file__).resolve().parents[2]
def pin(p):
 p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def managed(p):
 b=p.read_bytes()
 if len(b)<256 or b[:2]!=b'MZ':return False
 pe=struct.unpack_from('<I',b,60)[0];opt=pe+24;magic=struct.unpack_from('<H',b,opt)[0];directory=opt+(112 if magic==0x20b else 96)
 return struct.unpack_from('<II',b,directory+14*8)[0]!=0
def write(p,v):p.write_text(json.dumps(v,indent=2));return pin(p)
root=REPO/'.artifacts/sp11c/prepared-normal-owned-v1'/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');root.mkdir(parents=True)
for role,src in [('owner','.artifacts/sp11c/preparation-controller-v5/component'),('child','.artifacts/sp11c/preparation-controller-v5/child-component')]:shutil.copytree(REPO/src,root/role)
inputs=root/'inputs';inputs.mkdir()
original=REPO/'.artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z'
base=json.loads((original/'normal-owner-admission-DRAFT.json').read_text());template=original/'inputs/component-profile.json';tv=json.loads(template.read_text());rv=json.loads(Path(tv['Resources']['Path']).read_text());assert rv['limits']['databasePoolConnections']==64;rv['limits']['databasePoolConnections']=64;rv['profileId']='NormalPreparedHistoryComponent.Runtime.v1';resources=write(inputs/'resources.json',rv)
metrics=Path(tv['Resources']['Path']).parent/'metrics.json'
if metrics.exists():shutil.copy2(metrics,inputs/'metrics.json')
recipe=REPO/'.artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json';shutil.copy2(recipe,inputs/'nov4-application-recipe.json');recipepin=pin(inputs/'nov4-application-recipe.json')
effects=write(inputs/'effects.json',dict(Version=1,Contract='PreparationEffects.v1',OwnedMetadataImports=True,OwnedNats=True,NativeDefinitionProjection=True,StrategyEvaluation=False,FinancialCommit=False,NativeMarketData=False,DevelopmentResources=False))
native=json.loads((REPO/'.artifacts/sp16/native-mapping-owned-recipe-v9/invocation.json').read_text())['Request']['Executable']
profile=write(inputs/'preparation-profile.json',dict(Version=1,Contract='NormalPreparedHistoryComponent.v1',ResourceTemplate=pin(template),Effects=effects,InputRecipe=recipepin,NativeExecutable=native,OriginalOwnerModuleRoot=str(REPO/'.artifacts/sp12/prepared-history-compatibility-v1/original-owner'),NativeSubject=dict(Dataset='GLBX.MDP3',ProviderSymbol='ESZ6',Instrument=10252,Publisher=1),Resources=resources))
manifest_template=json.loads((original/'owner/runtime-component-normal.json').read_text())
packages={}
for role,entry in [('owner','SnapshotPreparationController.dll'),('child','SnapshotPreparationInvocation.dll')]:
 directory=root/role;manifest=dict(manifest_template);manifest.update(ProfileId='NormalPreparedHistoryComponent.v1',Qualification='ComponentOnly',Files=[pin(p) for p in sorted(directory.rglob('*')) if p.is_file()],EntryAssembly=pin(directory/entry),AssemblySelection={p.stem:str(p.resolve()) for p in sorted(directory.rglob('*.dll')) if managed(p) and not p.stem.endswith('.resources')});packages[role]=write(directory/'runtime-component-preparation.json',manifest)
admission=dict(base);admission.update(Contract='PreparationOwnerAdmission.v1',RootAdmitted=False,OwnerPackage=packages['owner'],ChildPackage=packages['child'],ComponentProfile=profile,SourceArtifact=recipepin,AdministrativeResources=resources,InputRoot=str(REPO),NormalEnvironment='Backtesting')
write(root/'preparation-owner-admission-DRAFT.json',admission)
(root/'packet-location.txt').write_text(str(root));print(root)
