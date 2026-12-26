"""File-only rebinding of the small nonfinancial catalogue; run after IM04–IM06."""
import argparse
import hashlib
import json
from pathlib import Path

def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))

def pin(path):
    path = Path(path).resolve(strict=True)
    raw = path.read_bytes()
    return dict(path=str(path), sha256=hashlib.sha256(raw).hexdigest(), maximumBytes=len(raw))

def author(args):
    template = read(args.template)
    case = read(args.case)
    if case['profile'] != 'ApplicationLifecycle' or case['provenance']['classification']['value'] != 'SyntheticControlled':
        raise ValueError('Explicit controlled lifecycle case required')
    first = min(int(item['sourceSequence']['exactText']) for item in case['scenario'] if item['kind'] == 'EvaluateSnapshotGroup')
    tape = read(args.future_tape)
    if not 0 < tape['startExclusiveOrdinal'] < first <= tape['endInclusiveOrdinal']:
        raise ValueError('Entry must follow the prepared prefix')
    values = {name: pin(path) for name, path in (('case', args.case), ('futureTape', args.future_tape),
        ('raw', args.raw), ('calibration', args.calibration), ('publications', args.publications), ('preparationRecipe', args.preparation_recipe))}
    originals = {m['id']: m['contentSha256'] for m in case['causalSourceManifests']}
    for name, key in (('futureTape', 'complete-future-tape.json'), ('raw', 'Raw.DBN'), ('calibration', 'calibration.json')):
        if values[name]['sha256'] != originals[key]:
            raise ValueError('Case input pin mismatch: ' + key)
    if tape['originalSourceSha256'] != values['raw']['sha256'] or tape['financialOutputsInjected'] or tape['nativeExtensionEventsInjected']:
        raise ValueError('Original source binding/no injected outcomes required')
    catalog = read(template['catalog']['path'])
    if catalog['financialExecutionEnabled']:
        raise ValueError('Only the existing nonfinancial catalogue is permitted')
    for test in catalog['cases']:
        for fault in test['script']['faults']:
            fault['selector']['ordinal'] = first
    output = Path(args.new_directory).resolve()
    output.mkdir(exist_ok=False, parents=True)
    def write(name, value):
        p = output / name
        with p.open('x', encoding='utf-8') as f:
            json.dump(value, f, indent=2, allow_nan=False)
            f.write('\n')
        return pin(p)
    malformed = output / 'malformed-copied-case.json'
    with malformed.open('xb') as f:
        f.write(b'{')
    result = dict(template)
    result.update(values)
    result.update(catalog=write('catalogue.json', catalog), malformedCase=pin(malformed),
        scope='Prepared only; financial routes absent. Execute after accepted short IM04/IM05 and IM06.')
    funding = result['fundingRecipe']
    if pin(funding['path']) != funding:
        raise ValueError('Original funding recipe changed')
    invocation = write('inputs.json', result)
    write('authoring-receipt.json', dict(schema='IFM.InMemoryCSharp.ShortFaultCampaignAuthoring.v1',
        caseId=case['caseId'], firstTriggerOrdinal=first, template=pin(args.template), inputs=invocation,
        cases=len(catalog['cases']), financialExecutionEnabled=False, executed=False))
    print(json.dumps(invocation))

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    for name in ('template', 'case', 'future-tape', 'raw', 'calibration', 'publications', 'preparation-recipe', 'new-directory'):
        parser.add_argument('--' + name, required=True)
    author(parser.parse_args())
