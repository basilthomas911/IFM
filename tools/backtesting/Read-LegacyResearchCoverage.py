"""Read-only original experiment coverage; never an entry/runtime input."""
import importlib.util,json,pathlib,sys,collections
s=importlib.util.spec_from_file_location('p',pathlib.Path(__file__).with_name('Prepare-ResearchTradeComparison.py'));p=importlib.util.module_from_spec(s);s.loader.exec_module(p)
def coverage(manifest,archive,new_output):
 archive=pathlib.Path(archive);a=p.load(archive)['ArchiveFiles'];plans=p.load(manifest)['Sessions']
 def read_member(suffix):
  matches=[x for x in a if x['OriginalPath'].replace('\\','/').endswith(suffix)]
  assert len(matches)==1,suffix
  x=matches[0];path=archive.parent/x['ArchiveBlob'];actual=p.pin(path)
  assert actual['sha256']==x['Sha256'] and actual['bytes']==x['Bytes']
  return p.load(path),actual
 roster,rosterpin=read_member('/iti-dynamic-entry-geometry-v1/sessions.json')
 override={x['Date'] for x in roster}
 rows=[]
 for plan in plans:
  suffix='/iti-atr-scaled-transfer-v1/'
  n,np=read_member(suffix+'native/'+plan['PlanKey']+'.json')
  e,ep=read_member(suffix+'extracted/'+plan['PlanKey']+'.json')
  ns=[x for x in n['Sessions'] if x['Date']==plan['ValueDate'] and x['Contract']==plan['Contract']]
  es=[x for x in e['Sessions'] if x['Date']==plan['ValueDate'] and x['Contract']==plan['Contract']]
  assert len(ns)==len(es)==1
  calculated=plan['ValueDate'] in override if plan['ValueDate']>='2025-12-01' else ns[0]['Eligible']
  assert type(calculated)==bool and calculated==es[0]['Eligible']
  assert ns[0]['Rows']==es[0]['Rows']==plan['Raw12']['Bytes']//12
  rows.append(dict(PlanKey=plan['PlanKey'],Date=plan['ValueDate'],Contract=plan['Contract'],NativeEligible=ns[0]['Eligible'],EffectiveLegacyStudyEligible=calculated,Scope='LegacyStrategyEvaluated' if calculated else 'NoLegacyStrategyEvaluation',Native=np,Extracted=ep,RawSource=plan['Raw12']))
 counts=collections.Counter(x['Scope'] for x in rows)
 result=dict(Contract='ResearchReadOnlyOriginalStudyCoverage.v1',Manifest=p.pin(manifest),Archive=p.pin(archive),OverrideRoster=rosterpin,Post202512Override='date membership overrides native flag before extract.py43 skip',Sessions=rows,Counts=dict(counts),RuntimeUseForbidden=True,ExpectedTradeOutcomesUsed=False)
 with pathlib.Path(new_output).open('x') as f:json.dump(result,f,indent=2)
 return result
if __name__=='__main__':
 r=coverage(*sys.argv[1:]);print(json.dumps(dict(Counts=r['Counts'],Output=p.pin(sys.argv[3]))))
