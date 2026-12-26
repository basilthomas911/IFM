"""Frozen legacy research reproduction; writes only a new isolated tree, never reference outputs."""
from pathlib import Path, PureWindowsPath
import argparse,hashlib,json,os,subprocess,sys,time
ROOT=Path(__file__).resolve().parents[2]; ARCHIVE=ROOT/'.artifacts/sp14'
def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def sha(p):
 h=hashlib.sha256()
 with Path(p).open('rb') as f:
  for b in iter(lambda:f.read(4<<20),b''):h.update(b)
 return h.hexdigest()
def canon(p):return str(PureWindowsPath(p)).casefold()
def main():
 a=argparse.ArgumentParser();a.add_argument('--new-root',type=Path,required=True);a.add_argument('--prepare-only',action='store_true');o=a.parse_args();out=o.new_root.resolve()
 if out.exists():raise ValueError('A genuinely new research-only root is required')
 out.mkdir(parents=True);tree=out/'tree';tree.mkdir();site=out/'runtime-site';site.mkdir()
 manifest=read(ARCHIVE/'archive-manifest.json');rows=manifest['ArchiveFiles'];index={canon(r['OriginalPath']):r for r in rows};links=[];maps=[];verified=set()
 def target(original):
  p=PureWindowsPath(original);parts=p.parts
  if len(parts)>3 and parts[1].lower()=='repos' and parts[2].lower()=='ifm':return tree.joinpath(*parts[3:])
  return out/'external'/p.drive.replace(':','').replace('\\','')/Path(*parts[1:])
 def materialize(r,destination=None,verify=True):
  src=ARCHIVE/r['ArchiveBlob'];dst=destination or target(r['OriginalPath']);dst.parent.mkdir(parents=True,exist_ok=True)
  if verify and r['Sha256'] not in verified:
   if src.stat().st_size!=r['Bytes'] or sha(src)!=r['Sha256']:raise ValueError('Preserved source bytes changed:'+r['OriginalPath'])
   verified.add(r['Sha256'])
  if not dst.exists():os.link(src,dst)
  links.append(dict(Original=r['OriginalPath'],Materialized=str(dst),Sha256=r['Sha256'],Bytes=r['Bytes']));return dst
 def mapped(v,load=False):
  if isinstance(v,str) and (PureWindowsPath(v).is_absolute()):
   r=index.get(canon(v));dst=target(v)
   if r and load:materialize(r,dst)
   maps.append(dict(Original=v,Materialized=str(dst),Archived=r is not None));return str(dst)
  if isinstance(v,list):return [mapped(x,load) for x in v]
  if isinstance(v,dict):return {k:mapped(x,load) for k,x in v.items()}
  return v
 studies=['iti-atr-scaled-transfer-v1','es-daily-three-strategy-implementation/reference','es-morning-bear-combined-filters-two-raw-years-v1','es-morning-bear-rebound-first-pass-two-raw-years-v1','es-morning-bear-atr10-stop-width-two-raw-years-v1']
 entries=['es-morning-bear-atr10-dd2000-two-raw-years-v1','es-four-strategy-morning-bear-dd2000-two-raw-years-v1']
 libraries=['iti-dynamic-entry-geometry-v1/common.py','iti-recovery-portfolio-v1/hypotheses/eligibility.py']
 for r in rows:
  norm=PureWindowsPath(r['OriginalPath']).as_posix();relative=norm.split('/.test-results/',1)[-1]
  selected=any(relative.startswith(s+'/') for s in studies) or relative in libraries or any(relative in [s+'/run.py',s+'/verify.py'] for s in entries)
  if selected and Path(relative).suffix in ['.json','.py','.csv','.bin']:materialize(r)
  needle='/models/venv/Lib/site-packages/'
  if needle in norm:
   rel=norm.split(needle,1)[1]
   if rel.split('/')[0] in ['numpy','numpy.libs','tzdata'] or rel.startswith(('numpy-','tzdata-')):materialize(r,site/rel)

 for study in ['iti-atr-scaled-transfer-v1','es-morning-bear-rebound-first-pass-two-raw-years-v1']:
  dst=tree/'.test-results'/study/'plans.json';original=read(dst);rewritten=mapped(original,True);dst.relative_to(out);dst.unlink();dst.write_text(json.dumps(rewritten,indent=2))
 expected={}
 for study,names in [(entries[0],['all-paths.json','accepted-trades.json','results.json']),(entries[1],['trades.json','results.json','capacity-audit.json','offers.json'])]:
  for name in names:
   key=canon('C:/repos/IFM/.test-results/'+study+'/'+name)
   if key in index:
    row=index[key];dst=materialize(row,out/'expected'/study/name);expected[str(dst)]=row['Sha256']
 identity=dict(Contract='LegacyResearchCompatibility.Reproduction.v1',ArchiveManifestSha256=sha(ARCHIVE/'archive-manifest.json'),Materialized=links,PathOnlyMappings=maps,ExpectedBefore=expected,RuntimeExecutable='C:/Python312/python.exe',RuntimeExecutableSha256=sha('C:/Python312/python.exe'),HistoricalInterpreterBinaryIdentityUnavailable=True,StrategyFormulasChanged=False,ExpectedOutputsChanged=False,FinancialLifecycle=False,DevelopmentStarted=False)
 (out/'invocation.json').write_text(json.dumps(identity,indent=2));print(json.dumps(dict(Prepared=str(out),Files=len(links),PathMappings=len(maps))),flush=True)
 if o.prepare_only:return
 env=os.environ.copy();env.update(PYTHONPATH=str(site),PYTHONDONTWRITEBYTECODE='1',PYTHONNOUSERSITE='1',OPENBLAS_NUM_THREADS='1',OMP_NUM_THREADS='1',MKL_NUM_THREADS='1')
 commands=[]
 for study in entries:
  for script in ['run.py','verify.py']:
   cmd=['C:/Python312/python.exe',str(tree/'.test-results'/study/script)];start=time.monotonic();log=out/(study+'-'+script+'.log')
   with log.open('w') as targetlog:result=subprocess.run(cmd,cwd=tree,env=env,stdout=targetlog,stderr=subprocess.STDOUT)
   commands.append(dict(Command=cmd,Cwd=str(tree),ExitCode=result.returncode,Seconds=time.monotonic()-start,Log=str(log)));(out/'commands.json').write_text(json.dumps(commands,indent=2));print(json.dumps(commands[-1]),flush=True)
   if result.returncode:raise RuntimeError('Frozen legacy command failed; original outputs remain untouched')
 comparisons=[]
 for study,names in [(entries[0],['all-paths.json','accepted-trades.json']),(entries[1],['trades.json','offers.json','capacity-audit.json'])]:
  for name in names:
   reference=out/'expected'/study/name
   if not reference.exists():continue
   actual=tree/'.test-results'/study/name;left=read(reference);right=read(actual);comparisons.append(dict(Study=study,Artifact=name,ExactObjectMatch=left==right,ReferenceSha256=sha(reference),ActualSha256=sha(actual)))
 unchanged=all(sha(path)==value for path,value in expected.items())
 report=dict(Contract='LegacyResearchCompatibility.Result.v1',Scope='Frozen setup/outcome inputs; raw-path exits, costs, capacity and account-curve reproduction, not fresh per-ITI strategy generation',Comparisons=comparisons,ExpectedUnchanged=unchanged,Passed=unchanged and all(x['ExactObjectMatch'] for x in comparisons),Commands=commands,FinancialLifecycle=False,DevelopmentStarted=False)
 (out/'comparison.json').write_text(json.dumps(report,indent=2));print(json.dumps(dict(Passed=report['Passed'],ExpectedUnchanged=unchanged,Comparisons=len(comparisons))),flush=True)
 if not report['Passed']:raise RuntimeError('Exact frozen reference mismatch; no expected regeneration permitted')
if __name__=='__main__':main()
