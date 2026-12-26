"""Prepare a finite IM07 catalogue/input manifest only. Does not run the C# driver."""
import argparse, hashlib, json
from pathlib import Path

p=argparse.ArgumentParser()
p.add_argument('--work-root',type=Path,required=True)
p.add_argument('--source-root',type=Path,required=True)
p.add_argument('--new-output',type=Path,required=True)
a=p.parse_args()
a.new_output.mkdir(parents=True,exist_ok=False)
frozen=json.loads((a.work_root/'IM00-frozen-profile.json').read_text(encoding='utf-8-sig'))
case=next(c for c in frozen['cases'] if c['name']=='MorningBull-profit')
def pin(path,expected=None):
    data=path.read_bytes(); sha=hashlib.sha256(data).hexdigest()
    if expected and sha!=expected: raise ValueError('Independent input pin mismatch: '+str(path))
    return dict(path=str(path.resolve()),sha256=sha,maximumBytes=len(data))
def existing(value): return pin(Path(value['path']),value['sha256'])
prepared={Path(v['path']).name:v for v in case['preparedInputs']}
def script(name,point,timing,action,expected,operator='None',target='None',missing='None'):
    return dict(schema='IFM.InMemoryFaultScript.v1',faults=[dict(name=name,selector=dict(point=point,timing=timing,ordinal=1407,occurrence=1,operator=operator,target=target),action=action,expectedOutcome=expected,missingField=missing)])
empty=dict(schema='IFM.InMemoryFaultScript.v1',faults=[])
cases=[dict(name='control.NoFault',kind='NoFault',script=empty,expectedExecutionOutcome='ExecutionDisabled',expectedHandoffCalls=1),dict(name='load.malformed-copy',kind='MalformedLoad',script=empty,expectedExecutionOutcome='InvalidFixture',expectedHandoffCalls=0)]
cases.append(dict(name='capture.missing-ema20',kind='Workflow',script=script('capture.missing-ema20','Capture','Before','MissingInput','InputUnavailable',missing='Ema20'),expectedExecutionOutcome='InputUnavailable',expectedHandoffCalls=0))
for timing in ('Before','After'):
    for operator in ('RegimeDiscovery','MarketCondition','TradeSelection','OrderComposition','RiskManagement'):
        name='operator.'+timing.lower()+'.'+operator
        cases.append(dict(name=name,kind='Workflow',script=script(name,'Operator',timing,'UnexpectedException','TechnicalFailure',operator,'MorningBull'),expectedExecutionOutcome='Error',expectedHandoffCalls=0))
cases.extend([
dict(name='capture.duplicate-trigger',kind='Workflow',script=script('capture.duplicate-trigger','Capture','Before','DuplicateTrigger','DuplicateSuppressed'),expectedExecutionOutcome='ExecutionDisabled',expectedHandoffCalls=1),
dict(name='handoff.known-rejection',kind='Workflow',script=script('handoff.known-rejection','Handoff','Before','KnownPrehandoffRejection','Rejected',target='MorningBull'),expectedExecutionOutcome='Rejected',expectedHandoffCalls=1),
dict(name='handoff.cancel-before-effects',kind='Workflow',script=script('handoff.cancel-before-effects','Handoff','Before','Cancel','Cancelled',target='MorningBull'),expectedExecutionOutcome='Cancelled',expectedHandoffCalls=1)])
catalog=a.new_output/'catalogue.json'
catalog.write_text(json.dumps(dict(schema='IFM.InMemoryCSharp.FaultCatalogue.v1',scope='Nonfinancial: actual five-stage C# consumer, synthetic readonly risk model, test handoff rejection/cancellation before any execution adapter. Actual financial grant/broker/recovery faults remain unqualified.',financialExecutionEnabled=False,cases=cases),indent=2),encoding='utf-8')
malformed=a.new_output/'malformed-copied-case.json';malformed.write_bytes(b'[')
manifest=dict(schema='IFM.InMemoryCSharp.FaultCampaignInputs.v1',scope='Prepared only. Execute after accepted IM04, IM05 and IM06; no financial routes.',case=existing(case['case']),futureTape=existing(prepared['complete-future-tape.json']),raw=existing(prepared['source.dbn']),calibration=existing(prepared['calibration.json']),publications=pin(a.work_root/'morning-bull-profit-publications-v2.json','32c91172024ded914ee91b8651f21d3e4df896abf99a4e5e5c8ea14eef90dc60'),preparationRecipe=pin(a.source_root/'.artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json','f385b00d58699309c0ad5846aea6783d2613ade8efb99964356c230c4f3388fe'),fundingRecipe=pin(a.source_root/'tools/backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json','08eba585c5b453b79291b7381761d4a17fcbcce2eb3eb4db5fda7ffe793c12c7'),catalog=pin(catalog),malformedCase=pin(malformed))
path=a.new_output/'inputs.json';path.write_text(json.dumps(manifest,indent=2),encoding='utf-8')
(a.new_output/'PREPARED-NOT-EXECUTED.md').write_text('# IM07 prepared only\n\n16 finite nonfinancial cases. No test execution, financial host, infrastructure or Development startup occurred during authoring. Run only after root accepts IM04–IM06. Synthetic risk model data is not a grant or spending authority; actual financial handoff/outage/recovery remain unqualified.\n',encoding='utf-8')
print(json.dumps(dict(status='PreparedNotExecuted',cases=len(cases),manifest=pin(path),catalogue=pin(catalog))))
