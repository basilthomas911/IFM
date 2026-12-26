"""Focused schema qualification only; requires jsonschema==4.25.1, starts no IFM host."""
import copy, json
from pathlib import Path
from jsonschema import Draft202012Validator, FormatChecker

ROOT=Path(__file__).resolve().parents[3]
SCHEMAS=ROOT/'tools/backtesting/schemas/es-daily-snapshot/v1'
FIXTURES=ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1'
def read(p): return json.loads(p.read_text(encoding='utf-8-sig'))
schemas=list(SCHEMAS.glob('*.schema.json'))
for p in schemas: Draft202012Validator.check_schema(read(p))
validator=Draft202012Validator(read(SCHEMAS/'EsDailyStrategySnapshot.schema.json'),format_checker=FormatChecker())
snapshots=read(FIXTURES/'morning-bull-profit.opening-group.json')['snapshots']
passed=[]
def expect(name,snapshot,valid):
    errors=list(validator.iter_errors(snapshot))
    if bool(errors)==valid:
        raise AssertionError(name+': '+('; '.join('/'.join(map(str,e.absolute_path))+': '+e.message for e in errors[:6]) or 'invalid payload accepted'))
    passed.append(name)
for snapshot in snapshots: expect('opening:'+snapshot['identity']['strategyCode'],snapshot,True)
missing={'identity':copy.deepcopy(snapshots[0]['identity'])}
expect('all-business-facts-absent',missing,True)
diagnostic=copy.deepcopy(missing)
diagnostic['market']={'status':'SourceFault','value':None,'reason':'producer supplied invalid value','rawDiagnostic':'NaN'}
expect('sourcefault-diagnostic-retained',diagnostic,True)
for key,value in [('major',2),('minor',1),('encodingVersion','Unknown.v2')]:
    bad=copy.deepcopy(missing); bad['identity']['schema'][key]=value
    expect('unsupported:'+key,bad,False)
for key in ('major','minor','encodingVersion'):
    bad=copy.deepcopy(missing); del bad['identity']['schema'][key]
    expect('missing-version:'+key,bad,False)
bad=copy.deepcopy(missing); bad['unexpected']='ignored?'; expect('unknown-top-level-field',bad,False)
bad=copy.deepcopy(missing); bad['identity']['horizon']='Hourly'; expect('unsupported-horizon',bad,False)
bad=copy.deepcopy(missing); bad['identity']['strategyCode']='Unknown'; expect('unsupported-target',bad,False)
bad=copy.deepcopy(missing); bad['identity']['schema']['name']='WrongContract'; expect('wrong-snapshot-schema-name',bad,False)
bad=copy.deepcopy(missing); bad['market']={'status':'NotObserved'}; expect('notobserved-missing-watermark',bad,False)
bad=copy.deepcopy(missing); bad['market']={'status':'Present','value':None}; expect('present-null-value',bad,False)
bad=copy.deepcopy(snapshots[0]); bad['observationCut']['value']['sourceOrdinal']['value']['exactText']=1407
expect('lossy-json-numeric-input',bad,False)
result_validator=Draft202012Validator(read(SCHEMAS/'EsDailyOperatorResult.schema.json'),format_checker=FormatChecker())
positives={'RegimeDiscovery':'Eligible','MarketCondition':'Eligible','TradeSelection':'Selected','OrderComposition':'Composed','RiskManagement':'RiskApproved'}
decisions=[None,'Eligible','NotEligible','NotApplicable','InputUnavailable','ConfigurationUnavailable','Selected','Composed','RiskApproved','BlockedByUpstream','NoDecision']
statuses=['Pending','Running','Evaluated','Failed','TimedOut','NotExecuted','Interrupted']
matrix_cases=0
for operator,positive in positives.items():
    for status in statuses:
        for recording in ('Actor','Controller'):
            for decision in decisions:
                payload={'schema':{'name':'EsDailyOperatorResult','major':1,'minor':0,'encodingVersion':'EsDailyCanonical.v1'},'decisionId':'synthetic-contract-result','identity':snapshots[0]['identity'],'snapshotHash':snapshots[0]['snapshotHash'],'operator':operator,'executionStatus':status,'businessDecision':decision,'recordingIdentity':recording,'evaluatorVersion':'contract-table-only.v1','reasonCode':'CONTRACT.TABLE','explanation':'Independent contract compatibility table; no strategy execution','previousResults':[{'decisionId':'upstream','contentSha256':'0'*64,'operator':'RegimeDiscovery'}]}
                if status in ('Pending','Running'): valid=decision is None
                elif status=='Evaluated': valid=recording=='Actor' and (decision in (positive,'NotEligible','NotApplicable','InputUnavailable','ConfigurationUnavailable') or (decision=='BlockedByUpstream' and operator!='RegimeDiscovery'))
                else: valid=decision=='NoDecision' and (status!='NotExecuted' or recording=='Controller')
                errors=list(result_validator.iter_errors(payload))
                if bool(errors)==valid: raise AssertionError(f'result tuple mismatch {operator}/{status}/{recording}/{decision}: '+('; '.join(e.message for e in errors[:2]) or 'illegal tuple accepted'))
                matrix_cases+=1
catalog=read(SCHEMAS/'field-catalog.json')['sections']
mappings=read(FIXTURES/'source-mappings.json')
expected_fields={section+'.'+name for section,fields in catalog.items() for name in fields}
mapped_fields={entry['contractPath'] for entry in mappings['typedContractFieldMappings']}
assert expected_fields==mapped_fields, 'source mapping/catalog mismatch'
assert len(mappings['blocks'])==14
for entry in mappings['typedContractFieldMappings']:
    assert entry['sourceLocations'] and entry['sourceCut'] and entry['consumers']
    assert all((ROOT/path.split(':')[0]).is_file() for path in entry['sourceLocations'])
result={'schema':'IFM.SP02.SchemaQualification.v1','schemaDocumentsChecked':len(schemas),'casesPassed':len(passed),'resultTupleCasesPassed':matrix_cases,'sourceFieldsMapped':len(mapped_fields),'sourceDataBlocks':len(mappings['blocks']),'cases':passed,'developmentStarted':False,'lifecycleTestsRun':False}
out=ROOT/'.artifacts/sp02/schema-verification.json'; out.parent.mkdir(parents=True,exist_ok=True); out.write_text(json.dumps(result,indent=2)+'\n')
print(json.dumps(result))
