"""File-only author for an explicit new short synthetic financial case.

Keep original V33 inputs/scripts immutable, derive a case-specific guarded
template, then use the existing IM author for fresh ownership and 120s budgets.
"""
import argparse
import hashlib
import importlib.util
import json
import struct
from datetime import datetime, timedelta, timezone
from pathlib import Path


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def pin(path):
    path = Path(path).resolve(strict=True)
    return dict(Path=str(path), Bytes=path.stat().st_size,
                Sha256=hashlib.sha256(path.read_bytes()).hexdigest())


def checked(value):
    if pin(value['Path']) != value:
        raise ValueError('Pinned input changed: ' + value['Path'])
    return value


def module(name, file):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(file))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


def utc(ns):
    if ns <= 0 or ns % 100:
        raise ValueError('Exact positive 100ns UTC required')
    seconds, remainder = divmod(ns, 1_000_000_000)
    at = datetime(1970, 1, 1, tzinfo=timezone.utc) + timedelta(seconds=seconds)
    return at.strftime('%Y-%m-%dT%H:%M:%S') + f'.{remainder // 100:07d}+00:00'


def author(template, candidate, fixture_path, output):
    template = Path(template).resolve(strict=True)
    fixture_path = Path(fixture_path).resolve(strict=True)
    output = Path(output).resolve()
    if output.exists():
        raise FileExistsError('A fresh invocation directory is required')
    fixture = read(fixture_path)
    if fixture.get('Schema') != 'IFM.InMemoryCSharp.ShortFinancialFixture.v1' or fixture.get('Classification') != 'SyntheticControlled':
        raise ValueError('Explicit short synthetic fixture required')
    inputs = fixture.get('Inputs', fixture)
    roles = {name: checked(inputs[name]) for name in
             ('Case', 'EffectPolicy', 'Clock', 'IndependentOracle', 'RawSource', 'Calibration', 'MarketPublications', 'PreparationRecipe')}
    gate = read(template)
    if gate['DevelopmentAllowed'] is not False or gate['LiveBrokerAllowed'] is not False or gate['LifecycleAllowed'] is not True:
        raise ValueError('Existing isolated released emulator gate required')
    old_case = read(gate['Case']['Path'])
    case = read(roles['Case']['Path'])
    oracle = read(roles['IndependentOracle']['Path'])
    case_id = case['caseId']
    if not isinstance(case_id, str) or not 1 <= len(case_id) <= 128 or not all(c.isascii() and (c.isalnum() or c in '._-') for c in case_id):
        raise ValueError('Bounded literal case identity required for derived script guards')
    if case_id == old_case['caseId'] or case['profile'] != 'ApplicationLifecycle' or case['provenance']['classification']['value'] != 'SyntheticControlled':
        raise ValueError('New explicitly synthetic lifecycle case required')
    if oracle['caseId'] != case_id or oracle['observedFinancialOutputsRead'] is not False or oracle['tradingAuthorized'] is not False:
        raise ValueError('Independent same-case expected oracle required')
    for snapshot in case['snapshots']:
        calculation = snapshot['extensions'].get('ES.Daily.CapturedRiskSizingAuthority.v1')
        if calculation and calculation['value']['provenanceKind']['value'] == 'SyntheticControlled':
            model = calculation['value']
            if model['namespace']['value'] != snapshot['identity']['namespace'] or model['evaluationScopeId']['value'] != snapshot['identity']['evaluationScopeId']:
                raise ValueError('Declared synthetic calculation scope must match its normal captured snapshot')
    owner = read(gate['OwnerAdmissionTemplate']['Path'])
    infra = read(owner['InfrastructureAdmission']['Path'])
    static = read(infra['StaticInputs']['Path'])
    mapping = read(static['NativeMappingInvocation']['Path'])
    replacements = {
        gate['Case']['Path'].casefold(): roles['Case'],
        gate['EffectPolicy']['Path'].casefold(): roles['EffectPolicy'],
        gate['IndependentOracle']['Path'].casefold(): roles['IndependentOracle'],
        infra['Clock']['Path'].casefold(): roles['Clock'],
        static['Calibration']['Path'].casefold(): roles['Calibration'],
        mapping['Request']['Archive']['Path'].casefold(): roles['RawSource'],
    }

    def mapped(value):
        if isinstance(value, list):
            return [mapped(x) for x in value]
        if not isinstance(value, dict):
            return value
        if {'Path', 'Bytes', 'Sha256'} <= value.keys():
            return replacements.get(value['Path'].casefold(), value)
        return {key: mapped(item) for key, item in value.items()}

    output.mkdir(parents=True)
    staged = output / 'short-template'
    staged.mkdir()

    def write(name, data):
        path = staged / name
        with path.open('x', encoding='utf-8', newline='\n') as stream:
            json.dump(data, stream, indent=2, allow_nan=False)
            stream.write('\n')
        return pin(path)

    raw = Path(roles['RawSource']['Path']).read_bytes()
    if raw[:4] != b'DBN\x03' or 8 + struct.unpack_from('<I', raw, 4)[0] != 128 or (len(raw) - 128) % 368:
        raise ValueError('Normal DBN3 MBP10 source required')
    rows = []
    for offset in range(128, len(raw), 368):
        row = raw[offset:offset + 368]
        if row[0] * 4 != 368 or row[1] != 10:
            raise ValueError('Exact MBP10 record required')
        event, receive = struct.unpack_from('<q', row, 8)[0], struct.unpack_from('<q', row, 32)[0]
        rows.append((event, receive, max(event, receive)))
    actions = [item for item in case['scenario'] if item['kind'] == 'EvaluateSnapshotGroup']
    prefix = min(int(item['sourceSequence']['exactText']) for item in actions) - 1
    if not 1 <= prefix <= 64 or not prefix < len(rows) <= 256 or fixture['PrefixRows'] != prefix or fixture['TotalRows'] != len(rows):
        raise ValueError('Declared positive short prefix/future counts required')
    next_mapping = mapped(mapping)
    next_mapping['Request'].update(Archive=roles['RawSource'], CaseSha256=roles['Case']['Sha256'],
        SubmittedRequestSha256=roles['Case']['Sha256'], InitialUtc=utc(rows[0][0]),
        BusinessStartUtc=utc(rows[prefix][2]), EndExclusiveUtc=utc(((rows[-1][2] + 99) // 100 + 1) * 100))
    replacements[static['NativeMappingInvocation']['Path'].casefold()] = write('native-mapping-invocation.json', next_mapping)
    original_prep = read(static['PreparationRecipe']['Path'])
    prep = read(roles['PreparationRecipe']['Path'])
    stable = lambda value: {key: item for key, item in value.items() if key not in ('PreparationNs', 'AccountAlias')}
    if stable(prep) != stable(original_prep):
        raise ValueError('Short preparation may change only causal cut and explicit financial account')
    blueprint = read(checked(static['CaseSetupBlueprint'])['Path'])
    financial_account = blueprint['Recipe']['AccountAlias']
    if prep['AccountAlias'] != financial_account:
        raise ValueError('Normal case projection must use the financial blueprint account before capture')
    for snapshot in case['snapshots']:
        reference = next(item for item in old_case['snapshots'] if item['identity']['strategyCode'] == snapshot['identity']['strategyCode'])
        scope = snapshot['catalog']['value']['assignmentScope']
        if scope['status'] != 'Present' or scope['value'] != reference['catalog']['value']['assignmentScope']['value']:
            raise ValueError('Case catalog assignment scope must already match the financial account')
    first_signal = rows[prefix][0]  # typed exchange event, not its later receive timestamp
    if prep['PreparationNs'] != ((first_signal - 1_000_000_000 + 99) // 100) * 100:
        raise ValueError('Explicit normal preparation causal cut does not match the short case')
    replacements[static['PreparationRecipe']['Path'].casefold()] = write('preparation-recipe.json', prep)
    next_static = mapped(static)
    if next_static.get('PreparedConfigurationMode') is not True or next_static.get('SelectedExitAtrSeed'):
        raise ValueError('Normal prepared mode without silently rebound ATR seeds required')
    next_static.update(InMemoryPreparedReplay=True, PreparedMarketPublications=roles['MarketPublications'])
    replacements[infra['StaticInputs']['Path'].casefold()] = write('static-inputs.json', next_static)
    replacements[owner['InfrastructureAdmission']['Path'].casefold()] = write('infrastructure-admission.json', mapped(infra))
    replacements[gate['OwnerAdmissionTemplate']['Path'].casefold()] = write('owner-admission-template.json', mapped(owner))

    # Preserve financial guards; bind the new case ID and lossless numeric shape.
    budget = module('short_budget_wrapper', 'PrepareFinancialWrapper.py')
    checked(gate['Wrapper'])
    intermediate = staged / 'original-case-budget-wrapper.ps1'
    budget.prepare(gate['Wrapper']['Path'], gate['Wrapper']['Sha256'], intermediate)
    scripts = {}
    bull = next(item for item in case['snapshots'] if item['identity']['strategyCode'] == 'MorningBull')
    threshold = bull['morningBull']['value']['wave']['value']['lockedThreshold']
    number = threshold['value']
    if threshold['status'] != 'Present' or number['unit'] != 'points':
        raise ValueError('Present exact ten-point entry threshold required')
    decimal_ten = number['numericType'] == 'Decimal' and number['exactText'] == '10'
    captured_ten = number['numericType'] == 'Float64' and number['bitsHex'] == '4024000000000000' and number['exactText'] is None
    if not (decimal_ten or captured_ten):
        raise ValueError('Only exact ten-point canonical threshold representations are supported')
    for name, source in [('ResultVerifier', Path(checked(gate['ResultVerifier'])['Path'])), ('Wrapper', intermediate)]:
        text = source.read_text(encoding='utf-8-sig')
        if text.count(old_case['caseId']) != 1:
            raise ValueError('Exact original script case guard required')
        if captured_ten:
            # Normal capture emits lossless IEEE-754 10.0. Keep that original
            # representation and require its exact bits; do not rewrite facts.
            before = "$threshold.value.numericType -cne 'Decimal' -or $threshold.value.exactText -cne '10'" if name == 'Wrapper' else "$threshold.value.numericType -ceq 'Decimal' -and $threshold.value.exactText -ceq '10'"
            after = "$threshold.value.numericType -cne 'Float64' -or $threshold.value.bitsHex -cne '4024000000000000' -or $null -ne $threshold.value.exactText" if name == 'Wrapper' else "$threshold.value.numericType -ceq 'Float64' -and $threshold.value.bitsHex -ceq '4024000000000000' -and $null -eq $threshold.value.exactText"
            if text.count(before) != 1:
                raise ValueError('Exact original numeric guard required')
            text = text.replace(before, after)
        if name == 'Wrapper':
            original_verifier = "(Join-Path $originalHelperRoot '" + Path(gate['ResultVerifier']['Path']).name + "')"
            if text.count(original_verifier) != 1:
                raise ValueError('Exact original verifier-location guard required')
            verifier = scripts['ResultVerifier']
            declared = "'" + verifier['Path'].replace("'", "''") + "'"
            text = text.replace(original_verifier, declared)
        target = staged / ('short-' + name.lower() + '.ps1')
        with target.open('x', encoding='utf-8', newline='\n') as stream:
            stream.write(text.replace(old_case['caseId'], case_id))
        scripts[name] = pin(target)
        replacements[gate[name]['Path'].casefold()] = scripts[name]

    result = mapped(gate)
    result.update(Scope='IM.ShortSynthetic.CSharpWave.IsolatedEmulator.SingleFreshAttempt',
        SelectedPreparationQualification='New independently declared short fixture; actual lifecycle not yet qualified',
        CurrentUserAuthorizationScope='New short fixtures; same C# workflow/financial code; 120 seconds; preserve DR1/SB1/V33; Development stopped')
    extra = [pin(fixture_path), *roles.values(), *replacements.values(), *scripts.values()]
    case_root = Path(roles['Case']['Path']).parent
    for entry in case['causalSourceManifests']:
        if not entry.get('locator'):
            funding = next_static.get('PreparedFundingRecipe')
            if entry['kind'] != 'SyntheticControlledFundingRecipe.v1' or funding is None or funding['Sha256'] != entry['contentSha256']:
                raise ValueError('Content-addressed source needs its explicit supported runtime pin')
            extra.append(checked(funding))
            continue
        relative = Path(entry['locator'])
        if relative.is_absolute() or '..' in relative.parts:
            raise ValueError('Case-relative bounded source locator required')
        source = (case_root / relative).resolve(strict=True)
        source.relative_to(case_root)
        actual = pin(source)
        if actual['Sha256'] != entry['contentSha256']:
            raise ValueError('Declared case source changed')
        extra.append(actual)
    result['Pins'] = sorted({value['Path'].casefold(): value for value in result['Pins'] + extra}.values(),
                            key=lambda value: value['Path'])
    short_template = write('root-launch.json', result)
    write('short-template-authoring.json', dict(Schema='IFM.InMemoryCSharp.ShortFinancialTemplateAuthoring.v1',
        Author=pin(__file__), OriginalV33Gate=pin(template), IndependentFixture=pin(fixture_path), ShortTemplate=short_template,
        OriginalV33Preserved=True, NewCaseId=case_id, PrefixRows=prefix, TotalRows=len(rows),
        NativeInitialSequence=0, NativeInitialRawOrdinal=0, FinancialCodeChanged=False,
        ExactThresholdValue='10 points', ThresholdNumericType=number['numericType'],
        OriginalFinancialGuardsPreserved=True, SourcePrefixImportUsed=False, Executed=False))
    existing = module('short_existing_financial_author', 'AuthorFinancialCase.py')
    existing.author(short_template['Path'], candidate, output / 'invocation',
                    roles['MarketPublications']['Path'], scripts['Wrapper']['Path'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--template', required=True)
    parser.add_argument('--candidate', required=True)
    parser.add_argument('--fixture-manifest', required=True)
    parser.add_argument('--new-directory', required=True)
    args = parser.parse_args()
    author(args.template, args.candidate, args.fixture_manifest, args.new_directory)
