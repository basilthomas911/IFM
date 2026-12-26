"""Prepare exact component qualification inputs for an independent review; never grant trust or start IFM."""
import hashlib,json,pathlib,sys,shutil
ROOT=pathlib.Path(__file__).resolve().parents[2]
def read(p):return json.loads(pathlib.Path(p).read_text(encoding='utf-8-sig'))
def pin(p):
 p=pathlib.Path(p).resolve()
 with p.open('rb') as f:s=hashlib.file_digest(f,'sha256').hexdigest()
 return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=s)
def emit(p,d):
 with p.open('x',encoding='utf-8') as f:json.dump(d,f,indent=2);f.write('\n')
def prepare(c):
 out=pathlib.Path(c['OutputDirectory']).resolve()
 if not out.is_relative_to(ROOT/'.artifacts/w04') or out.exists():raise ValueError('New owned output required')
 out.mkdir(parents=True)
 package=pathlib.Path(c['RuntimePackageRoot']).resolve()
 inputs=out/'inputs';inputs.mkdir()
 def retain(path):
  original=pin(path);p=pathlib.Path(path);dest=inputs/(original['Sha256']+p.suffix)
  if not dest.exists():
   with p.open('rb') as src,dest.open('xb') as dst:shutil.copyfileobj(src,dst,4*1024*1024)
  if pin(dest)['Sha256']!=original['Sha256'] or pin(path)!=original:raise ValueError('Qualification input changed')
  return pin(dest)
 # These are the closed owner planes in the C# verifier, not a self-reported coverage boolean.
 owners={
 'PostgresConnectionAndCommands':['TomasAI.IFM.Framework.Storage','TomasAI.IFM.Application.Storage'],
 'NatsConnectionAndWire':['TomasAI.IFM.Framework.Messaging.Nats'],
 'CoreFilesAndJobs':['TomasAI.IFM.Application.Api.Server.Core'],
 'HarnessSourcesAndOutputs':['TomasAI.IFM.Application.Backtesting','TomasAI.IFM.Application.Backtesting.Worker','TomasAI.IFM.Application.Backtesting.RunHostV2'],
 'EmulatorCheckpointAndDurability':['TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator'],
 'NativeLibraryAndArchiveOwnership':['TomasAI.IFM.Application.MarketData.Rust','TomasAI.IFM.Application.Backtesting.Control'],
 'RecordedClosingQuoteProvider':['TomasAI.IFM.Application.Backtesting.RunHostV2'],
 'NormalInvocationAndMaterialization':['TomasAI.IFM.Application.Backtesting.CasePreparation','TomasAI.IFM.Application.Backtesting.CaseBindings'],
 'OwnedResourceProvisioningAndRetirement':['TomasAI.IFM.Application.Backtesting.CaseResources']}
 names=sorted(set(sum(owners.values(),[])+['TomasAI.IFM.Application.Backtesting.CaseAccess']))
 backend={'TomasAI.IFM.Application.Backtesting.'+n for n in ['CaseBindings','CasePreparation','CaseResources']}
 assemblies=[dict(Name=n,File=pin(package/('controller' if n in backend else 'worker')/(n+'.dll'))) for n in names]
 components=[]
 for r in c['Components']:
  if not r['AssemblyNames'] or not set(r['AssemblyNames'])<=set(names):raise ValueError('Unknown component owner')
  sources=[retain(ROOT/p) for p in r['SourcePaths']]
  if not sources:raise ValueError('Actual source pins required')
  if r['Format']=='NatsSocketComposite':
   composite=read(r['EvidencePath']);composite['Positive']=retain(composite['Positive']['Path'])
   for negative in composite['Negatives']:negative['Evidence']=retain(negative['Evidence']['Path'])
   compositePath=inputs/(r['Id']+'.json');emit(compositePath,composite);evidence=pin(compositePath)
  else:evidence=retain(r['EvidencePath'])
  components.append(dict(Id=r['Id'],Kind=r['Kind'],Format=r['Format'],OriginalEvidence=evidence,SourcePins=sources,AssemblyNames=r['AssemblyNames']))
 planes=[]
 for plane,required in owners.items():
  ids=[r['Id'] for r in c['Components'] if plane in r['Planes']]
  if not ids:raise ValueError('Uncovered plane '+plane)
  planes.append(dict(Id=plane,AssemblyNames=required,ComponentIds=ids))
 selection={k:pin(c[k.removesuffix('Sha256')+'Path'])['Sha256'] for k in ['ReferenceSha256','CaseSha256','QualifiedResolvedSha256']}
 draft=dict(Schema='IFM.Backtesting.AccessEffectQualification.v1',Version=1,Scope='SourceAndComponentQualified',Workload='DailyFutures.v1',OptionsExcluded=True,**selection,Assemblies=assemblies,Planes=planes,Components=components)
 emit(out/'qualification-draft.json',draft)
 # A reviewer must produce this exact contract only after checking the draft and originals.
 review=dict(Schema='IFM.Backtesting.AccessEffectIndependentReview.v1',Version=1,Scope=draft['Scope'],Decision='Pending',**selection,Planes=list(owners),Assemblies=assemblies,ComponentEvidenceSha256s=sorted(set(r['OriginalEvidence']['Sha256'] for r in components)))
 emit(out/'review-template.json',review)
 print(json.dumps(dict(Draft=pin(out/'qualification-draft.json'),ReviewTemplate=pin(out/'review-template.json'),IndependentReviewGranted=False)))
if __name__=='__main__':prepare(read(sys.argv[1]))
