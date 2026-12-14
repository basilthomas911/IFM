"""File-only fresh-run accepted-results comparison. Never calls an API or process.

Both original Verify reports and both exact hash-bound immutable Results files
are required. Different packages are rejected; there is no automatic compatibility
override. Equality does not independently prove reset-store emptiness.
"""
import argparse
from collections import Counter
from datetime import datetime, timezone
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import uuid

spec = importlib.util.spec_from_file_location('accepted_repeat_common', Path(__file__).with_name('Compare-BacktestingChartRuns.py'))
common = importlib.util.module_from_spec(spec)
spec.loader.exec_module(common)
MAX_BYTES = 32 * 1024 * 1024
MAX_DIFFERENCES = 1000
IDS = {'runid', 'generation', 'operationid', 'requestsha256', 'targetregistrysha256',
       'revision', 'financialrevision', 'snapshotrevision', 'journalid', 'positionid', 'tradeid',
       'openingexecutionattemptid', 'decisionid', 'openingworkflowid', 'executionfillid',
       'executionattemptid', 'componentid', 'tradelegid', 'externalexecutionid',
       'emaeventlogid', 'atreventlogid', 'decisioneventlogid', 'decisionstreamversion',
       'decisionsourceeventid', 'positionsequence', 'routegeneration', 'clockdomainid',
       'sessionepoch', 'workergeneration', 'closeoperationid'}
OPAQUE = {'emulatorledgersha256', 'journalevidencesha256', 'completedhistoryevidencesha256'}
FAMILIES = {'replay', 'sessionrange', 'quoteprojection', 'financial', 'subscriptions',
            'requiredprojections', 'results', 'chartsenabled', 'chartarchive', 'performance',
            'historicalstrategyroundtrips'}
EXCLUDED_FAMILIES = {'performance', 'chartarchive', 'results'}


def require(value, message):
    if not value:
        raise ValueError(message)


def read(path):
    with Path(path).open('rb') as stream:
        raw = stream.read(MAX_BYTES + 1)
    require(0 < len(raw) <= MAX_BYTES, 'Evidence JSON exceeds its 32-MiB bound')
    def pairs(items):
        result = {}
        for key, value in items:
            require(key.lower() not in result, 'Duplicate/case-ambiguous JSON property')
            result[key.lower()] = value
        return result
    value = json.loads(raw, parse_float=Decimal, object_pairs_hook=pairs,
                       parse_constant=lambda _: (_ for _ in ()).throw(ValueError('Nonfinite JSON number')))
    return raw, value


def file_ref(path, raw):
    return {'Path': str(Path(path).resolve()), 'Bytes': len(raw), 'Sha256': hashlib.sha256(raw).hexdigest()}


def number(value):
    require(not isinstance(value, bool) and isinstance(value, (int, Decimal, str)), 'Invalid economic number')
    result = Decimal(value)
    require(result.is_finite(), 'Nonfinite economic number')
    return result


def guid(value):
    require(isinstance(value, str) and uuid.UUID(value).int != 0, 'Nonempty authority GUID required')
    return uuid.UUID(value)


def instant(value):
    match = re.fullmatch(r'(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(Z|[+-]\d\d:\d\d)', value or '')
    require(match is not None, 'Explicit offset and at most seven timestamp fractional digits required')
    whole = datetime.fromisoformat(match[1] + match[3].replace('Z', '+00:00')) - datetime(1970, 1, 1, tzinfo=timezone.utc)
    return Decimal(whole.days * 86400 + whole.seconds) + Decimal('0.' + (match[2] or '0'))


def replay_operation(run, generation, target):
    body = f'IFM.Backtesting.Effect.v1:{guid(run).hex}:{generation}:{target}:Replaying'
    return uuid.UUID(bytes_le=hashlib.sha256(body.encode()).digest()[:16])


def packages(report):
    receipt = report['runtimepackages']
    require(receipt['version'] == 1 and receipt['terminalverified'] is True, 'Terminal package verification required')
    files = receipt['files']
    require(8 <= len(files) <= 1024, 'Runtime package inventory bound')
    result = {}
    for row in files:
        role, size, sha = row['role'], row['bytes'], row['sha256']
        require(isinstance(role, str) and 0 < len(role) <= 256 and role not in result,
                'Duplicate/invalid package role')
        require(type(size) is int and 0 < size <= 512 * 1024 * 1024
                and re.fullmatch('[0-9a-f]{64}', sha or ''), 'Invalid package size/hash')
        result[role] = {'Bytes': size, 'Sha256': sha}
    require(common.REQUIRED_PACKAGES <= result.keys() and sum(x['Bytes'] for x in result.values()) <= 4 * 1024**3,
            'Incomplete or oversized package inventory')
    return result


