"""Single offline reviewer follows sealed controller receipts; never starts workflow."""
import argparse,sys,time,json,subprocess,pathlib,hashlib,datetime,shutil
ap=argparse.ArgumentParser();ap.add_argument('corpus',type=pathlib.Path);ap.add_argument('new_audit',type=pathlib.Path);ap.add_argument('--coverage-decision');ap.add_argument('--coverage-decision-sha');ap.add_argument('--source-readiness-profile');ap.add_argument('--source-readiness-sha');a=ap.parse_args();a.new_audit.mkdir(exist_ok=False)
assert bool(a.coverage_decision)==bool(a.coverage_decision_sha)
assert bool(a.source_readiness_profile)==bool(a.source_readiness_sha)
readiness_args=['--source-readiness-profile',a.source_readiness_profile,'--source-readiness-sha',a.source_readiness_sha] if a.source_readiness_profile else []
coverage_args=['--coverage-decision',a.coverage_decision,'--coverage-decision-sha',a.coverage_decision_sha] if a.coverage_decision else []
reviewer=pathlib.Path(__file__).with_name('Review-ResearchCorpus.py').resolve();results={}
tooling=a.new_audit/'tooling';tooling.mkdir()
source_names=['Watch-ResearchCorpusAudit.py','Review-ResearchCorpus.py','Prepare-ResearchTradeComparison.py','Compare-ResearchCandidates.py','ResearchSourceReadiness.py']
source_pins=[]
for name in source_names:
 original=reviewer.with_name(name);copy=tooling/name;shutil.copyfile(original,copy)
 source_pins.append(dict(path=str(original),copy=str(copy),bytes=original.stat().st_size,sha256=hashlib.sha256(original.read_bytes()).hexdigest()))
(tooling/'source-pins.json').write_text(json.dumps(source_pins,indent=2))
def verify_tools():
 for pin in source_pins:
  path=pathlib.Path(pin['path'])
  if path.stat().st_size!=pin['bytes'] or hashlib.sha256(path.read_bytes()).hexdigest()!=pin['sha256']:raise RuntimeError('AUDIT_TOOL_SOURCE_CHANGED:'+str(path))

def state(**extra):
 x=dict(Contract='ResearchRollingAudit.v1',Reviewed=len(results),Passed=sum(r['passed'] for r in results.values()),Sessions=results,ReviewerSha256=next(p['sha256'] for p in source_pins if p['path']==str(reviewer)),ToolingPins=str(tooling/'source-pins.json'),UpdatedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),**extra);tmp=a.new_audit/'status.tmp';tmp.write_text(json.dumps(x,indent=2));tmp.replace(a.new_audit/'status.json')
while len(results)<499:
 found=False
 for receipt in sorted((a.corpus/'receipts').glob('*.json')):
  day=receipt.stem
  if day in results:continue
  verify_tools();found=True;data=json.loads(receipt.read_text());assert data['exitCode']==0;outer=pathlib.Path(data['output']);session=next(x for x in outer.iterdir() if x.is_dir() and x.name.startswith(day+'-'));out=a.new_audit/day
  state(Active=day)
  with (a.new_audit/(day+'.log')).open('x') as log:run=subprocess.run([sys.executable,str(reviewer),'session',str(session),str(out)]+coverage_args+readiness_args,stdout=log,stderr=subprocess.STDOUT)
  verify_tools();report=out/'session-review.json';passed=run.returncode==0 and report.exists() and json.loads(report.read_text())['Passed'];actual=json.loads(report.read_text()) if report.exists() else {};results[day]=dict(ExpectedSourceUnavailableRecords=actual.get('Actual',{}).get('ExpectedSourceUnavailableRecords'),RawTechnicalStops=actual.get('Actual',{}).get('RawTechnicalStops'),TradeScope=actual.get('TradeScope'),CandidateScope=actual.get('CandidateScope'),LegacyCoverage=actual.get('LegacyComparisonCoverage',{}).get('Scope'),passed=passed,exitCode=run.returncode,review=str(report),controllerReceipt=str(receipt));state(Active=None)
  print(json.dumps(dict(date=day,passed=passed,reviewed=len(results))),flush=True)
  if not passed:
   state(StoppedOnFirstFailure=day);raise SystemExit(2)
 if not found:time.sleep(5)
state(Completed=True)
