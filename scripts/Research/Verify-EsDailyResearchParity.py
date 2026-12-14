"""Read-only comparison of a supported Research result with a frozen research trade reference.

Reference identity is explicit. This is strategy simulation parity, never proof
of application broker execution. Original files are never rewritten.
"""
import argparse
import hashlib
import json
from pathlib import Path


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--result', type=Path, required=True)
    p.add_argument('--reference', type=Path, required=True)
    p.add_argument('--reference-sha256', required=True)
    p.add_argument('--mode', choices=['Ticks', 'Bars'], required=True)
    p.add_argument('--report', type=Path, required=True)
    a = p.parse_args()
    if hashlib.sha256(a.reference.read_bytes()).hexdigest() != a.reference_sha256:
        raise ValueError('Frozen reference identity differs')
    actual = read(a.result)
    if actual['version'] != 1 or actual['mode'] != 'Research' or actual['status'] != 'Completed' or actual['applicationAcceptance']:
        raise ValueError('Completed Research result required')
    start, end = actual['startDate'], actual['endDateInclusive']
    expected = [r for r in read(a.reference)[a.mode] if start <= r['Date'] <= end]
    policy = {'MorningBull': 'ES.Daily.MorningBull.GuardedEntry.v1', 'AfternoonBull': 'ES.Daily.AfternoonBull.ExtensionFade.v1',
              'EarlyBearExtension': 'ES.Daily.AfternoonBear.ExtensionShort.v1', 'LateBearExtension': 'ES.Daily.AfternoonBear.ExtensionShort.v1'}
    left = {(policy[r['Branch']], r['EntryNs'], r['DCNs']): r for r in expected}
    right = {(r['policy'], r['entryNs'], r['context']['dcNs']): r for r in actual['trades']}
    if len(left) != len(expected) or len(right) != len(actual['trades']):
        raise ValueError('Duplicate canonical trade key')
    differences = []
    fields = [('contract', 'Contract'), ('entryNs', 'EntryNs'), ('exitNs', 'ExitNs'), ('entryPrice', 'EntryPrice'),
              ('exitPrice', 'ExitPrice'), ('direction', 'Direction'), ('grossUsd', 'Gross'), ('netUsd', 'Net')]
    for key in sorted(left.keys() | right.keys()):
        if key not in left or key not in right:
            differences.append({'trade': key, 'error': 'Extra' if key not in left else 'Missing'})
            continue
        for new, old in fields:
            x, y = right[key][new], left[key][old]
            # Nanosecond identities and prices/money are exact; indicator tolerances do not excuse changed trades.
            if x != y:
                differences.append({'trade': key, 'field': new, 'actual': x, 'expected': y})
        if right[key]['context']['signalNs'] != left[key]['SignalNs']:
            differences.append({'trade': key, 'field': 'signalNs'})
        if abs(right[key]['context']['lockedThreshold'] - left[key]['Threshold']) > 1e-10:
            differences.append({'trade': key, 'field': 'lockedThreshold'})
    report = {'version': 1, 'qualified': not differences, 'scope': 'ResearchSimulationParity_NotApplicationAcceptance',
              'referenceSha256': a.reference_sha256, 'resultSha256': hashlib.sha256(a.result.read_bytes()).hexdigest(),
              'startDate': start, 'endDateInclusive': end, 'mode': a.mode, 'expectedTrades': len(left), 'actualTrades': len(right),
              'expectedNetUsd': sum(r['Net'] for r in expected), 'actualNetUsd': sum(r['netUsd'] for r in actual['trades']),
              'differences': differences}
    with a.report.open('x', encoding='utf-8') as f:
        json.dump(report, f, indent=2)
    print(json.dumps({k: v for k, v in report.items() if k != 'differences'}))
    raise SystemExit(0 if not differences else 1)


if __name__ == '__main__':
    main()