def fill_fact(fill):
    quantity = fill['signedquantity']
    require(type(quantity) is int and quantity != 0, 'Accepted nonzero integer fill quantity required')
    for key in ['executionfillid', 'executionattemptid', 'componentid', 'tradelegid']:
        guid(fill[key])
    require(bool(fill['externalexecutionid']) and bool(fill['contractid']), 'Accepted external/contract identity required')
    price = number(fill['price'])
    fee = number(fill.get('commissionusd', fill.get('commission')))
    require(price > 0 and fee >= 0, 'Invalid accepted price/commission')
    return (fill['contractid'], instant(fill['filledatutc']), quantity, price, fee)


def fill_authority(fill):
    return tuple(str(guid(fill[k])) for k in ['executionfillid', 'executionattemptid', 'componentid', 'tradelegid']) + (fill['externalexecutionid'],)


def required_projection(value):
    require(value['version'] == 1 and value['reconciled'] is True and value['differences'] == [],
            'Required projections did not reconcile')
    fields = ['sourcesinspected', 'requiredsources', 'completed', 'alreadycompleted', 'superseded',
              'missingdispositions', 'unresolveddispositions', 'faileddispositions', 'identitymismatches',
              'routingmismatches', 'unpublishedoutbox', 'unavailableprojectors', 'undecodablesources']
    require(all(type(value[k]) is int and 0 <= value[k] <= 4194304 for k in fields),
            'Invalid required-projection counts')
    require(value['requiredsources'] == sum(value[k] for k in ['completed', 'alreadycompleted', 'superseded'])
            and value['sourcesinspected'] >= value['requiredsources'] > 0, 'Required disposition coverage differs')
    require(all(value[k] == 0 for k in fields[5:]), 'Required projection error/backlog remains')
    require(type(value['sourcefence']) is int and value['sourcefence'] >= value['sourcesinspected']
            and re.fullmatch('[0-9a-f]{64}', value.get('contractplansha256', '')), 'Invalid source fence/plan hash')


