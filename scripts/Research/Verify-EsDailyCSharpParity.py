"""Verify saved C# offline replay against the frozen three-policy reference. No provider or broker access."""
from pathlib import Path
import collections
import hashlib
import json
import math
import sys

ROOT = Path(__file__).resolve().parents[2]
RESULTS = ROOT / '.test-results/es-daily-three-strategy-implementation'
SOURCE = ROOT / '.test-results/iti-atr-scaled-transfer-v1'
sys.path.insert(0, str(RESULTS / 'python-packages'))
sys.path.insert(0, str(ROOT / '.test-results/iti-dynamic-entry-geometry-v1'))
from common import stats


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def main():
    plans = read(SOURCE / 'plans.json')
    reference = read(RESULTS / 'reference/trades.json')
    outputs = [RESULTS / 'actor-parity' / (plan['Key'] + '.json') for plan in plans]
    missing = [str(path) for path in outputs if not path.exists()]
    if missing:
        raise AssertionError(f'{len(missing)} replay partitions missing: {missing[:5]}')
    actual = collections.defaultdict(list)
    sessions = collections.defaultdict(set)
    prices = 0
    for plan, path in zip(plans, outputs):
        result = read(path)
        assert result['Plan'] == plan['Key'] and result['Status'] == 'Passed'
        assert result['CompatibilityMode'] and not result['LiveOrders'] and not result['PaidData']
        actual[result['Mode']].extend(result['Trades'])
        prices += result['Rows']
        for session in read(SOURCE / 'extracted' / (plan['Key'] + '.json'))['Sessions']:
            if session['Eligible']:
                sessions[plan['Mode']].add(session['Date'])
    fields = ('Contract', 'SignalRow', 'SignalNs', 'DCRow', 'DCNs', 'EntryRow', 'EntryNs', 'ExitRow', 'ExitNs',
              'EntryPrice', 'ExitPrice', 'Direction', 'Threshold', 'Distance', 'Target', 'Fraction',
              'Reason', 'Gross', 'Costs', 'Net', 'Min', 'Max', 'LocalDrawdown', 'Branch', 'Clock')
    mismatches = []
    for mode, expected in reference.items():
        left = {row['OfferID']: row for row in expected}
        right = {row['OfferID']: row for row in actual[mode]}
        assert len(right) == len(actual[mode]), f'{mode}: duplicate actual trade identity'
        for identity in sorted(left.keys() | right.keys()):
            if identity not in left or identity not in right:
                mismatches.append(dict(Mode=mode, OfferID=identity, Error='Missing' if identity not in right else 'Extra'))
                continue
            for field in fields:
                a, b = left[identity].get(field), right[identity].get(field)
                equal = math.isclose(a, b, rel_tol=0, abs_tol=1e-7) if isinstance(a, (int, float)) and isinstance(b, (int, float)) else a == b
                if not equal:
                    mismatches.append(dict(Mode=mode, OfferID=identity, Field=field, Expected=a, Actual=b))
    report = dict(Status='Passed' if not mismatches else 'Failed', Partitions=len(outputs), Prices=prices,
                  Trades={mode: len(rows) for mode, rows in actual.items()}, Mismatches=mismatches,
                  Accounting='Offline exact archived execution compatibility; actual emulator accounting is qualified separately.',
                  PaidData=False, LiveOrders=False)
    (RESULTS / 'actor-parity-verification.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    assert not mismatches, f'{len(mismatches)} differences: {mismatches[:8]}'
    annual, monthly = [], []
    for mode, rows in actual.items():
        rows.sort(key=lambda row: (row['Date'], row['SignalRow']))
        for year in range(2022 if mode == 'Bars' else 2024, 2026):
            lo, hi = f'{year}-12-01', f'{year+1}-12-01'
            annual.append(dict(Mode=mode, Period=f'Dec{year}-Nov{year+1}',
                               **stats([row for row in rows if lo <= row['Date'] < hi], sorted(d for d in sessions[mode] if lo <= d < hi))))
        for month in sorted({row['Date'][:7] for row in rows}):
            monthly.append(dict(Mode=mode, Month=month, **stats([row for row in rows if row['Date'].startswith(month)])))
    for name, rows in [('annual', annual), ('monthly', monthly)]:
        expected = read(RESULTS / 'reference' / (name + '.json'))
        assert rows == expected, f'{name}: aggregate reference mismatch'
        (RESULTS / ('actor-parity-' + name + '.json')).write_text(json.dumps(rows, indent=2), encoding='utf-8')
    production = sorted((ROOT / 'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily').rglob('*.cs'))
    provenance = [dict(Path=str(path.relative_to(ROOT)), SHA256=hashlib.sha256(path.read_bytes()).hexdigest())
                  for path in [Path(__file__), *production, *sorted((ROOT / 'research/EsDailyParity.Runner').glob('*.cs')), *outputs]]
    (RESULTS / 'actor-parity-sources.json').write_text(json.dumps(provenance, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
