"""Bounded offline review of disjoint sealed corpus roots; runtime is never launched."""
import argparse,sys,time,json,subprocess,pathlib,shutil,importlib.util,concurrent.futures,datetime
ap=argparse.ArgumentParser()
for name in ['corpus','new_audit','prior_audit']:ap.add_argument(name,type=pathlib.Path)
for name in ['coverage-decision','coverage-decision-sha','source-readiness-profile','source-readiness-sha','reporting-disposition','reporting-disposition-sha','reason-vocabulary','reason-vocabulary-sha']:ap.add_argument('--'+name,required=True)
ap.add_argument('--additional-corpus',type=pathlib.Path,action='append',default=[])
ap.add_argument('--replacement-reviews',type=pathlib.Path);ap.add_argument('--workers',type=int,default=2)
a=ap.parse_args();assert 1<=a.workers<=2;a.new_audit.mkdir(exist_ok=False)
base=pathlib.Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('d',base/'ResearchRecordedDifferenceDisposition.py');d=importlib.util.module_from_spec(spec);spec.loader.exec_module(d);p=d.p
roots=[a.corpus]+a.additional_corpus;tooling=a.new_audit/'tooling';tooling.mkdir();pins=[];trusted_reviewers=set()
for file in a.prior_audit.parent.glob('audit-rolling*/tooling/source-pins.json'):
 for pin in p.load(file):
  copy=pathlib.Path(pin['copy']);assert p.pin(copy)['sha256']==pin['sha256']
  if pathlib.Path(pin['path']).name=='Review-ResearchCorpus.py':trusted_reviewers.add(pin['sha256'])
names=['Review-ResearchCorpus.py','Prepare-ResearchTradeComparison.py','Compare-ResearchCandidates.py','ResearchSourceReadiness.py','ResearchCandidateFrameMapping.py','ResearchRecordedDifferenceDisposition.py',pathlib.Path(__file__).name]
for name in names:
 src=base/name;dst=tooling/name;shutil.copyfile(src,dst);pins.append(dict(**p.pin(src),copy=str(dst)))
trusted_reviewers.add(p.pin(base/'Review-ResearchCorpus.py')['sha256']);(tooling/'source-pins.json').write_text(json.dumps(pins,indent=2))
def verify():
 for pin in pins:assert p.pin(pin['path'])['sha256']==pin['sha256'],'Frozen audit source changed'
def receipts():
 result={}
 for root in roots:
  for path in (root/'receipts').glob('*.json'):
   assert path.stem not in result,'Duplicate date across source roots';result[path.stem]=path
 return result
results={};failure_days=[]
def state(active=None,**extra):
 values=list(results.values());s=dict(Contract='ResearchMultiRootBoundedAudit.v1',Reviewed=len(values),StrictQualified=sum(x['StrictEligibleFieldParity'] is True for x in values),NumericDifferenceCases=sum(bool(x['RecordedNumericDifferences']) for x in values),StrictFailedNumericFields=sum(len(x['RecordedNumericDifferences'])for x in values),StrictEligibleFailedCases=sum(x['StrictEligibleFieldParity'] is False for x in values),VerifiedCurrent=sum(x['CurrentExecutionVerified'] for x in values),QualifiedForContinuedReview=sum(x['ReviewContinues'] for x in values),LegacyStudyExcluded=sum(x['ReviewDisposition']=='LegacyStudyExcluded' for x in values),Sessions=results,UnexpectedFailureDates=failure_days,Active=active or [],CorpusRoots=[str(x)for x in roots],Workers=a.workers,ToolingPins=str(tooling/'source-pins.json'),UpdatedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),**extra)
 tmp=a.new_audit/'status.tmp';tmp.write_text(json.dumps(s,indent=2))
 for attempt in range(20):
  try:tmp.replace(a.new_audit/'status.json');break
  except PermissionError:
   if attempt==19:
    (a.new_audit/'status-persistence-failure.json').write_text(json.dumps(dict(Contract='ResearchAuditStatusPersistenceFailure.v1',Error='Atomic status replacement remained denied after bounded retry',TemporaryStatus=str(tmp),ResultsRetained=True,Attempts=20)))
    raise
   time.sleep(.1)
def accept(day,review,receipt,reused=False):
 r=p.load(review);assert r['Date']==day and r['Reviewer']['sha256'] in trusted_reviewers
 for key in ['TradeReport','CandidateReport','Execution','ReadinessQualification']:p.readpin(r[key])
 assessment=d.assess_report(review,a.reporting_disposition,a.reporting_disposition_sha)
 out=a.new_audit/day;out.mkdir(exist_ok=True);path=out/'review-disposition.json'
 with path.open('x')as f:json.dump(assessment,f,indent=2)
 results[day]=dict(assessment,review=str(review),assessment=p.pin(path),controllerReceipt=str(receipt),ReusedImmutableReview=reused)
 return assessment['ReviewContinues']
prior=p.load(a.prior_audit/'status.json');replacement=p.load(a.replacement_reviews) if a.replacement_reviews else {};all_receipts=receipts()
for day,old in prior['Sessions'].items():
 review=pathlib.Path(replacement.pop(day,old['review']));assert accept(day,review,pathlib.Path(old['controllerReceipt']),True),day
for day,path in replacement.items():assert accept(day,pathlib.Path(path),all_receipts[day],True),day
args=['--coverage-decision',a.coverage_decision,'--coverage-decision-sha',a.coverage_decision_sha,'--source-readiness-profile',a.source_readiness_profile,'--source-readiness-sha',a.source_readiness_sha,'--reason-vocabulary',a.reason_vocabulary,'--reason-vocabulary-sha',a.reason_vocabulary_sha]
def work(day,receipt):
 verify();r=p.load(receipt);assert r['exitCode']==0;outer=pathlib.Path(r['output']);case=next(x for x in outer.iterdir()if x.is_dir()and x.name.startswith(day+'-'));out=a.new_audit/day
 with (a.new_audit/(day+'.log')).open('x')as log:run=subprocess.run([sys.executable,str(base/'Review-ResearchCorpus.py'),'session',str(case),str(out)]+args,stdout=log,stderr=subprocess.STDOUT)
 verify();return day,receipt,out/'session-review.json',run.returncode
state();pending={};failed=False
with concurrent.futures.ThreadPoolExecutor(max_workers=a.workers)as pool:
 while len(results)<499 or pending:
  available=receipts();active={v[0]for v in pending.values()}
  if not failed:
   for day in sorted(set(available)-set(results)-active):
    if len(pending)>=a.workers:break
    f=pool.submit(work,day,available[day]);pending[f]=(day,available[day])
  if not pending:
   if failed:break
   state();time.sleep(5);continue
  state(active=[v[0]for v in pending.values()]);done,_=concurrent.futures.wait(pending,timeout=5,return_when=concurrent.futures.FIRST_COMPLETED)
  for f in done:
   day,receipt=pending.pop(f);day,receipt,review,code=f.result()
   ok=code in [0,2] and review.exists()and accept(day,review,receipt)
   print(json.dumps(dict(date=day,continued=ok,reviewed=len(results))),flush=True)
   if not ok:failed=True;failure_days.append(day);state(StoppedOnUnexpectedFailure=day)
  state(active=[v[0]for v in pending.values()],AdmissionStopped=failed)
  if failed and not pending:break
state(Completed=len(results)==499,AdmissionStopped=failed)
raise SystemExit(2 if failed else 0)