def validate(report_path, data_path, kind, source_sha, preset_sha, preset):
    raw, report = read(report_path)
    require(report['version'] == 1 and report['evidencekind'] == kind and report['workerjoined'] is True,
            'Original passed joined Verify report required')
    inputs, results = common.completed(report, expected_scope=common.SCOPES[kind])
    require(set(results) <= FAMILIES and report['output']['worker'] is None and not report['output'].get('failure'),
            'Unknown result family or unjoined/failed worker')
    require(all(report['output']['readiness'].get(k) is True for k in ['feedsandseedsready', 'capitalready', 'replayadmissionclosed']),
            'Actual preparation/admission readiness proof required')
    accepted = report['accepted']
    for item in [report['terminal'], report['output']['run'], report['output']['readiness'], report['output']['completion']]:
        require(all(item[k] == accepted[k] for k in ['runid', 'generation', 'requestsha256', 'targetregistrysha256']),
                'Report authority identity differs')
        require(type(item['generation']) is int and item['generation'] > 0, 'Invalid authority generation')
    run = str(guid(accepted['runid']))
    require(type(accepted['generation']) is int and accepted['generation'] > 0, 'Positive generation required')
    for key in ['requestsha256', 'targetregistrysha256']:
        require(re.fullmatch('[0-9a-f]{64}', accepted[key] or ''), 'Invalid request/target hash')
    operation = guid(report['operationid'])
    for item in [report['input'], accepted, report['terminal'], report['output']['run']]:
        require(guid(item['operationid']) == operation, 'Start operation identity differs')
    require(guid(report['output']['completion']['operationid']) == replay_operation(run, accepted['generation'], accepted['targetregistrysha256']),
            'Completion must have its exact Replaying effect operation identity')
    for key, expected in [('sourcemanifestsha256', source_sha), ('strategypresetsha256', preset_sha)]:
        require(inputs[key] == expected, f'Frozen source/preset $.Inputs.{key}: {inputs[key]!r} != {expected!r}')
    require(report['output']['effectivesettings'] == preset, 'Effective preset differs from immutable bytes')
    projection = results['quoteprojection']
    expected_projection = preset.get('quoteprojection') or {'policyversion': 'Immediate.v1', 'capacity': 1}
    require(projection['remaining'] is False and projection['nativeandinlinebrokereveryrawrecord'] is True
            and projection['policy'] == expected_projection['policyversion']
            and type(expected_projection['capacity']) is int and 1 <= expected_projection['capacity'] <= 512
            and type(projection['capacity']) is int and projection['capacity'] == expected_projection['capacity'],
            'Drained exact frozen quote-publication policy required')
    required_projection(results['requiredprojections'])
    archive = report['output']['completion']['resultsarchive']
    require(archive and archive.get('qualifier') is None and results['results']['availability'] == 'Ready',
            'Qualified final Results required; prefix/fallback cannot qualify')
    other = results['results']['artifact']
    require(all(other.get(k) == archive.get(k) for k in ['bytes', 'sha256', 'revision', 'qualifier']),
            'Results artifact descriptors differ')
    data_raw, data = read(data_path)
    require(len(data_raw) == archive['bytes'] and hashlib.sha256(data_raw).hexdigest() == archive['sha256'],
            'Results artifact byte/hash mismatch')
    scope = data['scope']
    require(data['version'] == 1 and data['completeledgerhistory'] is True and scope['isterminal'] is True,
            'Results must be complete terminal owning data')
    require(all(type(scope[k]) is int and scope[k] > 0 for k in ['generation', 'financialrevision', 'portfolioid', 'fundid']),
            'Positive integer Results authority scope required')
    require(all(scope[k] == accepted[k] for k in ['runid', 'generation', 'requestsha256', 'targetregistrysha256'])
            and scope['sourcemanifestsha256'] == source_sha and scope['strategypresetsha256'] == preset_sha,
            'Stale/foreign Results scope')
    require(scope['revision'] == archive['revision'], 'Stale Results revision')
    pattern = rb'("revision"\s*:\s*")([0-9a-f]{64})(")'
    matches = list(re.finditer(pattern, data_raw))
    require(len(matches) == 1 and matches[0][2].decode() == scope['revision'], 'Unrecognized Results revision encoding')
    blank = re.sub(pattern, lambda m: m[1] + m[3], data_raw, count=1)
    require(hashlib.sha256(blank).hexdigest() == scope['revision'], 'Results self-revision hash differs')
    through = instant(scope['throughlogicalutc'])
    require(through == instant(results['replay']['endedatutc'])
            and instant(scope['sourcereadstartedutc']) <= instant(scope['sourcereadendedutc']) <= through
            and instant(scope['observedatutc']) <= through, 'Stale/future Results logical observation')
    require(scope['financialrevision'] == results['financial']['financialrevision'], 'Results ledger revision differs')
    require(1 <= len(data['sessions']) <= 2048 and len(data['trades']) <= 8192, 'Results count bound')
    for session in data['sessions']:
        require(inputs['startdate'] <= session['valuedate'] <= inputs['enddateinclusive']
                and instant(session['startutc']) < instant(session['endexclusiveutc']), 'Session scope differs')
    report_trades = {t['tradeid']: t for t in results['financial']['strategytrades']}
    require(len(report_trades) == len(data['trades']) == results['financial']['closedtrades'], 'Accepted trade coverage differs')
    policies = report['requiredclosedpolicies']
    require(isinstance(policies, list) and policies and len(set(policies)) == len(policies)
            and set(policies) <= {t['policy'] for t in report_trades.values()}, 'Required closed-policy coverage differs')
    totals = [Decimal(0), Decimal(0)]; derived = []
    external = set(); fill_ids = set()
    for trade in data['trades']:
        actual = report_trades.get(trade['tradeid'])
        require(actual and actual['policy'] == trade['policy'] and actual['detectorpolicy'] == trade['detectorpolicy'],
                'Results trade is absent from actual accepted report')
        require(trade['entryvaluedate'] == actual['valuedate']
                and trade['entryvaluedate'] in {s['valuedate'] for s in data['sessions']}, 'Accepted entry-value-date scope differs')
        require(guid(actual['decisionid']) == guid(trade['decisionid'])
                and guid(actual['openingworkflowid']) == guid(trade['openingworkflowid']), 'Accepted decision/workflow lineage differs')
        groups = [trade['openingfills'], trade['closingfills']]
        require(all(groups), 'Closed trade needs accepted opening and closing fills')
        facts = []
        for group, name in zip(groups, ['openingfills', 'closingfills']):
            require(Counter(fill_fact(f) for f in group) == Counter(fill_fact(f) for f in actual[name]),
                    'Accepted Results fill economics differ from report')
            require(Counter(fill_authority(f) for f in group) == Counter(fill_authority(f) for f in actual[name]),
                    'Accepted Results fill authorities differ from original report')
            for fill in group:
                fill_id = guid(fill['executionfillid'])
                require(fill['externalexecutionid'] not in external and fill_id not in fill_ids, 'Duplicate accepted fill/external execution')
                external.add(fill['externalexecutionid'])
                fill_ids.add(fill_id)
            facts.extend(fill_fact(f) for f in group)
        quantity = sum(f['signedquantity'] for f in groups[0])
        require(quantity != 0 and all(f['signedquantity'] * quantity > 0 for f in groups[0])
                and all(f['signedquantity'] * quantity < 0 for f in groups[1])
                and sum(x[2] for x in facts) == 0 and len({x[0] for x in facts}) == 1
                and trade['contractid'] == facts[0][0], 'Closed position quantity/contract differs')
        require(max(instant(f['filledatutc']) for f in groups[0]) <= min(instant(f['filledatutc']) for f in groups[1]),
                'Accepted fill chronology differs')
        require(max(x[1] for x in facts) <= instant(actual['closedatutc']) <= through,
                'Accepted fill/close exceeds final logical cutoff')
        multiplier = number(trade['cashmultiplier']); require(multiplier > 0, 'Invalid multiplier')
        totals[0] += -sum(x[2] * x[3] for x in facts) * multiplier
        totals[1] += sum(x[4] for x in facts)
        context = trade.get('executioncontext')
        require(context and context['version'] == 1 and context.get('exitreason'), 'Frozen context and actual exit reason required')
        for key in ['atdc', 'atentry']:
            indicator = context.get(key)
            require(indicator and indicator.get('availability') in ['Available', 'Unavailable'], 'Explicit indicator coverage required')
            if indicator['availability'] == 'Available':
                require(all(number(indicator[x]) > 0 for x in ['ema20', 'ema50', 'ema200', 'atr'])
                        and indicator['emaeventlogid'] > 0 and indicator['atreventlogid'] > 0
                        and indicator.get('evidenceidentity')
                        and instant(indicator['barendutc']) <= instant(indicator['availableatutc']),
                        'Incomplete qualified frozen indicator evidence')
                boundary = instant(context['dcatutc']) if key == 'atdc' else min(instant(f['filledatutc']) for f in groups[0])
                require(instant(indicator['availableatutc']) <= boundary, 'Future frozen indicator evidence')
            else:
                require(bool(indicator.get('unavailablereason')), 'Unavailable indicator reason required')
        gross = -sum(x[2] * x[3] for x in facts) * multiplier
        fees = sum(x[4] for x in facts); net = gross - fees
        derived.append({'Policy': trade['policy'], 'Contract': trade['contractid'], 'Direction': 'Long' if quantity > 0 else 'Short',
                        'OpeningQuantity': abs(quantity), 'ClosingQuantity': sum(abs(f['signedquantity']) for f in groups[1]),
                        'EntryAtUtc': min(instant(f['filledatutc']) for f in groups[0]),
                        'ExitAtUtc': max(instant(f['filledatutc']) for f in groups[1]),
                        'EntryPrice': sum(number(f['price']) * abs(f['signedquantity']) for f in groups[0]) / abs(quantity),
                        'ExitPrice': sum(number(f['price']) * abs(f['signedquantity']) for f in groups[1]) / abs(quantity),
                        'GrossUsd': gross, 'FeesUsd': fees, 'NetUsd': net,
                        'Outcome': 'Win' if net > 0 else 'Loss' if net < 0 else 'Breakeven', 'ExitReason': context['exitreason']})
    financial = results['financial']
    require(type(financial['brokerfills']) is int and financial['brokerfills'] == len(external),
            'Actual broker fill-count coverage differs')
    require(totals == [number(financial['grosspnlusd']), number(financial['commissionsusd'])]
            and totals[0] - totals[1] == number(financial['netpnlusd']), 'Accepted fill/financial totals differ')
    require(all(number(financial[k]) == 0 for k in ['unrealizedpnlusd', 'marginheldusd', 'cashfundingreservedusd',
                                                  'fundingabovemarginusd', 'financialmarginreservedusd']),
            'Final cash/margin funding or exposure remains')
    require(number(financial['ledgercashusd']) == number(financial['emulatorcashusd'])
            == number(financial['capitalaudit']['totalcashdeltausd'])
            == number(inputs['initialcapitalusd']) + totals[0] - totals[1]
            and financial['capitalaudit']['capitaljournalcount'] == 1
            and number(financial['capitalaudit']['capitalcashusd']) == number(inputs['initialcapitalusd']),
            'Actual cash/capital/accepted PnL differs')
    journals = data['journals']
    require(all(instant(j['committedatutc']) <= through and type(j['financialrevision']) is int
                and 0 < j['financialrevision'] <= scope['financialrevision'] for j in journals),
            'Owning journal exceeds final logical/revision cutoff')
    require(len(journals) == financial['capitalaudit']['journalcount']
            and sum(number(j['cashdeltausd']) for j in journals) == number(financial['ledgercashusd'])
            and sum(number(j['grossdeltausd']) for j in journals) == totals[0]
            and sum(number(j['feedeltausd']) for j in journals) == totals[1], 'Immutable owning journal coverage differs')
    return {'Report': report, 'Data': data, 'Inputs': inputs, 'Packages': packages(report),
            'DerivedAcceptedTrades': sorted(derived, key=lambda x: (x['Policy'], x['Contract'], x['EntryAtUtc'])),
            'Provenance': {'Report': file_ref(report_path, raw), 'ResultsData': file_ref(data_path, data_raw),
                           'OriginalArtifactDescriptor': archive, 'Accepted': accepted, 'StartOperationId': str(operation)}}


