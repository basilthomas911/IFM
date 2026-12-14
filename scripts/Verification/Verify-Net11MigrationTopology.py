"""Verify evaluated migration targets and the explicitly reviewed old-runtime closure."""
import argparse
import json
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--inventory', required=True, type=Path)
    parser.add_argument('--dispositions', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    inventory = json.loads(args.inventory.read_text(encoding='utf-8-sig'))
    review = json.loads(args.dispositions.read_text(encoding='utf-8-sig'))
    policies = {row['Path']: row for row in review['ProjectsReviewed']}
    dual = {
        'TomasAI.IFM.Shared.Contracts/TomasAI.IFM.Shared.Contracts.csproj',
        'TomasAI.IFM.Application.EventSourcing/TomasAI.IFM.Application.EventSourcing.csproj',
    }
    host_control = 'scripts/Verification/Net11HostCompatibilityProbe/Net11HostCompatibilityProbe.csproj'
    errors = []
    observed = set()
    for row in inventory['Evaluated']:
        name = row['Path']
        observed.add(name)
        policy = policies.get(name)
        if policy is None:
            errors.append(f'Unreviewed project: {name}')
            continue
        if row['EvaluationExitCode']:
            errors.append(f'Failed evaluation: {name} / {row["RuntimeIdentifier"]}')
            continue
        props = row['Properties']
        targets = (props.get('TargetFrameworks') or props.get('TargetFramework') or '').split(';')
        disposition = policy['Disposition']
        if name in dual or name == host_control:
            valid = set(targets) == {'net10.0', 'net11.0'}
        elif disposition == 'migrate':
            valid = bool(targets) and all(t == 'net11.0' or t.startswith('net11.0-windows') for t in targets)
        elif disposition in {'retain-vendor', 'retain-generator'}:
            valid = targets == ['netstandard2.0']
        elif disposition == 'retain-original-runtime-fixture':
            valid = targets == ['net10.0']
        elif disposition == 'archive-in-place':
            valid = ';'.join(targets) == policy['Targets']
        else:
            valid = False
        if not valid:
            errors.append(f'Unexpected targets: {name}: {targets} ({disposition})')
        if disposition == 'migrate' and props.get('LangVersion') not in {'14', '14.0'}:
            errors.append(f'Unexpected language version: {name}: {props.get("LangVersion")}')
    for missing in sorted(set(policies) - observed):
        errors.append(f'Reviewed project missing from evaluation: {missing}')
    report = dict(Projects=len(observed), Evaluations=len(inventory['Evaluated']),
                  Errors=errors, Scope='Evaluated targets/dispositions only; not a Linux build or runtime acceptance.')
    args.output.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(f'{len(observed)} projects, {len(inventory["Evaluated"])} evaluations, {len(errors)} findings')
    for error in errors:
        print(error)
    return bool(errors)


if __name__ == '__main__':
    raise SystemExit(main())
