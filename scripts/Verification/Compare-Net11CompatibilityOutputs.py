"""Compare actual original-runtime outputs with the migration candidate; never rebaseline."""
import argparse
import json
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True)
    parser.add_argument('--candidate', type=Path, required=True)
    parser.add_argument('--conversion-control', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    baseline = json.loads(args.baseline.read_text(encoding='utf-8-sig'))
    candidate = json.loads(args.candidate.read_text(encoding='utf-8-sig'))
    if not baseline['Runtime']['Version'].startswith('10.') or not candidate['Runtime']['Version'].startswith('11.'):
        raise ValueError('Comparison requires actual runtime 10 and runtime 11 captures.')
    if baseline['InputSha256'] != candidate['InputSha256']:
        raise ValueError('Comparison inputs differ.')
    comparisons = {key: baseline[key] == candidate[key] for key in
                   ('Core', 'ModelCompatibility', 'IronCondorCompatibility')}
    control = baseline
    if args.conversion_control:
        control = json.loads(args.conversion_control.read_text(encoding='utf-8-sig'))
        if not control['Runtime']['Version'].startswith('10.') or control['InputSha256'] != baseline['InputSha256']:
            raise ValueError('Conversion control is not the matching actual .NET 10 capture.')
    if control.get('ConversionCompatibility') is None:
        raise ValueError('A genuine .NET 10 primitive conversion control is required.')
    comparisons['ConversionCompatibility'] = control['ConversionCompatibility'] == candidate['ConversionCompatibility']
    args.output.write_text(json.dumps({'ControlRuntime': baseline['Runtime'],
        'CandidateRuntime': candidate['Runtime'], 'InputSha256': baseline['InputSha256'],
        'Equal': comparisons, 'Passed': all(comparisons.values())}, indent=2) + '\n', encoding='utf-8')
    if not all(comparisons.values()):
        raise ValueError('Compatibility differs: ' + ', '.join(key for key, value in comparisons.items() if not value))
    print('Verified unchanged calculations, models, serialized hashes and primitive conversion bits.')


if __name__ == '__main__':
    main()