def normalized(value, run, authorities, path='$'):
    if isinstance(value, dict):
        result = {}
        for key, item in value.items():
            at = path + '.' + key
            if key in IDS | OPAQUE:
                authorities.append({'Path': at, 'Original': item})
                result[key] = None if item is None else '<authority>'
            elif key == 'evidenceidentity':
                authorities.append({'Path': at, 'Original': item})
                result[key] = None if item is None else item.split('/')[0] + '/<authority>'
            elif key == 'sessionid' and isinstance(item, str):
                prefix, separator, rest = item.partition('/')
                require(separator and guid(prefix) == guid(run), 'Foreign session authority in frozen context')
                authorities.append({'Path': at, 'Original': item})
                result[key] = '<run>/' + rest
            else:
                result[key] = normalized(item, run, authorities, at)
        return result
    if isinstance(value, list):
        rows = [normalized(x, run, authorities, f'{path}[{i}]') for i, x in enumerate(value)]
        if path.endswith(('.trades', '.strategytrades')):
            rows.sort(key=lambda x: json.dumps(x, sort_keys=True, default=str))
        if path.endswith(('.openingfills', '.closingfills')):
            rows.sort(key=lambda x: (x['filledatutc'], x['contractid'], x['signedquantity'], x['price']))
        return rows
    if isinstance(value, str):
        if re.fullmatch(r'\d{4}-\d\d-\d\dT.*(?:Z|[+-]\d\d:\d\d)', value):
            return instant(value)
        if re.fullmatch(r'-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?', value):
            return number(value)
    return value


