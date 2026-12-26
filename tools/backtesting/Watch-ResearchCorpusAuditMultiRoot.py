"""Continue verification with preserved strict reports; no tolerance or runtime work."""
import argparse,sys,time,json,subprocess,pathlib,hashlib,datetime,shutil,importlib.util
ap=argparse.ArgumentParser()
for name in ['corpus','new_audit','prior_audit']:ap.add_argument(name,type=pathlib.Path)
for name in ['coverage-decision','coverage-decision-sha','source-readiness-profile','source-readiness-sha','reporting-disposition','reporting-disposition-sha']:ap.add_argument('--'+name,required=True)
ap.add_argument('--replacement-reviews',type=pathlib.Path)
ap.add_argument('--additional-corpus',type=pathlib.Path,action='append',default=[])
a=ap.parse_args();a.new_audit.mkdir(exist_ok=False)
base=pathlib.Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('disposition',base/'ResearchRecordedDifferenceDisposition.py')
d=importlib.util.module_from_spec(spec);spec.loader.exec_module(d);p=d.p
reviewer=base/'Review-ResearchCorpus.py';tooling=a.new_audit/'tooling';tooling.mkdir();pins=[]
oldpins=json.loads((a.prior_audit/'tooling/source-pins.json').read_text())
for pin in oldpins:
  assert p.pin(pin['copy'])['sha256']==pin['sha256']
names=[pathlib.Path(x['path']).name for x in oldpins]+['Watch-ResearchCorpusAuditDisposition.py','ResearchRecordedDifferenceDisposition.py','ResearchCandidateFrameMapping.py']
names.append(pathlib.Path(__file__).name)
names=list(dict.fromkeys(names))
for name in names:
 src=base/name;dst=tooling/name;shutil.copyfile(src,dst);pins.append(dict(**p.pin(src),copy=str(dst)))
(tooling/'source-pins.json').write_text(json.dumps(pins,indent=2))
def verify_tools():
 for pin in pins:
  actual=p.pin(pin['path']);assert actual['sha256']==pin['sha256'] and actual['bytes']==pin['bytes'],'Frozen audit source changed'
results={}
def state(**extra):
 values=list(results.values());status=dict(Contract='ResearchRollingAuditDisposition.v1',Reviewed=len(values),
  StrictQualified=sum(x['StrictEligibleFieldParity'] is True for x in values),
  NumericDifferenceCases=sum(bool(x['RecordedNumericDifferences']) for x in values),
  VerifiedCurrent=sum(x['CurrentExecutionVerified'] for x in values),
  QualifiedForContinuedReview=sum(x['ReviewContinues'] for x in values),
  LegacyStudyExcluded=sum(x['ReviewDisposition']=='LegacyStudyExcluded' for x in values),
  Sessions=results,CorpusRoots=[str(x)for x in [a.corpus]+a.additional_corpus],ToolingPins=str(tooling/'source-pins.json'),ReportingDisposition=p.pin(a.reporting_disposition),
  UpdatedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),**extra)
 tmp=a.new_audit/'status.tmp';tmp.write_text(json.dumps(status,indent=2));tmp.replace(a.new_audit/'status.json')
def assess(day,review,receipt,reused=False):
 r=p.load(review)
 assert r['Reviewer']['sha256'] in {x['sha256'] for x in pins+oldpins if pathlib.Path(x['path']).name=='Review-ResearchCorpus.py'}
 for key in ['TradeReport','CandidateReport','Execution','ReadinessQualification']:p.readpin(r[key])
 result=d.assess_report(review,a.reporting_disposition,a.reporting_disposition_sha)
 out=a.new_audit/day;out.mkdir(exist_ok=True)
 assessment=out/'review-disposition.json'
 with assessment.open('x')as f:json.dump(result,f,indent=2)
 results[day]=dict(result,review=str(review),assessment=p.pin(assessment),controllerReceipt=str(receipt),ReusedImmutableReview=reused)
 state(Active=None);return result['ReviewContinues']
prior=p.load(a.prior_audit/'status.json')
replacements=p.load(a.replacement_reviews) if a.replacement_reviews else {}
for day,old in prior['Sessions'].items():
 review=pathlib.Path(old['review'])
 if day in replacements:
  original=p.load(review);replacement=p.load(replacements[day])
  assert all(original[k]==replacement[k] for k in ['PlanKey','Date','FuturesContract','Execution','RawSource','SessionInput'])
  review=pathlib.Path(replacements[day])
 if review.exists():assert assess(day,review,pathlib.Path(old['controllerReceipt']),True),day
state(Active=None)
args=['--coverage-decision',a.coverage_decision,'--coverage-decision-sha',a.coverage_decision_sha,
 '--source-readiness-profile',a.source_readiness_profile,'--source-readiness-sha',a.source_readiness_sha]
while len(results)<499:
 found=False
 receipts={}
 for corpus in [a.corpus]+a.additional_corpus:
  for path in (corpus/'receipts').glob('*.json'):
   assert path.stem not in receipts,'Duplicate source date across sealed roots: '+path.stem
   receipts[path.stem]=path
 for receipt in sorted(receipts.values(),key=lambda path:path.stem):
  day=receipt.stem
  if day in results:continue
  verify_tools();found=True;data=p.load(receipt);assert data['exitCode']==0
  outer=pathlib.Path(data['output']);session=next(x for x in outer.iterdir() if x.is_dir() and x.name.startswith(day+'-'))
  out=a.new_audit/day;state(Active=day)
  with (a.new_audit/(day+'.log')).open('x')as log:
   run=subprocess.run([sys.executable,str(reviewer),'session',str(session),str(out)]+args,stdout=log,stderr=subprocess.STDOUT)
  verify_tools();review=out/'session-review.json'
  if not review.exists():state(StoppedOnUnexpectedFailure=day);raise SystemExit(2)
  continued=assess(day,review,receipt)
  print(json.dumps(dict(date=day,continued=continued,strict=p.load(review)['Passed'],reviewed=len(results))),flush=True)
  if not continued:state(StoppedOnUnexpectedDifference=day);raise SystemExit(2)
 if not found:time.sleep(5)
state(Completed=True)
