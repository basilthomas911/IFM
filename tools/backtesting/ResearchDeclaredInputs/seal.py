import pathlib,json,hashlib,shutil
ROOT=pathlib.Path(__file__).resolve().parents[3]
def pin(p):
 b=p.read_bytes();return dict(path=str(p.resolve()),bytes=len(b),sha256=hashlib.sha256(b).hexdigest())
def write(p,v):p.write_text(json.dumps(v,indent=2)+'\n',encoding='utf-8')
out=ROOT/'.artifacts/sp15/declared-input-component-v1';out.mkdir(exist_ok=False)
data=ROOT/'.artifacts/sp15/nov3-calendar-derived-inputs-v2';shutil.copytree(data,out/'data')
for folder in ('ResearchDeclaredInputs','ResearchDeclaredInputs.UnitTests'):
 for p in (ROOT/'tools/backtesting'/folder).rglob('*'):
  if p.is_file() and not any(x in p.parts for x in ('bin','obj','__pycache__')):
   target=out/'source'/p.relative_to(ROOT);target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,target)
for p in [ROOT/'.artifacts/sp15/test-results/research-calendar-derived-inputs-final-v4.trx',ROOT/'.artifacts/sp15/nov3-calendar-frozen-schema-v1.json',ROOT/'tools/backtesting/ResearchDeclaredInputs/bin/Debug/net11.0/ResearchDeclaredInputs.dll']:
 shutil.copyfile(p,out/p.name)
source=ROOT/'.artifacts/sp15/nov3-shared-source-component-v2';families=[]
def f(id,status,origin,pins,algorithm,remaining):families.append(dict(id=id,status=status,origin=origin,sourcePins=[pin(p) for p in pins],algorithmOrModel=algorithm,actualObservationReceiptPins=[],remaining=remaining))
f('SessionCalendar','Available','CausalDerivation',[out/'data/calendar-settings.json',out/'data/calendar-owner.json'],'Actual frozen CSharp configured calendar + declared historical query availability','No original downloaded exchange calendar is claimed; calendar-only derivation does not supply workflow entry windows.')
f('WindowsAndEnablement','PublishedExportRequired','Absent',[],None,'Require independently held actual published child strategy parameters and their exact windows/enabled flags, or a separately declared current-policy historical model.')
f('NativeAndCausalFeatures','Available','CausalDerivation',[source/'prepared-universe/snapshots.json',source/'prepared-universe/producer.json'],'Actual CSharp CaptureOnly detector + original raw CSV/warmup causal prefix','Numeric native facts retained without observed Rust/ACK/journal publication claim; no legacy accepted membership is used.')
f('CurrentAndDcCohorts','NumericSourcesAvailableReceiptsPending','CausalDerivation',[source/'prepared-universe/snapshots.json'],'Actual production EMA/ATR accumulators','Retain actual checkpoint warmth/validity and current/DC cohort metadata after exact original-bit comparison. Do not infer readiness solely from finite numbers; no fabricated original generated IDs.')
f('GuardAndH2','NumericSourcesAvailableReceiptsPending','CausalDerivation',[source/'prepared-universe/causal-history.json'],'Pinned original prepared numeric history;132 causal prior sessions','CompletionEventId/log/stream fields in prepared summaries are absent/zero. Actual normal import+preparation export must establish committed receipts; current-day summary remains excluded.')
f('WorkflowPolicy','PublishedExportRequired','Absent',[],None,'Require actual assigned bundle/activation/deployment/pipeline policy exports, exact effective times and independent provenance. No silent historical rebasing.')
f('CatalogAndProduct','PublishedExportRequired','Absent',[],None,'Require exact genuine catalog/product/variant/construction capability export and identity; no fabricated assignment or Accepted decision.')
f('QuoteFeedEconomicCalendar','ModelOrObservationRequired','Absent',[],None,'Historical quote/feed-health/event roster/coverage/download receipts absent. Declare source-independent models if permitted; never tune from saved trade or expected PnL.')
f('CompletionTimeModel','ModelOrObservationRequired','Absent',[],None,'No historical live completion CreatedOn exists. Any synthetic completion timestamp must be explicitly authored as a model, distinct from observed source time and physical capture.')
f('FinancialSizingObservation','ModelOrObservationRequired','Absent',[],None,'Historical account/fund/portfolio sizing state absent. A hypothetical nonfinancial observation requires explicit model/provenance and supplies no financial grant or effect permission.')
recipe=dict(schema='SP15.DeclaredHistoricalInputRecipe.v1',classification='PreservedSourceWithExplicitModelsAndAbsences',sourceComponentSha256=pin(source/'qualification.json')['sha256'],calendarDataSha256=pin(out/'data/snapshots.json')['sha256'],suppliesTradingAuthority=False,readyForInvocation=False,families=families);write(out/'input-recipe.json',recipe)
assert len(families)==len(set(f['id'] for f in families))==10
original=source/'prepared-universe/snapshots.json';assert pin(original)['sha256']=='240a12426d5855e0c88aef921a6b4dc4bbf568adf6e18c29654a22a99adce39a'
files=[pin(p) for p in sorted(out.rglob('*')) if p.is_file()]
write(out/'qualification.json',dict(schema='SP15.DeclaredInputsCalendar.Component.v1',scope='Data-only calendar enrichment and remaining-input contract; not complete strategy data qualification',focusedPassed=5,failed=0,skipped=0,frozenV13CaseSchemaAndHashesPassed=True,newSnapshots=40,newGroups=10,firstCaseSnapshots=4,oldSourceSnapshotsUnchanged=pin(original),sourceOnlyActualRunPreserved=True,readyForInvocation=False,workflowInvoked=False,databaseInvoked=False,financialEffectsEnabled=False,missingPublicationAndModelFamilies=[f['id'] for f in families if f['status']!='Available'],files=files,actualConsumedModules=[pin(p) for p in sorted((ROOT/'tools/backtesting/ResearchDeclaredInputs/bin/Debug/net11.0').glob('*.dll'))]))
print(json.dumps(pin(out/'qualification.json'),indent=2))