def field_differences(left, right, path='$'):
    if isinstance(left, dict) and isinstance(right, dict):
        for key in sorted(left.keys() | right.keys()):
            if key not in left or key not in right:
                yield {'Path': path + '.' + key, 'Left': left.get(key, '<absent>'), 'Right': right.get(key, '<absent>')}
            else:
                yield from field_differences(left[key], right[key], path + '.' + key)
    elif isinstance(left, list) and isinstance(right, list):
        if len(left) != len(right):
            yield {'Path': path + '.length', 'Left': len(left), 'Right': len(right)}
        for i, (a, b) in enumerate(zip(left, right)):
            yield from field_differences(a, b, f'{path}[{i}]')
    elif left != right or isinstance(left, bool) != isinstance(right, bool):
        yield {'Path': path, 'Left': left, 'Right': right}


def bounded_differences(left, right, path):
    rows = []; count = 0
    for row in field_differences(left, right, path):
        count += 1
        if len(rows) < MAX_DIFFERENCES:
            rows.append(row)
    return rows, count


def compare(left, right, left_results, right_results, source, preset, kind):
    result = {'Version': 1, 'Scope': 'FileOnlyFreshSameBinaryAcceptedResultsRepeat_' + kind,
              'Result': 'Rejected', 'AcceptedRepeatability': False, 'EconomicFactsEqual': False,
              'RuntimePackagesEqual': False, 'EvidenceValid': False, 'Differences': [], 'NoRuntimeActions': True}
    result['InputEvidencePaths'] = {key: str(Path(value).resolve()) for key, value in
                                   [('LeftReport', left), ('RightReport', right), ('LeftResults', left_results), ('RightResults', right_results)]}
    try:
        require(kind in common.SCOPES, 'Explicit Historical/SyntheticControlled evidence kind required')
        source_raw, _ = read(source); preset_raw, settings = read(preset)
        source_sha = hashlib.sha256(source_raw).hexdigest(); preset_sha = hashlib.sha256(preset_raw).hexdigest()
        a = validate(left, left_results, kind, source_sha, preset_sha, settings)
        b = validate(right, right_results, kind, source_sha, preset_sha, settings)
        result['EvidenceValid'] = True
        result['Provenance'] = {'Left': a['Provenance'], 'Right': b['Provenance'],
                                'SourceManifest': file_ref(source, source_raw), 'StrategyPreset': file_ref(preset, preset_raw)}
        ar, br = a['Report']['accepted'], b['Report']['accepted']
        require(guid(ar['runid']) != guid(br['runid']) and a['Provenance']['StartOperationId'] != b['Provenance']['StartOperationId']
                and ar['targetregistrysha256'] != br['targetregistrysha256'], 'Two fresh distinct runs/operations/targets required')
        differences, input_count = bounded_differences(a['Inputs'], b['Inputs'], '$.Inputs')
        package_diff, package_count = bounded_differences(a['Packages'], b['Packages'], '$.RuntimePackages')
        result['RuntimePackagesEqual'] = package_count == 0
        result['RuntimePackageDifferences'] = package_diff
        result['RuntimePackageDifferenceCount'] = package_count
        result['RuntimeCompatibilityOverride'] = 'Not supported; explicit review/new qualification is required for changed packages.'
        authorities = [[], []]; business = []
        for index, item in enumerate([a, b]):
            families = {k: v for k, v in item['Report']['output']['results'].items() if k not in EXCLUDED_FAMILIES}
            business.append(normalized({'ReportResults': families, 'ImmutableResults': item['Data'],
                                        'DerivedAcceptedTrades': item['DerivedAcceptedTrades'],
                                        'RequiredClosedPolicies': sorted(item['Report']['requiredclosedpolicies'])},
                                       item['Report']['accepted']['runid'], authorities[index]))
        economic_diff, economic_count = bounded_differences(business[0], business[1], '$.EconomicFacts')
        result['EconomicFactsEqual'] = economic_count == 0
        result['Provenance']['NormalizedAuthorities'] = {'Left': authorities[0], 'Right': authorities[1]}
        differences += package_diff + economic_diff
        total = input_count + package_count + economic_count
        result.update(Differences=differences[:MAX_DIFFERENCES], TotalDifferenceCount=total,
                      DifferencesTruncated=total > MAX_DIFFERENCES)
        result['AcceptedRepeatability'] = total == 0
        result['Result'] = 'Passed' if total == 0 else 'Different'
    except (ValueError, KeyError, TypeError, OSError, ArithmeticError) as error:
        result['ValidationError'] = str(error)
    result['Normalization'] = {'AuthorityFieldNames': sorted(IDS | OPAQUE),
        'Preserved': 'All amounts/counts, contracts, side/quantities, exact 100-ns fill/close/logical times, multiplier, frozen indicator values/availability/exit reason and source/required dispositions.',
        'ExcludedReportFamilies': sorted(EXCLUDED_FAMILIES),
        'Basis': 'Physical performance and run-bound display/artifact descriptors are not economic facts. Final Results themselves are independently hash/scope/revision checked. No price/PnL tolerance.',
        'Limits': 'Offline evidence equality does not prove empty reset stores, denied predecessor access, a new replay, historical profitability or completion of P0-P9.'}
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('left', type=Path); parser.add_argument('right', type=Path)
    for flag in ['left-results', 'right-results', 'source-manifest', 'strategy-preset', 'output']:
        parser.add_argument('--' + flag, required=True, type=Path)
    parser.add_argument('--evidence-kind', required=True, choices=common.SCOPES)
    args = parser.parse_args()
    require(args.output.is_absolute(), 'Absolute new output path required')
    result = compare(args.left, args.right, args.left_results, args.right_results,
                     args.source_manifest, args.strategy_preset, args.evidence_kind)
    with args.output.open('x', encoding='utf-8') as stream:
        json.dump(result, stream, indent=2, default=str); stream.write('\n')
    return 0 if result['AcceptedRepeatability'] else 1


if __name__ == '__main__':
    raise SystemExit(main())
