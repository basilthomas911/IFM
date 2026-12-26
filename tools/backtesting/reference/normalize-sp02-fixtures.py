"""Expand fixture contracts from the independently declared field catalog.

Only authored JSON and the checked-in contract catalog are inputs; no C# output.
"""
import importlib.util
import json
import hashlib
import copy
from pathlib import Path

root=Path(__file__).resolve().parents[3]
directory=root/'tools/backtesting/fixtures/es-daily-snapshot/v1'
catalog=json.loads((root/'tools/backtesting/schemas/es-daily-snapshot/v1/field-catalog.json').read_text())['sections']

def field(value, kind):
    value=dict(value)
    if 'status' not in value: value={'status':'Present','value':value} if value else {}
    result={'status':'NotCaptured','value':None,'sourceReceipt':None,'reason':None,'knownThroughWatermark':None,'rawDiagnostic':None}
    result.update(value)
    if result['value'] is not None: result['value']=body(result['value'],kind)
    for k in ('sourceReceipt','knownThroughWatermark'):
        if result[k] is not None: result[k]=body(result[k],'SourceReceipt')
    return result

def body(value,kind):
    if kind=='string': return value
    if kind=='Number': return {'numericType':value['numericType'],'unit':value['unit'],'producerVersion':value['producerVersion'],'exactText':value.get('exactText'),'bitsHex':value.get('bitsHex'),'displayText':value.get('displayText')}
    if kind=='Flag': return {'value':value['value']}
    rosters={'SessionRoster':'SessionSummary','WindowRoster':'Window','PolicyScalars':'PolicyScalar','EconomicEventRoster':'EconomicEvent','ManifestReferences':'ManifestReference','ResultReferences':'ResultReference'}
    if kind in rosters:
        return {'items':[body(v,rosters[kind]) for v in value.get('items',[])]}
    if kind in catalog: return {k:field(value.get(k,{}),v) for k,v in catalog[kind].items()}
    return value

def normalize():
    path=directory/'morning-bull-profit.opening-group.json'
    opening=json.loads(path.read_text())
    types={'observationCut':'ObservationCut','instrumentSession':'InstrumentSession','trigger':'Trigger','dcIndicators':'IndicatorFacts','market':'MarketFacts','configuration':'ResolvedConfiguration','catalog':'CatalogAssignment','preparation':'PreparationManifest','financialObservation':'FinancialObservation','priorContext':'PriorContext','provenance':'Provenance','morningBull':'MorningBullPayload','morningBear':'MorningBearPayload','afternoonBullFade':'AfternoonBullFadePayload','afternoonBearExtension':'AfternoonBearExtensionPayload'}
    for snapshot in opening['snapshots']:
        for key,kind in types.items(): snapshot[key]=field(snapshot.get(key,{}),kind)
        snapshot['extensions']=snapshot.get('extensions',{})
    spec=importlib.util.spec_from_file_location('reference',Path(__file__).with_name('es-daily-canonical-v1.py'))
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    vectors=[]
    for snapshot in opening['snapshots']:
        data=module.canonical(module.project(snapshot,True))
        snapshot['snapshotHash']=hashlib.sha256(data).hexdigest()
        vectors.append({'strategyCode':snapshot['identity']['strategyCode'],'projection':'Explicit contract defaults expanded independently from checked-in field catalog; only outer snapshotHash excluded','expectedHex':data.hex(),'expectedSha256':snapshot['snapshotHash']})
    path.write_text(json.dumps(opening,indent=2)+'\n')
    (directory/'opening-payload-vectors.json').write_text(json.dumps({'encodingVersion':module.VERSION,'origin':'Independent Python reference from authored inputs and field catalog only','vectors':vectors},indent=2)+'\n')
    mappings_path=directory/'source-mappings.json'
    mappings=json.loads(mappings_path.read_text())
    entries=mappings['typedContractFieldMappings']
    known={entry['contractPath'] for entry in entries}
    for section,fields in catalog.items():
        for name,kind in fields.items():
            key=section+'.'+name
            if key not in known:
                template=next(e for e in entries if e['contractPath'].startswith(section+'.'))
                entry=copy.deepcopy(template)
                entry.update(contractPath=key,fieldType=kind)
                entries.append(entry)
    mappings_path.write_text(json.dumps(mappings,indent=2)+'\n')

if __name__=='__main__': normalize()
